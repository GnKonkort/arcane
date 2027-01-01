using Content.Server._Citadel.NPC;
using Content.Server.Botany;
using Content.Server.Botany.Components;
using Content.Server.Botany.Systems;
using Content.Server.NPC.Pathfinding;
using Content.Server.VendingMachines;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Access.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Power.EntitySystems;
using Content.Shared.VendingMachines;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Gardening and cooking as a pastime. A visitor uses only what stands open: trays and stoves it can walk up to, loose seeds
/// and products, machines and fridges that ask for no access. In the permanent brig this is the way to spend the day.
/// </summary>
public sealed partial class StationVisitorCraftSystem : EntitySystem
{
    private const float SearchRange = 12f;
    private const float PrisonRange = 25f;
    private const float ReachLimit = 40f;
    private const float WorkRange = 2f;
    private const float DropRange = 3.5f;
    private const float Poor = 25f;
    private const int MuchHarvest = 6;
    private const int Armful = 6;
    private const float ArmfulRange = 1.6f;
    private const float Overgrown = 3f;
    private const int JobsInARow = 5;

    private static readonly SoundSpecifier WaterSound = new SoundPathSpecifier("/Audio/Effects/Fluids/watersplash.ogg");

    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly BotanySystem _botany = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly PathfindingSystem _paths = default!;
    [Dependency] private readonly PlantHolderSystem _plants = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;
    [Dependency] private readonly StationVisitorPantrySystem _pantry = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly VendingMachineSystem _vending = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
    }

    public void InitializeVisitor(EntityUid uid)
    {
        var craft = EnsureComp<StationVisitorCraftComponent>(uid);
        craft.NextGarden = _timing.CurTime + TimeSpan.FromMinutes(_random.NextFloat(1f, 6f));
        craft.NextCook = _timing.CurTime + TimeSpan.FromMinutes(_random.NextFloat(3f, 10f));
    }

    private float Range(EntityUid uid)
    {
        return _prison.IsConfined(uid) ? PrisonRange : SearchRange;
    }

    /// <summary>
    /// Pauses are shorter for those who have nothing else to do.
    /// </summary>
    private TimeSpan Pause(EntityUid uid, float from, float to)
    {
        return _timing.CurTime + TimeSpan.FromMinutes(_random.NextFloat(from, to) * (_prison.IsConfined(uid) ? 0.5f : 1f));
    }

    private bool IsReachable(EntityUid uid, PathReach reach, EntityUid thing)
    {
        return _prison.Allows(uid, thing) && _paths.TryFindNear(reach, Transform(thing).Coordinates, 1, out _, out _);
    }

    public bool WantsGarden(EntityUid uid)
    {
        return TryComp<StationVisitorCraftComponent>(uid, out var craft)
            && (craft.Job != GardenJob.None || _timing.CurTime >= craft.NextGarden);
    }

    public bool FindGarden(EntityUid uid)
    {
        if (!TryComp<StationVisitorCraftComponent>(uid, out var craft))
            return false;

        if (craft.Job == GardenJob.None && !TryPickJob(uid, craft))
        {
            craft.NextGarden = Pause(uid, 2f, 4f);
            return false;
        }

        craft.GardenUntil = null;
        EntityUid? goal;
        if (craft.Job == GardenJob.Store)
            goal = craft.Crop.Count > 0 && !_inventory.IsWornOrCarried(uid, craft.Crop[0]) ? craft.Crop[0] : craft.Store;
        else if (craft.Tool is { } tool && !_inventory.IsHolding(uid, tool.Item))
            goal = _pantry.Place(uid, tool) ?? uid;
        else
            goal = craft.Source ?? craft.Tray;

        if (goal is not { } place || TerminatingOrDeleted(place))
            return false;

        // What is already in the bag needs no walk.
        if (place != uid)
            _visitors.SetMoveTarget(uid, place);
        return true;
    }

    public VisitorStep GardenStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorCraftComponent>(uid, out var craft))
            return VisitorStep.Failed;

        if (craft.Job == GardenJob.Store)
            return StoreStep(uid, craft);

        if (craft.Tray is not { } tray || !TryComp<PlantHolderComponent>(tray, out var holder))
            return VisitorStep.Failed;

        if (craft.Tool is { } tool && !_inventory.IsHolding(uid, tool.Item))
            return _pantry.TryTake(uid, tool) ? VisitorStep.Done : VisitorStep.Failed;

        if (craft.Source is { } source)
            return VisitSource(uid, craft, source);

        if (!_transform.InRange(uid, tray, WorkRange))
            return VisitorStep.Failed;

        // Somebody else may have done it on the way.
        if (!IsNeeded(craft.Job, holder))
            return EndJob(uid, craft, false);

        if (craft.GardenUntil is not { } until)
        {
            craft.GardenUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(3f, 7f));
            _persona.Gesture(uid, $"garden-{craft.Job.ToString().ToLowerInvariant()}");
            return VisitorStep.Running;
        }

        if (_timing.CurTime < until)
            return VisitorStep.Running;

        switch (craft.Job)
        {
            case GardenJob.Harvest:
                // Bare hands are enough for everything but wood.
                _inventory.StowHeldItems(uid);
                Remember(craft, holder.Seed);
                if (!_plants.DoHarvest(tray, uid, holder))
                    return VisitorStep.Failed;
                break;
            case GardenJob.Clear:
                _plants.RemovePlant(tray, holder);
                break;
            case GardenJob.Weed:
                holder.WeedLevel = 0;
                _plants.UpdateSprite(tray, holder);
                break;
            case GardenJob.Water:
                _plants.AdjustWater(tray, Math.Max(0f, holder.MaxWater - holder.WaterLevel), holder);
                _audio.PlayPvs(WaterSound, tray, AudioParams.Default.WithVolume(-4f).WithVariation(0.1f));
                _plants.UpdateSprite(tray, holder);
                break;
            case GardenJob.Feed:
                _plants.AdjustNutrient(tray, Math.Max(0f, holder.MaxNutrition - holder.NutritionLevel), holder);
                _plants.UpdateSprite(tray, holder);
                break;
            case GardenJob.Plant:
                if (craft.Tool is not { Item: var seed } || TerminatingOrDeleted(seed))
                    return VisitorStep.Failed;

                _interaction.InteractUsing(uid, seed, tray, Transform(tray).Coordinates);
                if (holder.Seed == null)
                    return VisitorStep.Failed;
                Remember(craft, holder.Seed);
                break;
        }

        return EndJob(uid, craft, true);
    }

    public void StopGarden(EntityUid uid, bool failed)
    {
        if (!TryComp<StationVisitorCraftComponent>(uid, out var craft))
            return;

        PutToolDown(uid, craft);
        foreach (var item in craft.Crop)
        {
            if (!TerminatingOrDeleted(item) && _inventory.IsWornOrCarried(uid, item))
                LayDown(uid, item);
        }

        if (failed && craft.Job == GardenJob.Store)
            craft.NextStore = Pause(uid, 3f, 6f);
        ClearJob(craft);
        if (failed)
            craft.NextGarden = Pause(uid, 1f, 2f);
    }

    private VisitorStep EndJob(EntityUid uid, StationVisitorCraftComponent craft, bool done)
    {
        if (done)
        {
            _debug.LogAction(uid, "visitor-garden", craft.Tray ?? craft.Store, $"{craft.Job}");
            _persona.Feel(uid, "gardened", 12, 12f);
            craft.GardenJobs++;
        }

        // A bed after a bed, and then enough for now.
        if (craft.GardenJobs >= JobsInARow)
        {
            craft.GardenJobs = 0;
            craft.NextGarden = Pause(uid, 6f, 12f);
        }
        else
        {
            craft.NextGarden = _timing.CurTime + TimeSpan.FromSeconds(2);
        }

        PutToolDown(uid, craft);
        ClearJob(craft);
        return VisitorStep.Done;
    }

    private void PutToolDown(EntityUid uid, StationVisitorCraftComponent craft)
    {
        if (craft.Tool is { Item: var tool } && !TerminatingOrDeleted(tool) && _inventory.IsHolding(uid, tool))
            _inventory.TryPutDown(uid, tool);
    }

    private void LayDown(EntityUid uid, EntityUid item)
    {
        if (_inventory.TryPutDown(uid, item))
            return;

        _inventory.Free(item);
        _transform.SetCoordinates(item, Transform(uid).Coordinates);
    }

    private static void Remember(StationVisitorCraftComponent craft, SeedData? seed)
    {
        if (seed != null)
            craft.Favourite = seed.Name;
    }

    /// <summary>
    /// Gathers an armful of fruits and takes them to a crate or a fridge.
    /// </summary>
    private VisitorStep StoreStep(EntityUid uid, StationVisitorCraftComponent craft)
    {
        if (craft.Store is not { } store || TerminatingOrDeleted(store))
            return VisitorStep.Failed;

        if (craft.Crop.Count > 0 && !_inventory.IsWornOrCarried(uid, craft.Crop[0]))
        {
            if (!_transform.InRange(uid, craft.Crop[0], WorkRange))
                return VisitorStep.Failed;

            var taken = craft.Crop.FindAll(item => _needs.IsLoose(item) && _transform.InRange(uid, item, WorkRange) && _inventory.TryPickupLoose(uid, item));
            craft.Crop.Clear();
            if (taken.Count == 0)
                return VisitorStep.Failed;

            craft.Crop.AddRange(taken);
            _persona.Gesture(uid, "garden-store");
            return VisitorStep.Done;
        }

        if (!_transform.InRange(uid, store, WorkRange))
            return VisitorStep.Failed;

        var stored = 0;
        foreach (var item in craft.Crop)
        {
            if (TerminatingOrDeleted(item) || !_inventory.IsWornOrCarried(uid, item))
                continue;

            // A machine takes things only from a hand.
            _inventory.TryBringToHand(uid, item);
            if (_pantry.TryPut(uid, item, store))
                stored++;
        }

        return stored > 0 ? EndJob(uid, craft, true) : VisitorStep.Failed;
    }

    private static void ClearJob(StationVisitorCraftComponent craft)
    {
        craft.Job = GardenJob.None;
        craft.Tray = null;
        craft.Tool = null;
        craft.Source = null;
        craft.WantedSeed = null;
        craft.GardenUntil = null;
        craft.Crop.Clear();
        craft.Store = null;
    }

    private bool TryPickJob(EntityUid uid, StationVisitorCraftComponent craft)
    {
        ClearJob(craft);
        var place = Transform(uid).Coordinates;
        var trays = _lookup.GetEntitiesInRange<PlantHolderComponent>(place, Range(uid));
        if (trays.Count == 0 || _paths.GetReach(uid, ReachLimit) is not { } reach)
            return false;

        var best = float.MaxValue;
        bool? seeds = null;
        PantryItem? seed = null;
        EntityUid? machine = null;
        foreach (var tray in trays)
        {
            var job = JobAt(tray);
            if (job == GardenJob.None || IsTaken(uid, tray) || !IsReachable(uid, reach, tray))
                continue;

            if (job == GardenJob.Plant && !(seeds ??= TryFindSeed(uid, craft.Favourite, reach, out seed, out machine)))
                continue;

            // The kind of work matters more than a few steps.
            if (!place.TryDistance(EntityManager, Transform(tray).Coordinates, out var distance))
                continue;

            distance += (int) job * 10f;
            if (distance >= best)
                continue;

            best = distance;
            craft.Job = job;
            craft.Tray = tray;
        }

        // Ripe fruits, weeds, and dry beds come before tidying up, and new seeds after it.
        if (craft.Job is GardenJob.None or GardenJob.Plant && TryPlanStore(uid, craft, reach))
        {
            craft.Job = GardenJob.Store;
            craft.Tray = null;
        }
        else if (craft.Job == GardenJob.Plant)
        {
            craft.Tool = seed;
            craft.Source = machine;
        }

        return craft.Job != GardenJob.None;
    }

    private static GardenJob JobAt(PlantHolderComponent tray)
    {
        foreach (var job in new[] { GardenJob.Harvest, GardenJob.Clear, GardenJob.Weed, GardenJob.Water, GardenJob.Feed, GardenJob.Plant })
        {
            if (IsNeeded(job, tray))
                return job;
        }

        return GardenJob.None;
    }

    private static bool IsNeeded(GardenJob job, PlantHolderComponent tray)
    {
        return job switch
        {
            GardenJob.Harvest => tray is { Seed: not null, Harvest: true, Dead: false },
            GardenJob.Clear => tray is { Seed: not null, Dead: true },
            GardenJob.Weed => tray.WeedLevel >= Overgrown,
            GardenJob.Water => tray.WaterLevel < Poor,
            GardenJob.Feed => tray.NutritionLevel < Poor,
            GardenJob.Plant => tray.Seed == null,
            _ => false,
        };
    }

    private bool IsTaken(EntityUid uid, EntityUid tray)
    {
        var query = EntityQueryEnumerator<StationVisitorCraftComponent>();
        while (query.MoveNext(out var other, out var craft))
        {
            if (other != uid && (craft.Tray == tray || craft.Oven == tray || craft.Grill == tray || craft.Grinder == tray))
                return true;
        }

        return false;
    }

    private bool TryPlanStore(EntityUid uid, StationVisitorCraftComponent craft, PathReach reach)
    {
        if (_timing.CurTime < craft.NextStore)
            return false;

        var crop = new List<EntityUid>();
        foreach (var fruit in _lookup.GetEntitiesInRange<ProduceComponent>(Transform(uid).Coordinates, Range(uid), LookupFlags.Uncontained))
        {
            if (_needs.IsLoose(fruit) && IsReachable(uid, reach, fruit))
                crop.Add(fruit);
        }

        if (crop.Count < MuchHarvest || !_pantry.TryFindStore(uid, reach, Range(uid), crop[0], out var store))
            return false;

        // Only what lies together is worth one walk.
        var first = crop[0];
        craft.Crop.Add(first);
        foreach (var fruit in crop)
        {
            if (fruit != first && craft.Crop.Count < Armful && _transform.InRange(first, fruit, ArmfulRange))
                craft.Crop.Add(fruit);
        }

        craft.Store = store;
        return true;
    }

    /// <summary>
    /// Seeds of the favourite plant first: a packet, then the machine, then a fruit for the extractor. After that, any seeds at all.
    /// </summary>
    /// <param name="seed">A packet, or a fruit when <paramref name="machine"/> is the extractor.</param>
    private bool TryFindSeed(EntityUid uid, string? favourite, PathReach reach, out PantryItem? seed, out EntityUid? machine)
    {
        seed = null;
        machine = null;
        var packets = _pantry.Look(uid, reach, Range(uid), HasComp<SeedComponent>);
        var fruits = TryFindExtractor(uid, reach, out var extractor) ? _pantry.Look(uid, reach, Range(uid), HasSeeds) : new List<PantryItem>();
        var vends = new List<EntityUid>();
        foreach (var vend in _lookup.GetEntitiesInRange<VendingMachineComponent>(Transform(uid).Coordinates, Range(uid)))
        {
            if (!vend.Comp.Broken
                && _power.IsPowered(vend.Owner)
                && _access.IsAllowed(uid, vend)
                && PickSeed(vend, null) != null
                && IsReachable(uid, reach, vend))
                vends.Add(vend);
        }

        foreach (var wanted in favourite == null ? new string?[] { null } : new[] { favourite, null })
        {
            foreach (var packet in packets)
            {
                if (wanted != null && SeedName(packet.Item) != wanted)
                    continue;

                seed = packet;
                return true;
            }

            foreach (var vend in vends)
            {
                if (!TryComp<VendingMachineComponent>(vend, out var stock) || PickSeed((vend, stock), wanted) == null)
                    continue;

                machine = vend;
                return true;
            }

            foreach (var fruit in fruits)
            {
                if (wanted != null && SeedName(fruit.Item) != wanted)
                    continue;

                seed = fruit;
                machine = extractor;
                return true;
            }
        }

        return false;
    }

    private bool TryFindExtractor(EntityUid uid, PathReach reach, out EntityUid extractor)
    {
        extractor = default;
        foreach (var machine in _lookup.GetEntitiesInRange<SeedExtractorComponent>(Transform(uid).Coordinates, Range(uid)))
        {
            if (!_power.IsPowered(machine.Owner) || !IsReachable(uid, reach, machine))
                continue;

            extractor = machine;
            return true;
        }

        return false;
    }

    private bool HasSeeds(EntityUid fruit)
    {
        return TryComp<ProduceComponent>(fruit, out var produce) && _botany.TryGetSeed(produce, out var seed) && !seed.Seedless;
    }

    private string? SeedName(EntityUid item)
    {
        if (TryComp<SeedComponent>(item, out var packet) && _botany.TryGetSeed(packet, out var seed))
            return seed.Name;

        return TryComp<ProduceComponent>(item, out var produce) && _botany.TryGetSeed(produce, out var grown) ? grown.Name : null;
    }

    private string? PickSeed(Entity<VendingMachineComponent> vend, string? favourite)
    {
        var options = new List<string>();
        foreach (var entry in _vending.GetAvailableInventory(vend, vend.Comp))
        {
            if (entry is not { Type: InventoryType.Regular, Amount: > 0 }
                || !_proto.TryIndex<EntityPrototype>(entry.ID, out var item)
                || !item.TryComp(out SeedComponent? packet, _factory)
                || favourite != null && (!_botany.TryGetSeed(packet, out var seed) || seed.Name != favourite))
                continue;

            options.Add(entry.ID);
        }

        return options.Count == 0 ? null : _random.Pick(options);
    }

    /// <summary>
    /// Takes a packet out of the machine, or seeds out of a fruit, and then goes on to the tray.
    /// </summary>
    private VisitorStep VisitSource(EntityUid uid, StationVisitorCraftComponent craft, EntityUid source)
    {
        if (TerminatingOrDeleted(source) || !_transform.InRange(uid, source, WorkRange))
            return VisitorStep.Failed;

        if (craft.WantedSeed == null)
        {
            if (!_power.IsPowered(source))
                return VisitorStep.Failed;

            if (TryComp<VendingMachineComponent>(source, out var vend))
            {
                if (vend.Ejecting || vend.Denying)
                    return VisitorStep.Running;

                if (vend.Broken || (PickSeed((source, vend), craft.Favourite) ?? PickSeed((source, vend), null)) is not { } wanted)
                    return VisitorStep.Failed;

                craft.WantedSeed = wanted;
                craft.GardenUntil = _timing.CurTime + vend.EjectDelay + TimeSpan.FromSeconds(6);
                _vending.AuthorizedVend(source, uid, InventoryType.Regular, wanted, vend);
                return VisitorStep.Running;
            }

            if (craft.Tool is not { Item: var fruit } || SeedName(fruit) is not { } name)
                return VisitorStep.Failed;

            _persona.Gesture(uid, "garden-extract");
            _interaction.InteractUsing(uid, fruit, source, Transform(source).Coordinates);
            craft.Tool = null;
            craft.Favourite = name;
            craft.WantedSeed = name;
            craft.GardenUntil = _timing.CurTime + TimeSpan.FromSeconds(4);
            return VisitorStep.Running;
        }

        foreach (var packet in _lookup.GetEntitiesInRange<SeedComponent>(Transform(source).Coordinates, DropRange, LookupFlags.Uncontained))
        {
            if (!_needs.IsLoose(packet) || MetaData(packet).EntityPrototype?.ID != craft.WantedSeed && SeedName(packet) != craft.WantedSeed)
                continue;

            craft.Tool = new PantryItem(packet, null);
            craft.Source = null;
            return VisitorStep.Done;
        }

        return _timing.CurTime < craft.GardenUntil ? VisitorStep.Running : VisitorStep.Failed;
    }
}

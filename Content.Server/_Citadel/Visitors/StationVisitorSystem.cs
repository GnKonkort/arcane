using System.Linq;
using Content.Goobstation.Shared.Vehicles;
using Content.Server._Citadel.NPC;
using Content.Server.AlertLevel;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Cargo.Components;
using Content.Server.Chat.Systems;
using Content.Server.Humanoid;
using Content.Server.NPC.HTN;
using Content.Server.Shuttles.Components;
using Content.Server.Shuttles.Systems;
using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Content.Shared._Arcane.ERP;
using Content.Shared._Arcane.WashingMachine.Events;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Access.Systems;
using Content.Shared.Body.Components;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Part;
using Content.Shared.Atmos.Components;
using Content.Shared.Bed.Cryostorage;
using Content.Shared.Body.Systems;
using Content.Shared.Buckle.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Buckle;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Implants.Components;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Kitchen;
using Content.Server.Tabletop.Components;
using Content.Shared.Audio.Jukebox;
using Content.Shared.Item;
using Content.Shared.Mobs.Systems;
using Content.Server.Stack;
using Content.Shared.Mobs;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Nutrition;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Paper;
using Content.Shared.Pinpointer;
using Content.Shared.Preferences;
using Content.Shared.Research.Components;
using Content.Shared.Research.Prototypes;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Content.Shared.Shuttles.Components;
using Content.Shared.Station;
using Content.Shared.UserInterface;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using System.Numerics;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Spawns station visitors, runs their dialog and needs, and sends them between open station beacons.
/// </summary>
public sealed partial class StationVisitorSystem : EntitySystem
{
    private const float RecallSpeedMultiplier = 2.4f;
    private static readonly ProtoId<DamageTypePrototype> BluntDamage = "Blunt";
    private static readonly string[] PublicBeaconTexts =
    [
        "station-beacon-service",
        "station-beacon-kitchen",
        "station-beacon-bar",
        "station-beacon-botany",
        "station-beacon-janitor",
        "station-beacon-library",
        "station-beacon-chapel",
        "station-beacon-theater",
        "station-beacon-dorms",
    ];

    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly HumanoidAppearanceSystem _humanoid = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly SharedStationSpawningSystem _spawning = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedIdCardSystem _idCard = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly HTNSystem _htn = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedItemSystem _items = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly ArrivalsSystem _arrivals = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly GasTankSystem _gasTanks = default!;
    [Dependency] private readonly AlertLevelSystem _alerts = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly NpcInventorySystem _npcInventory = default!;
    [Dependency] private readonly StomachSystem _stomach = default!;
    [Dependency] private readonly StackSystem _stacks = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _speed = default!;
    [Dependency] private readonly StationVisitorSocialSystem _social = default!;
    [Dependency] private readonly StationVisitorPersonalitySystem _personality = default!;
    [Dependency] private readonly StationVisitorMindSystem _mind = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;
    [Dependency] private readonly StationVisitorBeaconSystem _beacons = default!;
    [Dependency] private readonly LodgerMonitorSystem _lodgers = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<StationVisitorSpawnerComponent, MapInitEvent>(OnSpawnerMapInit);
        SubscribeLocalEvent<StationVisitorComponent, MapInitEvent>(OnVisitorMapInit);
        SubscribeLocalEvent<StationVisitorComponent, GetVerbsEvent<InteractionVerb>>(OnGetVerbs);
        SubscribeLocalEvent<StationVisitorComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<StationVisitorComponent, ArousalOrgasmEvent>(OnOrgasm);
        SubscribeLocalEvent<StationVisitorLaundryComponent, WashingMachineWashedEvent>(OnLaundryWashed);
        SubscribeLocalEvent<StationVisitorComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
        SubscribeLocalEvent<StationVisitorComponent, MobStateChangedEvent>(OnVisitorMobState);

        Subs.BuiEvents<StationVisitorComponent>(StationVisitorUiKey.Key, subs =>
        {
            subs.Event<StationVisitorAskMessage>(OnAsk);
            subs.Event<StationVisitorFollowMessage>(OnFollow);
            subs.Event<StationVisitorStopFollowMessage>(OnStopFollow);
            subs.Event<StationVisitorLeaveMessage>(OnLeave);
            subs.Event<StationVisitorTalkMessage>(OnTalk);
        });
    }

    private void OnSpawnerMapInit(Entity<StationVisitorSpawnerComponent> ent, ref MapInitEvent args)
    {
        var station = _stations.GetOwningStation(ent);
        if (station != null && TryGetSpawnCoordinates(station.Value, out var coords))
            SpawnVisitor(coords, station);
        else
            SpawnVisitor(Transform(ent).Coordinates, station);
        QueueDel(ent);
    }

    private void OnVisitorMapInit(Entity<StationVisitorComponent> ent, ref MapInitEvent args)
    {
        _ui.SetUi(ent.Owner, StationVisitorUiKey.Key, new InterfaceData("Content.Client._Citadel.Visitors.StationVisitorBoundUserInterface"));
        ent.Comp.NextDestination = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(25f, 50f));
        if (ent.Comp.ArrivedAt == TimeSpan.Zero)
            ent.Comp.ArrivedAt = _timing.CurTime;
        _social.InitializeVisitor(ent, ent.Comp.Station);
        _needs.InitializeVisitor(ent);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<StationVisitorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var visitor, out var xform))
        {
            if (!_mobState.IsAlive(uid))
                continue;

            UpdateMedicine(uid, visitor);
            UpdateTransport(uid, visitor, xform);
            UpdateProduction(uid, visitor);
            UpdateWheelchair(uid, visitor, xform);
            UpdateTimeout(uid, visitor);
            UpdateLeave(uid, visitor, xform);
            UpdateRecallTimeout(uid, visitor);
            _mind.TickLook(uid);
            SyncBlackboard((uid, visitor));
        }
    }

    public bool CanStationReceiveVisitors(EntityUid station)
    {
        return !GetRecord(station).ArrivalsBlocked && TryGetSpawnCoordinates(station, out _);
    }

    public int GetArrivalGroupSize(EntityUid station)
    {
        return StationVisitorEconomy.ArrivalGroupSize(GetRecord(station).Popularity);
    }

    public int SpawnVisitorGroup(EntityUid station, int count, bool force = false)
    {
        var record = GetRecord(station);
        if (!force && record.ArrivalsBlocked)
            return 0;

        if (!force && !string.Equals(_alerts.GetLevel(station), "green", StringComparison.OrdinalIgnoreCase))
            return 0;

        var spawned = 0;
        var remaining = StationVisitorEconomy.MaxVisitors(record.Popularity) - CountVisitors(station);
        count = Math.Min(count, Math.Max(remaining, 0));
        for (var i = 0; i < count; i++)
        {
            if (!TryGetSpawnCoordinates(station, out var coords))
                break;

            if (SpawnVisitor(coords, station) != null)
                spawned++;
        }

        return spawned;
    }

    public StationVisitorRecordComponent GetRecord(EntityUid station)
    {
        if (TryComp(station, out StationVisitorRecordComponent? record))
        {
            if (record.Popularity == 0 && record.TotalVisitors == 0 && record.SuccessfulServices == 0)
                record.Popularity = StationVisitorEconomy.StartingPopularity;

            return record;
        }

        record = AddComp<StationVisitorRecordComponent>(station);
        record.Popularity = StationVisitorEconomy.StartingPopularity;
        return record;
    }

    public int CountVisitors(EntityUid station)
    {
        var count = 0;
        var query = EntityQueryEnumerator<StationVisitorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var visitor, out var xform))
        {
            if (BelongsToStation(uid, visitor, xform, station))
                count++;
        }

        return count;
    }

    public void RecallAll(EntityUid station)
    {
        var query = EntityQueryEnumerator<StationVisitorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var visitor, out var xform))
        {
            if (!BelongsToStation(uid, visitor, xform, station))
                continue;

            BeginRecall((uid, visitor));
        }
    }

    public bool TryForceCall(EntityUid station, out int spawned, out string error)
    {
        spawned = 0;
        error = string.Empty;
        var record = GetRecord(station);
        if (_timing.CurTime < record.NextForcedCall)
        {
            error = "station-visitor-console-cooldown";
            return false;
        }

        if (!TryGetSpawnCoordinates(station, out _))
        {
            error = "station-visitor-console-no-spawn";
            return false;
        }

        spawned = SpawnVisitorGroup(station, GetArrivalGroupSize(station), force: true);
        if (spawned <= 0)
        {
            error = "station-visitor-console-no-room";
            return false;
        }

        record.NextForcedCall = _timing.CurTime + StationVisitorEconomy.ForceCallCooldown;
        return true;
    }

    public void SetArrivalsBlocked(EntityUid station, bool blocked)
    {
        GetRecord(station).ArrivalsBlocked = blocked;
    }

    public void SetSpawnMode(EntityUid station, StationVisitorSpawnMode mode)
    {
        GetRecord(station).SpawnMode = mode;
    }

    private bool BelongsToStation(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform, EntityUid station)
    {
        if (visitor.Station == station)
            return true;

        return _stations.GetOwningStation(uid, xform) == station || IsOnArrivalsOrShuttle(uid, station);
    }

    private bool IsOnArrivalsOrShuttle(EntityUid uid, EntityUid station)
    {
        var grid = Transform(uid).GridUid;
        if (grid == null)
            return false;

        if (HasComp<ArrivalsSourceComponent>(grid.Value))
            return true;

        return TryComp<ArrivalsShuttleComponent>(grid.Value, out var shuttle) && shuttle.Station == station;
    }

    private bool TryGetSpawnCoordinates(EntityUid station, out EntityCoordinates coords)
    {
        coords = default;
        var mode = GetRecord(station).SpawnMode;
        var hasArrivals = TryGetDockedArrivals(station, out var arrivals);
        var hasCryo = TryGetCryoCoordinates(station, out var cryo);

        switch (mode)
        {
            case StationVisitorSpawnMode.Arrivals:
                if (!hasArrivals)
                    return false;
                coords = arrivals;
                return true;
            case StationVisitorSpawnMode.Cryo:
                if (!hasCryo)
                    return false;
                coords = cryo;
                return true;
            default:
                if (hasArrivals && hasCryo)
                {
                    coords = _random.Prob(0.5f) ? arrivals : cryo;
                    return true;
                }

                if (hasArrivals)
                {
                    coords = arrivals;
                    return true;
                }

                if (hasCryo)
                {
                    coords = cryo;
                    return true;
                }

                return false;
        }
    }

    private bool TryGetArrivalCoordinates(EntityUid station, out EntityCoordinates coords)
    {
        return TryGetDockedArrivals(station, out coords) || TryGetCryoCoordinates(station, out coords);
    }

    private bool TryGetDockedArrivals(EntityUid station, out EntityCoordinates coords)
    {
        coords = default;
        if (!_arrivals.Enabled)
            return false;

        var shuttles = EntityQueryEnumerator<ArrivalsShuttleComponent, TransformComponent>();
        while (shuttles.MoveNext(out var shuttleUid, out var shuttle, out var shuttleXform))
        {
            if (shuttle.Station != station || shuttleXform.GridUid == null || HasComp<FTLComponent>(shuttleUid))
                continue;

            if (TryPickGridTile(shuttleUid, out coords))
                return true;
        }

        return false;
    }

    private bool TryGetCryoCoordinates(EntityUid station, out EntityCoordinates coords)
    {
        coords = default;
        var options = new List<EntityCoordinates>();
        var query = EntityQueryEnumerator<CryostorageComponent, TransformComponent>();
        while (query.MoveNext(out var cryo, out _, out var xform))
        {
            if (_stations.GetOwningStation(cryo, xform) != station)
                continue;

            options.Add(xform.Coordinates);
        }

        if (options.Count == 0)
            return false;

        coords = _random.Pick(options);
        return true;
    }

    private bool TryPickSpawn(MapId map, EntityUid? station, out EntityCoordinates coords)
    {
        coords = default;
        var points = new List<EntityCoordinates>();
        var query = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var spawn, out var xform))
        {
            if (spawn.SpawnType != SpawnPointType.LateJoin || xform.MapID != map)
                continue;

            if (station != null && _stations.GetOwningStation(uid, xform) != station)
                continue;

            points.Add(xform.Coordinates);
        }

        if (points.Count == 0)
            return false;

        coords = _random.Pick(points);
        return true;
    }

    public EntityUid? SpawnVisitor(EntityCoordinates coordinates, EntityUid? station)
    {
        var profile = HumanoidCharacterProfile.Random();
        if (profile.Sex != Sex.Male)
            profile.Appearance = profile.Appearance.WithFacialHairStyleName(HairStyles.DefaultFacialHairStyle);

        if (!_proto.TryIndex<SpeciesPrototype>(profile.Species, out var species))
            return null;

        var uid = SpawnAtPosition(species.Prototype, coordinates);
        _humanoid.LoadProfile(uid, profile);
        _meta.SetEntityName(uid, profile.Name);

        var visitor = EnsureComp<StationVisitorComponent>(uid);
        visitor.ArrivedAt = _timing.CurTime;
        visitor.Station = station;
        if (station != null)
            GetRecord(station.Value).TotalVisitors++;
        var nearby = SnapshotLooseItems(coordinates);
        DressVisitor(uid, visitor);
        EnsureCarryBag(uid);
        DeleteNewLooseItems(coordinates, nearby, uid);
        AssignNeed(uid, visitor, station);
        SetupNpc(uid);
        _social.InitializeVisitor(uid, station);
        _personality.InitializeVisitor(uid, visitor.JobId);
        _mind.InitializeVisitor(uid);
        _needs.InitializeVisitor(uid);
        return uid;
    }

    private HashSet<EntityUid> SnapshotLooseItems(EntityCoordinates coordinates)
    {
        return _lookup.GetEntitiesInRange(coordinates, 0.8f, LookupFlags.Uncontained);
    }

    private void DeleteNewLooseItems(EntityCoordinates coordinates, HashSet<EntityUid> before, EntityUid visitor)
    {
        foreach (var ent in _lookup.GetEntitiesInRange(coordinates, 0.8f, LookupFlags.Uncontained))
        {
            if (ent == visitor || before.Contains(ent) || !HasComp<ItemComponent>(ent))
                continue;

            QueueDel(ent);
        }
    }

    private void DressVisitor(EntityUid uid, StationVisitorComponent visitor)
    {
        var jobs = _proto.EnumeratePrototypes<JobPrototype>()
            .Where(job => job.SetPreference && job.StartingGear != null && job.ID != "Visitor")
            .ToList();

        JobPrototype? job = jobs.Count > 0 ? _random.Pick(jobs) : null;
        if (job?.StartingGear != null)
            _spawning.EquipStartingGear(uid, job.StartingGear.Value, raiseEvent: false);

        visitor.JobId = job?.ID ?? string.Empty;
        visitor.JobName = job?.LocalizedName ?? Loc.GetString("job-name-visitor");
        StripWeapons(uid);
        if (IsPlasmaman(uid))
            DressPlasmaman(uid, job?.ID);
        else
            EnsureClothes(uid);
        GiveVisitorId(uid, visitor);
    }

    private bool IsPlasmaman(EntityUid uid)
    {
        return TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) && humanoid.Species == "Plasmaman";
    }

    private void DressPlasmaman(EntityUid uid, string? jobId)
    {
        ReplaceSlot(uid, "jumpsuit", PickEnviro("ClothingUniformEnvirosuit", jobId, "ClothingUniformEnvirosuit"));
        ReplaceSlot(uid, "head", PickEnviro("ClothingHeadEnvirohelm", jobId, "ClothingHeadEnvirohelm"));
        ReplaceSlot(uid, "gloves", PickEnviro("ClothingHandsGlovesEnvirogloves", jobId, "ClothingHandsGlovesEnvirogloves"));

        if (!_inventory.TryGetSlotEntity(uid, "suitstorage", out var stored) || !HasComp<GasTankComponent>(stored))
            TryWear(uid, "suitstorage", "PlasmaTankFilledInternals");

        if (_inventory.TryGetSlotEntity(uid, "suitstorage", out var tank) && TryComp<GasTankComponent>(tank, out var gas))
            _gasTanks.ConnectToInternals((tank.Value, gas), uid);
    }

    private string PickEnviro(string prefix, string? jobId, string fallback)
    {
        if (jobId != null)
        {
            var direct = prefix + jobId;
            if (_proto.HasIndex<EntityPrototype>(direct))
                return direct;

            var alias = jobId switch
            {
                "HeadOfPersonnel" => "HoP",
                "ChiefMedicalOfficer" => "CMO",
                "HeadOfSecurity" => "HoS",
                _ => null,
            };
            if (alias != null && _proto.HasIndex<EntityPrototype>(prefix + alias))
                return prefix + alias;
        }

        return fallback;
    }

    private void ReplaceSlot(EntityUid uid, string slot, string prototype)
    {
        if (_inventory.TryGetSlotEntity(uid, slot, out var existing))
        {
            var proto = MetaData(existing.Value).EntityPrototype?.ID;
            if (proto == prototype)
                return;

            _inventory.TryUnequip(uid, slot, silent: true, force: true);
            QueueDel(existing.Value);
        }

        TryWear(uid, slot, prototype);
    }

    private void EnsureClothes(EntityUid uid)
    {
        if (!_inventory.TryGetSlotEntity(uid, "jumpsuit", out _) && !_inventory.TryGetSlotEntity(uid, "outerClothing", out _))
        {
            var jumpsuit = _random.Pick(new[]
            {
                "ClothingUniformJumpsuitColorGrey",
                "ClothingUniformJumpsuitColorBlack",
                "ClothingUniformJumpsuitColorBlue",
                "ClothingUniformJumpsuitColorGreen",
                "ClothingUniformJumpsuitColorWhite",
                "ClothingUniformJumpsuitColorBrown",
            });
            TryWear(uid, "jumpsuit", jumpsuit);
        }

        if (!_inventory.TryGetSlotEntity(uid, "shoes", out _))
            TryWear(uid, "shoes", "ClothingShoesColorBlack");
    }

    private void EnsureCarryBag(EntityUid uid)
    {
        if (_inventory.TryGetSlotEntity(uid, "back", out var back) && HasComp<StorageComponent>(back))
            return;

        if (_inventory.TryGetSlotEntity(uid, "belt", out var belt) && HasComp<StorageComponent>(belt))
            return;

        TryWear(uid, "back", "ClothingBackpackSatchel");
    }

    private void TryWear(EntityUid uid, string slot, string prototype)
    {
        var item = SpawnAtPosition(prototype, Transform(uid).Coordinates);
        if (!_inventory.TryEquip(uid, item, slot, silent: true, force: true))
            QueueDel(item);
    }

    private void StripWeapons(EntityUid uid)
    {
        if (_inventory.TryGetSlots(uid, out var slots))
        {
            foreach (var slot in slots)
            {
                if (_inventory.TryGetSlotEntity(uid, slot.Name, out var item) && HasComp<GunComponent>(item))
                    QueueDel(item.Value);
            }
        }

        if (!TryComp<HandsComponent>(uid, out var hands))
            return;

        foreach (var hand in hands.Hands.Keys.ToArray())
        {
            if (_hands.TryGetHeldItem(uid, hand, out var held) && HasComp<GunComponent>(held))
                QueueDel(held.Value);
        }
    }

    private void GiveVisitorId(EntityUid uid, StationVisitorComponent visitor)
    {
        if (_inventory.TryGetSlotEntity(uid, "id", out var existing))
        {
            _inventory.TryUnequip(uid, "id", silent: true, force: true);
            QueueDel(existing.Value);
        }

        var pda = SpawnAtPosition("VisitorPDA", Transform(uid).Coordinates);
        if (!_inventory.TryEquip(uid, pda, "id", silent: true, force: true))
            QueueDel(pda);

        if (_inventory.TryGetSlotEntity(uid, "id", out var idSlot) && _idCard.TryGetIdCard(idSlot.Value, out var card))
        {
            _idCard.TryChangeFullName(card.Owner, Name(uid), card.Comp);
            _idCard.TryChangeJobTitle(card.Owner, visitor.JobName, card.Comp);
        }
    }

    /// <summary>
    /// Gives a lodger a service or production task that the usual hand-in can finish.
    /// </summary>
    public void AssignLodgerTask(EntityUid uid, StationVisitorComponent visitor)
    {
        visitor.Completed = false;
        visitor.Paid = false;
        visitor.NeedKnown = true;
        visitor.WantedPrototype = null;
        visitor.WantedName = string.Empty;
        var station = visitor.Station ?? _stations.GetOwningStation(uid);
        visitor.Need = _random.Prob(0.55f) ? StationVisitorNeed.Service : StationVisitorNeed.Production;
        visitor.Task = visitor.Need == StationVisitorNeed.Production
            ? StationVisitorTask.Produce
            : _random.Pick(new[]
            {
                StationVisitorTask.Drink,
                StationVisitorTask.Dish,
                StationVisitorTask.Laundry,
                StationVisitorTask.Intimate,
                StationVisitorTask.Write,
                StationVisitorTask.FindItem,
            });

        switch (visitor.Task)
        {
            case StationVisitorTask.FindItem:
                visitor.FindKind = _random.Pick(Enum.GetValues<StationVisitorFindKind>());
                break;
            case StationVisitorTask.Drink:
                PickDrink(visitor);
                break;
            case StationVisitorTask.Dish:
                PickDish(visitor);
                break;
            case StationVisitorTask.Produce:
                PickProduction(uid, visitor, station);
                break;
            case StationVisitorTask.Laundry:
                SpawnLaundry(uid, visitor);
                break;
        }
    }

    private void AssignNeed(EntityUid uid, StationVisitorComponent visitor, EntityUid? station)
    {
        visitor.Need = PickNeed();
        visitor.Task = visitor.Need switch
        {
            StationVisitorNeed.Service => _random.Pick(new[]
            {
                StationVisitorTask.Drink,
                StationVisitorTask.Dish,
                StationVisitorTask.Laundry,
                StationVisitorTask.Intimate,
                StationVisitorTask.Write,
                StationVisitorTask.FindItem,
            }),
            StationVisitorNeed.Production => StationVisitorTask.Produce,
            StationVisitorNeed.Transport => StationVisitorTask.Escort,
            _ => _random.Pick(new[]
            {
                StationVisitorTask.Implant,
                StationVisitorTask.ReplaceOrgan,
                StationVisitorTask.AttachArm,
                StationVisitorTask.Heal,
            }),
        };

        switch (visitor.Task)
        {
            case StationVisitorTask.FindItem:
                visitor.FindKind = _random.Pick(Enum.GetValues<StationVisitorFindKind>());
                break;
            case StationVisitorTask.Drink:
                PickDrink(visitor);
                break;
            case StationVisitorTask.Dish:
                PickDish(visitor);
                break;
            case StationVisitorTask.Produce:
                PickProduction(uid, visitor, station);
                break;
            case StationVisitorTask.Laundry:
                SpawnLaundry(uid, visitor);
                break;
            case StationVisitorTask.Implant:
                visitor.ImplantCount = CountImplants(uid);
                break;
            case StationVisitorTask.ReplaceOrgan:
                PrepareOrganTask(uid, visitor);
                break;
            case StationVisitorTask.AttachArm:
                RemoveOneArm(uid);
                break;
            case StationVisitorTask.Heal:
                Injure(uid);
                break;
        }

        if (visitor.Need == StationVisitorNeed.Medicine)
            ApplyMedicineArrival(uid, visitor);
    }

    private void PickProduction(EntityUid uid, StationVisitorComponent visitor, EntityUid? station)
    {
        var unlocked = new HashSet<string>();
        var databases = EntityQueryEnumerator<TechnologyDatabaseComponent, TransformComponent>();
        while (databases.MoveNext(out var dbUid, out var database, out var xform))
        {
            if (station != null && _stations.GetOwningStation(dbUid, xform) != station)
                continue;

            foreach (var recipe in database.UnlockedRecipes)
                unlocked.Add(recipe);
        }

        var candidates = new List<LatheRecipePrototype>();
        foreach (var recipe in _proto.EnumeratePrototypes<LatheRecipePrototype>())
        {
            if (!unlocked.Contains(recipe.ID))
                continue;

            if (recipe.Result == null || !IsHandSafeProduct(recipe))
                continue;

            candidates.Add(recipe);
        }

        if (candidates.Count == 0)
        {
            visitor.WantedPrototype = null;
            visitor.WantedName = string.Empty;
            return;
        }

        var picked = _random.Pick(candidates);
        visitor.WantedPrototype = picked.Result;
        visitor.WantedName = picked.Result != null && _proto.TryIndex(picked.Result.Value, out EntityPrototype? product)
            ? product.Name
            : picked.ID;
    }

    private StationVisitorNeed PickNeed()
    {
        var roll = _random.Next(20);
        if (roll < 12)
            return StationVisitorNeed.Service;
        if (roll < 17)
            return StationVisitorNeed.Medicine;
        if (roll < 19)
            return StationVisitorNeed.Production;
        return StationVisitorNeed.Transport;
    }

    private void UpdateProduction(EntityUid uid, StationVisitorComponent visitor)
    {
        if (visitor.Completed || visitor.Task != StationVisitorTask.Produce || visitor.WantedPrototype != null)
            return;

        PickProduction(uid, visitor, _stations.GetOwningStation(uid));
    }

    private bool IsHandSafeProduct(LatheRecipePrototype recipe)
    {
        if (recipe.Result == null || !_proto.TryIndex(recipe.Result.Value, out EntityPrototype? product))
            return false;

        if (recipe.Categories.Any(category => category.Id.Contains("Security", StringComparison.OrdinalIgnoreCase) || category.Id == "Security"))
            return false;

        if (!product.TryGetComponent<ItemComponent>(out var item))
            return false;

        if (_items.GetItemSizeWeight(item.Size) > 8)
            return false;

        return !product.TryGetComponent<GunComponent>(out _);
    }

    private void SpawnLaundry(EntityUid uid, StationVisitorComponent visitor)
    {
        foreach (var slot in new[] { "jumpsuit", "outerClothing" })
        {
            if (!_inventory.TryGetSlotEntity(uid, slot, out var clothes))
                continue;

            var laundry = EnsureComp<StationVisitorLaundryComponent>(clothes.Value);
            laundry.Visitor = uid;
            visitor.LaundryItem ??= clothes.Value;
        }
    }

    private void DropLaundry(EntityUid uid, StationVisitorComponent visitor)
    {
        foreach (var slot in new[] { "jumpsuit", "outerClothing" })
        {
            if (!_inventory.TryGetSlotEntity(uid, slot, out var clothes))
                continue;

            if (!TryComp<StationVisitorLaundryComponent>(clothes.Value, out var laundry) || laundry.Visitor != uid)
                continue;

            _inventory.TryUnequip(uid, slot, silent: true, force: true);
        }
    }

    private void PrepareOrganTask(EntityUid uid, StationVisitorComponent visitor)
    {
        if (!TryComp<BodyComponent>(uid, out var body))
            return;

        var organs = _body.GetBodyOrgans(uid, body)
            .Where(organ => organ.Component.SlotId is "heart" or "lungs" or "liver" or "kidneys" or "stomach" or "eyes")
            .ToList();

        if (organs.Count == 0)
        {
            visitor.Task = StationVisitorTask.Heal;
            Injure(uid);
            return;
        }

        var picked = _random.Pick(organs);
        visitor.OrganSlot = picked.Component.SlotId;
        visitor.OriginalOrganPrototype = MetaData(picked.Id).EntityPrototype?.ID;
        visitor.WantedName = OrganLabel(picked.Component.SlotId);
    }

    private void RemoveOneArm(EntityUid uid)
    {
        if (!TryComp<BodyComponent>(uid, out var body))
            return;

        var arms = _body.GetBodyChildrenOfType(uid, BodyPartType.Arm, body).ToList();
        if (arms.Count == 0)
            return;

        _body.TryDetachPart(arms[0].Id, arms[0].Component);
    }

    private void Injure(EntityUid uid)
    {
        var damage = new DamageSpecifier(_proto.Index(BluntDamage), _random.Next(18, 36));
        _damageable.TryChangeDamage(uid, damage, ignoreResistances: true);
        if (_mobState.IsCritical(uid))
            _damageable.SetDamage(uid, new DamageSpecifier(_proto.Index(BluntDamage), 30));
    }

    private void ApplyMedicineArrival(EntityUid uid, StationVisitorComponent visitor)
    {
        if (visitor.Task != StationVisitorTask.Heal && visitor.Task != StationVisitorTask.AttachArm && _random.Prob(0.45f))
            Injure(uid);

        if (!TryComp<BodyComponent>(uid, out var body))
            return;

        var legs = _body.GetBodyChildrenOfType(uid, BodyPartType.Leg, body).ToList();
        if (legs.Count == 0)
        {
            visitor.NeedsWheelchair = true;
            return;
        }

        if (visitor.Task != StationVisitorTask.AttachArm && _random.Prob(0.35f))
        {
            var removeCount = _random.Prob(0.35f) && legs.Count > 1 ? legs.Count : 1;
            for (var i = 0; i < removeCount && i < legs.Count; i++)
                _body.TryDetachPart(legs[i].Id, legs[i].Component);
        }

        var remaining = _body.GetBodyChildrenOfType(uid, BodyPartType.Leg, body).Count();
        visitor.NeedsWheelchair = remaining < body.RequiredLegs || remaining == 0;
    }

    private void SetupNpc(EntityUid uid)
    {
        EnsureComp<InputMoverComponent>(uid);
        var htn = EnsureComp<HTNComponent>(uid);
        htn.RootTask = new HTNCompoundTask { Task = "StationVisitorCompound" };
        htn.Blackboard.SetValue("IdleRange", 5f);
        htn.Blackboard.SetValue("FollowRange", 3f);
        htn.Blackboard.SetValue("FollowCloseRange", 1.5f);
        htn.Blackboard.SetValue("MinimumIdleTime", 2f);
        htn.Blackboard.SetValue("MaximumIdleTime", 6f);
        htn.Blackboard.SetValue("MovementRange", 1.2f);
        htn.Blackboard.SetValue("LeaveRange", 1.5f);
        htn.Blackboard.SetValue("NavInteract", true);
        htn.Blackboard.SetValue("NavPreferPublic", true);
        _htn.Replan(htn);
    }

    private void OnGetVerbs(Entity<StationVisitorComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("station-visitor-verb"),
            Act = () => OpenDialog(ent, user),
        });

        if (_social.CanOfferContacts(ent.Owner, user))
        {
            args.Verbs.Add(new InteractionVerb
            {
                Text = Loc.GetString("station-visitor-contacts-verb"),
                Act = () => _social.TryExchangeContacts(ent, user),
            });
        }
    }

    private void OpenDialog(Entity<StationVisitorComponent> ent, EntityUid user)
    {
        if (!_interaction.InRangeUnobstructed(user, ent.Owner))
            return;

        if (_social.RefusesTalk(ent, user))
        {
            Speak(ent, Loc.GetString("station-visitor-refuse-talk"));
            return;
        }

        UpdateUi(ent);
        _ui.TryOpenUi(ent.Owner, StationVisitorUiKey.Key, user);
    }

    private void OnAsk(Entity<StationVisitorComponent> ent, ref StationVisitorAskMessage args)
    {
        ent.Comp.NeedKnown = true;
        if (ent.Comp.Task == StationVisitorTask.Laundry)
            DropLaundry(ent, ent.Comp);
        Speak(ent, NeedText(ent.Comp));
        UpdateUi(ent);
    }

    private void OnFollow(Entity<StationVisitorComponent> ent, ref StationVisitorFollowMessage args)
    {
        if (ent.Comp.Leaving)
            return;

        ent.Comp.FollowTarget = args.Actor;
        ent.Comp.TravelTarget = null;
        StandUp(ent);
        Speak(ent, Loc.GetString("station-visitor-follow-start"));
        SyncBlackboard(ent);
        UpdateUi(ent);
    }

    private void OnStopFollow(Entity<StationVisitorComponent> ent, ref StationVisitorStopFollowMessage args)
    {
        ent.Comp.FollowTarget = null;
        Speak(ent, Loc.GetString("station-visitor-follow-stop"));
        SyncBlackboard(ent);
        UpdateUi(ent);
    }

    private void OnLeave(Entity<StationVisitorComponent> ent, ref StationVisitorLeaveMessage args)
    {
        BeginLeave(ent, answer: true);
    }

    private void OnTalk(Entity<StationVisitorComponent> ent, ref StationVisitorTalkMessage args)
    {
        if (_social.RefusesTalk(ent, args.Actor))
        {
            Speak(ent, Loc.GetString("station-visitor-refuse-talk"));
            return;
        }

        _social.TryTalk(ent, args.Actor);
    }

    private void OnInteractUsing(Entity<StationVisitorComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || ent.Comp.Leaving)
            return;

        var used = args.Used;
        var fulfills = ent.Comp.NeedKnown && !ent.Comp.Completed && TryFulfill(ent, used);
        if (!fulfills && TryRefuseOrder(ent, used))
        {
            args.Handled = true;
            return;
        }

        if (!fulfills)
            _social.TryGift(ent, args.User, used);

        if (!TryTakeItem(ent, args.User, used))
            return;

        if (fulfills)
            CompleteNeed(ent);

        args.Handled = true;
    }

    private bool TryTakeItem(Entity<StationVisitorComponent> ent, EntityUid user, EntityUid used)
    {
        if (!_npcInventory.TryTakeFrom(ent, user, used))
            return false;

        if (TryComp<EdibleComponent>(used, out var edible))
            ConsumeEdible(ent, used, edible);
        else
            _npcInventory.TryStow(ent, used);

        return true;
    }

    private void ConsumeEdible(Entity<StationVisitorComponent> ent, EntityUid used, EdibleComponent edible)
    {
        var digested = false;
        if (_solutions.TryGetSolution(used, edible.Solution, out var soln, out var solution) && solution.Volume > 0)
        {
            var eaten = _solutions.SplitSolution(soln.Value, solution.Volume);
            if (_body.TryGetBodyOrganEntityComps<StomachComponent>(ent.Owner, out var stomachs))
            {
                foreach (var stomach in stomachs)
                {
                    if (_stomach.TryTransferSolution(stomach.Owner, eaten, stomach.Comp1))
                    {
                        digested = true;
                        break;
                    }
                }
            }

            if (!digested)
                _solutions.TryAddSolution(soln.Value, eaten);
        }

        if (!digested || !Exists(used) || TerminatingOrDeleted(used))
            return;

        if (edible.DestroyOnEmpty)
        {
            var finished = new FullyEatenEvent(ent.Owner);
            RaiseLocalEvent(used, ref finished);
            QueueDel(used);
            return;
        }

        if (!_hands.IsHolding(ent.Owner, used))
            _transform.SetCoordinates(used, Transform(ent).Coordinates);
    }

    private void OnOrgasm(Entity<StationVisitorComponent> ent, ref ArousalOrgasmEvent args)
    {
        _social.HandleOrgasm(ent);

        if (ent.Comp.Task != StationVisitorTask.Intimate || !ent.Comp.NeedKnown || ent.Comp.Completed)
            return;

        if (!TryComp<StationVisitorSocialComponent>(ent, out var social)
            || social.LastErpUser is not { } user
            || !HasComp<ActorComponent>(user))
            return;

        if (!_social.CanTakePartInSex(ent) || !_social.CanTakePartInSex(user))
            return;

        CompleteNeed(ent);
    }

    private void OnLaundryWashed(Entity<StationVisitorLaundryComponent> ent, ref WashingMachineWashedEvent args)
    {
        if (!TryComp<StationVisitorComponent>(ent.Comp.Visitor, out var visitor))
            return;

        visitor.LaundryWashed = true;
        ent.Comp.Washed = true;
    }

    private bool TryFulfill(Entity<StationVisitorComponent> ent, EntityUid used)
    {
        switch (ent.Comp.Task)
        {
            case StationVisitorTask.Drink:
                return MatchesDrink(ent.Comp, used);
            case StationVisitorTask.Dish:
                return MatchesDish(ent.Comp, used);
            case StationVisitorTask.Laundry:
                return TryComp<StationVisitorLaundryComponent>(used, out var laundry)
                    && laundry.Visitor == ent.Owner
                    && laundry.Washed;
            case StationVisitorTask.Write:
                return TryComp<PaperComponent>(used, out var paper) && !string.IsNullOrWhiteSpace(paper.Content);
            case StationVisitorTask.FindItem:
                return MatchesFind(ent.Comp.FindKind, used);
            case StationVisitorTask.Produce:
                return ent.Comp.WantedPrototype != null && MetaData(used).EntityPrototype?.ID == ent.Comp.WantedPrototype;
            default:
                return false;
        }
    }

    private bool MatchesFind(StationVisitorFindKind kind, EntityUid used)
    {
        var proto = MetaData(used).EntityPrototype;
        if (proto == null)
            return false;

        return kind switch
        {
            StationVisitorFindKind.Book => HasParent(proto, "BookBase") || proto.ID.Contains("Book", StringComparison.OrdinalIgnoreCase),
            StationVisitorFindKind.BoardGame => HasComp<TabletopGameComponent>(used) || HasParent(proto, "BaseBoardTabletop"),
            StationVisitorFindKind.Figurine => HasParent(proto, "BasePlushie") || proto.ID.Contains("Figurine", StringComparison.OrdinalIgnoreCase) || proto.ID.Contains("Plushie", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private bool HasParent(EntityPrototype proto, string parent)
    {
        if (proto.ID == parent)
            return true;

        if (proto.Parents == null)
            return false;

        foreach (var id in proto.Parents)
        {
            if (id == parent)
                return true;

            if (_proto.TryIndex(id, out EntityPrototype? next) && HasParent(next, parent))
                return true;
        }

        return false;
    }

    private void UpdateMedicine(EntityUid uid, StationVisitorComponent visitor)
    {
        if (visitor.Completed || visitor.Need != StationVisitorNeed.Medicine)
            return;

        var done = visitor.Task switch
        {
            StationVisitorTask.Heal => TryComp<DamageableComponent>(uid, out var damage) && damage.TotalDamage <= 5,
            StationVisitorTask.Implant => CountImplants(uid) > visitor.ImplantCount,
            StationVisitorTask.AttachArm => TryComp<BodyComponent>(uid, out var body) && _body.GetBodyChildrenOfType(uid, BodyPartType.Arm, body).Count() >= 2,
            StationVisitorTask.ReplaceOrgan => OrganWasReplaced(uid, visitor),
            _ => false,
        };

        if (done)
            CompleteNeed((uid, visitor));
    }

    private bool OrganWasReplaced(EntityUid uid, StationVisitorComponent visitor)
    {
        if (visitor.OrganSlot == null || !TryComp<BodyComponent>(uid, out var body))
            return false;

        foreach (var organ in _body.GetBodyOrgans(uid, body))
        {
            if (organ.Component.SlotId != visitor.OrganSlot)
                continue;

            var proto = MetaData(organ.Id).EntityPrototype?.ID;
            if (proto != null && proto != visitor.OriginalOrganPrototype)
                return true;
        }

        return false;
    }

    private void UpdateTransport(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform)
    {
        if (visitor.Completed || visitor.Task != StationVisitorTask.Escort || xform.GridUid == null)
            return;

        if (HasComp<TradeStationComponent>(xform.GridUid.Value))
            CompleteNeed((uid, visitor));
    }

    private void UpdateWheelchair(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform)
    {
        if (!visitor.NeedsWheelchair || visitor.Leaving)
            return;

        if (TryComp<StationVisitorSocialComponent>(uid, out var social) && social.SexPhase != StationVisitorSexPhase.None)
            return;

        if (IsInWheelchair(uid))
        {
            if (visitor.TravelTarget != null && IsWheelchairTarget(visitor.TravelTarget.Value))
            {
                visitor.TravelTarget = null;
                SyncBlackboard((uid, visitor));
            }

            return;
        }

        if (_timing.CurTime < visitor.NextWheelchairSearch)
            return;

        visitor.NextWheelchairSearch = _timing.CurTime + TimeSpan.FromSeconds(4);
        EntityUid? closest = null;
        var closestDist = float.MaxValue;
        var chairs = EntityQueryEnumerator<VehicleComponent, TransformComponent>();
        while (chairs.MoveNext(out var chair, out var vehicle, out var chairXform))
        {
            if (MetaData(chair).EntityPrototype?.ID is not ("VehicleWheelchair" or "VehicleHoverchair"))
                continue;

            if (vehicle.Driver != null || chairXform.MapID != xform.MapID)
                continue;

            if (!xform.Coordinates.TryDistance(EntityManager, chairXform.Coordinates, out var dist) || dist >= closestDist)
                continue;

            closest = chair;
            closestDist = dist;
        }

        if (closest == null)
            return;

        if (closestDist <= 1.4f)
        {
            StandUp((uid, visitor));
            _buckle.TryBuckle(uid, uid, closest.Value, popup: false);
        }
    }

    private void UpdateTimeout(EntityUid uid, StationVisitorComponent visitor)
    {
        if (visitor.Completed || visitor.Leaving || visitor.ArrivedAt == TimeSpan.Zero || _social.IsHeld(uid))
            return;

        if (_timing.CurTime - visitor.ArrivedAt < TimeSpan.FromMinutes(20))
            return;

        BeginLeave((uid, visitor));
    }

    private void BeginLeave(Entity<StationVisitorComponent> ent, bool answer = false)
    {
        ent.Comp.Leaving = true;
        ent.Comp.FollowTarget = null;
        StandUp(ent);
        _mind.TryFarewell(ent, ent.Comp);
        if (answer)
            Speak(ent, Loc.GetString(ent.Comp.Recalled ? "station-visitor-recall-start" : "station-visitor-leave-start"));
        if (TryGetLeaveCoordinates(ent, out var coords))
            ent.Comp.TravelTarget = coords;
        SyncBlackboard(ent);
        UpdateUi(ent);
    }

    private void BeginRecall(Entity<StationVisitorComponent> ent)
    {
        ent.Comp.Recalled = true;
        ent.Comp.RecallDeadline = _timing.CurTime + TimeSpan.FromSeconds(90);
        BeginLeave(ent, answer: true);
        _speed.RefreshMovementSpeedModifiers(ent);
    }

    private void UpdateRecallTimeout(EntityUid uid, StationVisitorComponent visitor)
    {
        if (!visitor.Recalled || visitor.RecallDeadline == TimeSpan.Zero || _timing.CurTime < visitor.RecallDeadline)
            return;

        FinishDeparture(uid, visitor);
    }

    private void UpdateLeave(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform)
    {
        if (!visitor.Leaving)
            return;

        if (_social.IsHeld(uid))
        {
            visitor.TravelTarget = null;
            SyncBlackboard((uid, visitor));
            return;
        }

        if (visitor.TravelTarget == null && TryGetLeaveCoordinates((uid, visitor), out var coords))
        {
            visitor.TravelTarget = coords;
            SyncBlackboard((uid, visitor));
        }

        if (!visitor.Recalled && xform.GridUid != null && HasComp<ArrivalsShuttleComponent>(xform.GridUid.Value))
        {
            FinishDeparture(uid, visitor);
            return;
        }

        if (visitor.TravelTarget is not { } target)
        {
            if (visitor.Recalled)
                FinishDeparture(uid, visitor);
            return;
        }

        if (xform.Coordinates.TryDistance(EntityManager, target, out var dist) && dist <= 1.8f)
            FinishDeparture(uid, visitor);
    }

    private void FinishDeparture(EntityUid uid, StationVisitorComponent visitor)
    {
        SettlePopularity(visitor, success: visitor.Completed);
        QueueDel(uid);
    }

    private bool TryGetLeaveCoordinates(Entity<StationVisitorComponent> ent, out EntityCoordinates coords)
    {
        coords = default;
        var station = ent.Comp.Station ?? _stations.GetOwningStation(ent);
        if (ent.Comp.Recalled)
        {
            if (station != null && TryGetCryoCoordinates(station.Value, out coords))
                return true;

            return TryGetCryoOnMap(Transform(ent).MapID, out coords);
        }

        if (station == null)
            return TryGetCryoOnMap(Transform(ent).MapID, out coords);

        return TryGetDockedArrivals(station.Value, out coords) || TryGetCryoCoordinates(station.Value, out coords);
    }

    private bool TryGetCryoOnMap(MapId map, out EntityCoordinates coords)
    {
        coords = default;
        var query = EntityQueryEnumerator<CryostorageComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var xform))
        {
            if (xform.MapID != map)
                continue;

            coords = xform.Coordinates;
            return true;
        }

        return false;
    }

    private bool TrySit(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform)
    {
        if (_buckle.IsBuckled(uid))
            return false;

        foreach (var strap in _lookup.GetEntitiesInRange<StrapComponent>(xform.Coordinates, 3.5f))
        {
            if (strap.Comp.BuckledEntities.Count > 0 || HasComp<VehicleComponent>(strap))
                continue;

            if (!_buckle.TryBuckle(uid, uid, strap, popup: false))
                continue;

            visitor.SitUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(18f, 40f));
            visitor.TravelTarget = null;
            SyncBlackboard((uid, visitor));
            return true;
        }

        return false;
    }

    private void TryListen(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform)
    {
        if (_timing.CurTime < visitor.NextListen)
            return;

        foreach (var jukebox in _lookup.GetEntitiesInRange<JukeboxComponent>(xform.Coordinates, 6f))
        {
            if (!jukebox.Comp.Active || !jukebox.Comp.Playing)
                continue;

            visitor.ListenUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(12f, 24f));
            visitor.NextListen = visitor.ListenUntil + TimeSpan.FromSeconds(_random.NextFloat(40f, 80f));
            visitor.TravelTarget = Transform(jukebox).Coordinates;
            SyncBlackboard((uid, visitor));
            return;
        }
    }

    private void UpdateDestination(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform)
    {
        if (visitor.Leaving || visitor.FollowTarget != null || (visitor.NeedsWheelchair && !IsInWheelchair(uid)) || _mind.HoldsTravel(uid) || _mind.IsAvoidingThreat(uid) || _needs.IsSeeking(uid))
        {
            SyncBlackboard((uid, visitor));
            return;
        }

        if (visitor.ListenUntil > _timing.CurTime)
        {
            SyncBlackboard((uid, visitor));
            return;
        }

        if (visitor.TravelTarget is { } travel && xform.Coordinates.TryDistance(EntityManager, travel, out var dist) && dist <= 1.6f)
        {
            visitor.TravelTarget = null;
            visitor.NextDestination = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(35f, 70f));
        }

        if (visitor.TravelTarget == null && _timing.CurTime >= visitor.NextDestination && (!_buckle.IsBuckled(uid) || IsInWheelchair(uid)))
        {
            if (TryPickBeacon(uid, xform, out var beacon))
                visitor.TravelTarget = beacon;

            visitor.NextDestination = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(40f, 80f));
        }

        SyncBlackboard((uid, visitor));
    }

    private bool TryPickBeacon(EntityUid uid, TransformComponent xform, out EntityCoordinates coords)
    {
        coords = default;
        var station = _stations.GetOwningStation(uid, xform);
        var options = new List<EntityCoordinates>();
        var query = EntityQueryEnumerator<NavMapBeaconComponent, TransformComponent>();
        while (query.MoveNext(out var beacon, out var nav, out var beaconXform))
        {
            if (!nav.Enabled || beaconXform.MapID != xform.MapID)
                continue;

            if (station != null && _stations.GetOwningStation(beacon, beaconXform) != station)
                continue;

            if (!IsVisitorDestination(beacon, nav) || _beacons.IsAvoided(uid, beacon))
                continue;

            options.Add(beaconXform.Coordinates);
        }

        if (options.Count == 0)
            return false;

        options.RemoveAll(coords => Crowded(coords));
        if (options.Count == 0)
            return false;

        if (_needs.HearsAlert(uid))
        {
            var safe = new List<EntityCoordinates>();
            var beacons = EntityQueryEnumerator<NavMapBeaconComponent, TransformComponent>();
            while (beacons.MoveNext(out var safeBeacon, out var nav, out var beaconXform))
            {
                var text = nav.DefaultText?.ToString();
                if (text is not ("station-beacon-service" or "station-beacon-bar" or "station-beacon-dorms" or "station-beacon-library"))
                    continue;
                if (!options.Contains(beaconXform.Coordinates) || _beacons.IsAvoided(uid, safeBeacon))
                    continue;
                safe.Add(beaconXform.Coordinates);
            }

            if (safe.Count > 0)
            {
                coords = _random.Pick(safe);
                return true;
            }
        }

        if (TryComp<StationVisitorSocialComponent>(uid, out var social))
        {
            var preferred = new List<EntityCoordinates>();
            var wanted = _personality.PreferredBeacons(uid, social);
            var beacons = EntityQueryEnumerator<NavMapBeaconComponent, TransformComponent>();
            while (beacons.MoveNext(out _, out var nav, out var beaconXform))
            {
                if (nav.DefaultText == null || !wanted.Contains(nav.DefaultText.Value))
                    continue;
                if (!options.Contains(beaconXform.Coordinates))
                    continue;
                preferred.Add(beaconXform.Coordinates);
            }

            if (preferred.Count > 0 && _random.Prob(0.7f))
            {
                coords = _random.Pick(preferred);
                return true;
            }
        }

        coords = _random.Pick(options);
        return true;
    }

    private bool Crowded(EntityCoordinates coords)
    {
        var count = 0;
        foreach (var visitor in _lookup.GetEntitiesInRange<StationVisitorComponent>(coords, 4f))
        {
            if (visitor.Comp.Leaving)
                continue;

            count++;
            if (count >= 3)
                return true;
        }

        return false;
    }

    private bool IsVisitorDestination(EntityUid beacon, NavMapBeaconComponent nav)
    {
        if (nav.DefaultText != null && PublicBeaconTexts.Contains(nav.DefaultText.Value))
            return true;

        var proto = MetaData(beacon).EntityPrototype;
        return proto != null && HasParent(proto, "DefaultStationBeaconService");
    }

    public void SyncVisitor(EntityUid uid)
    {
        if (TryComp<StationVisitorComponent>(uid, out var visitor))
            SyncBlackboard((uid, visitor));
    }

    public bool TryGetRecallCoordinates(EntityUid station, out EntityCoordinates coords)
    {
        return TryGetSpawnCoordinates(station, out coords);
    }

    public void SendVisitorToCryo(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.Leaving)
            return;

        visitor.Recalled = true;
        visitor.RecallDeadline = _timing.CurTime + TimeSpan.FromSeconds(90);
        BeginLeave((uid, visitor));
        _speed.RefreshMovementSpeedModifiers(uid);
    }

    private void SyncBlackboard(Entity<StationVisitorComponent> ent)
    {
        if (!TryComp<HTNComponent>(ent, out var htn))
            return;

        if (!htn.Enabled && !ent.Comp.Leaving)
            htn.Enabled = true;

        EntityCoordinates? leave = null;
        if (ent.Comp.Leaving && TryGetLeaveCoordinates(ent, out var leaveCoords))
            leave = leaveCoords;

        if (ent.Comp.BlackboardReady
            && ent.Comp.SyncedFollow == ent.Comp.FollowTarget
            && ent.Comp.SyncedLeaving == ent.Comp.Leaving
            && Nullable.Equals(ent.Comp.SyncedTravel, leave))
            return;

        if (ent.Comp.FollowTarget is { } follow && Exists(follow))
            htn.Blackboard.SetValue("FollowTarget", new EntityCoordinates(follow, Vector2.Zero));
        else
            htn.Blackboard.Remove<EntityCoordinates>("FollowTarget");
        if (leave is { } leaveTarget)
            htn.Blackboard.SetValue("LeaveTarget", leaveTarget);
        else
            htn.Blackboard.Remove<EntityCoordinates>("LeaveTarget");

        ent.Comp.SyncedFollow = ent.Comp.FollowTarget;
        ent.Comp.SyncedTravel = leave;
        ent.Comp.SyncedLeaving = ent.Comp.Leaving;
        ent.Comp.BlackboardReady = true;
        _htn.Replan(htn);
    }

    private void CompleteNeed(Entity<StationVisitorComponent> ent)
    {
        if (ent.Comp.Completed)
            return;

        ent.Comp.Completed = true;
        var pay = PayForService(ent);
        SettlePopularity(ent.Comp, success: true);
        Speak(ent, Loc.GetString("station-visitor-thanks-paid", ("amount", pay)));
        _mind.OnNeedCompleted(ent, ent.Comp);
        UpdateUi(ent);
    }

    private int PayForService(Entity<StationVisitorComponent> ent)
    {
        if (ent.Comp.Paid)
            return 0;

        var station = ent.Comp.Station ?? _stations.GetOwningStation(ent);
        var popularity = station != null ? GetRecord(station.Value).Popularity : 0;
        var pay = StationVisitorEconomy.ServicePay(popularity, ent.Comp.Need);
        ent.Comp.Paid = true;

        _stacks.SpawnAtPosition(pay, "Credit", Transform(ent).Coordinates);

        if (station != null)
            GetRecord(station.Value).TotalPaid += pay;

        return pay;
    }

    private void SettlePopularity(StationVisitorComponent visitor, bool success)
    {
        if (visitor.PopularitySettled)
            return;

        visitor.PopularitySettled = true;
        var station = visitor.Station;
        if (station == null || !Exists(station.Value))
            return;

        var record = GetRecord(station.Value);
        if (success)
        {
            record.SuccessfulServices++;
            record.Popularity = StationVisitorEconomy.ClampPopularity(record.Popularity + StationVisitorEconomy.SuccessPopularity);
            return;
        }

        if (visitor.Recalled)
            return;

        record.Popularity = StationVisitorEconomy.ClampPopularity(record.Popularity - StationVisitorEconomy.FailurePopularity);
    }

    private void OnRefreshSpeed(Entity<StationVisitorComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (!ent.Comp.Recalled)
            return;

        args.ModifySpeed(RecallSpeedMultiplier, RecallSpeedMultiplier);
    }

    private void OnVisitorMobState(Entity<StationVisitorComponent> ent, ref MobStateChangedEvent args)
    {
        _social.HandleMobState(ent, args);

        if (args.NewMobState == MobState.Dead)
        {
            _lodgers.HandleVisitorDeath(ent.Owner);
            SettlePopularity(ent.Comp, success: ent.Comp.Completed);
        }
    }

    private void Speak(Entity<StationVisitorComponent> ent, string text)
    {
        _chat.TrySendInGameICMessage(ent, text, InGameICChatType.Speak, false, checkRadioPrefix: false, ignoreActionBlocker: true);
        _mind.NoteSpoke(ent);
    }

    public bool TryBeacon(EntityUid uid, TransformComponent xform, string text, out EntityCoordinates coords)
    {
        coords = default;
        var station = _stations.GetOwningStation(uid, xform);
        var query = EntityQueryEnumerator<NavMapBeaconComponent, TransformComponent>();
        while (query.MoveNext(out var beacon, out var nav, out var beaconXform))
        {
            if (!nav.Enabled || beaconXform.MapID != xform.MapID || nav.DefaultText != text)
                continue;

            if (station != null && _stations.GetOwningStation(beacon, beaconXform) != station)
                continue;

            coords = beaconXform.Coordinates;
            return true;
        }

        return false;
    }

    public bool NearBeacon(EntityUid uid, TransformComponent xform, string text, float range)
    {
        return TryBeacon(uid, xform, text, out var coords)
            && xform.Coordinates.TryDistance(EntityManager, coords, out var dist)
            && dist <= range;
    }

    public void NoteBlockedRoute(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.Leaving)
            return;

        visitor.NextDestination = _timing.CurTime + TimeSpan.FromSeconds(8);
    }

    private bool TryRefuseOrder(Entity<StationVisitorComponent> ent, EntityUid used)
    {
        if (!ent.Comp.NeedKnown || ent.Comp.Completed)
            return false;

        var wrongDrink = ent.Comp.Task == StationVisitorTask.Drink
            && TryComp<EdibleComponent>(used, out var drink)
            && drink.Edible == IngestionSystem.Drink
            && !MatchesDrink(ent.Comp, used);
        var wrongDish = ent.Comp.Task == StationVisitorTask.Dish
            && TryComp<EdibleComponent>(used, out var dish)
            && dish.Edible == IngestionSystem.Food
            && !MatchesDish(ent.Comp, used);
        if (!wrongDrink && !wrongDish)
            return false;

        if (TryComp<StationVisitorSocialComponent>(ent, out var social))
            Speak(ent, _personality.Line(social, "gift"));
        Speak(ent, Loc.GetString("station-visitor-mind-wrong-order"));
        return true;
    }

    private void StandUp(Entity<StationVisitorComponent> ent)
    {
        if (_buckle.IsBuckled(ent) && !(TryComp<BuckleComponent>(ent, out var buckle) && buckle.BuckledTo is { } strap && HasComp<VehicleComponent>(strap)))
            _buckle.TryUnbuckle(ent, ent, popup: false);

        ent.Comp.SitUntil = TimeSpan.Zero;
    }

    private void UpdateUi(Entity<StationVisitorComponent> ent)
    {
        var dialog = ent.Comp.Completed
            ? Loc.GetString("station-visitor-thanks")
            : ent.Comp.NeedKnown
                ? NeedText(ent.Comp)
                : Loc.GetString("station-visitor-unknown-need");

        _ui.SetUiState(ent.Owner, StationVisitorUiKey.Key, new StationVisitorBuiState(
            Name(ent),
            ent.Comp.JobName,
            dialog,
            ent.Comp.NeedKnown,
            ent.Comp.FollowTarget != null,
            ent.Comp.Completed));
    }

    private string NeedText(StationVisitorComponent visitor)
    {
        return visitor.Task switch
        {
            StationVisitorTask.Drink => string.IsNullOrEmpty(visitor.WantedName)
                ? Loc.GetString("station-visitor-need-drink-any")
                : Loc.GetString("station-visitor-need-drink", ("drink", visitor.WantedName)),
            StationVisitorTask.Dish => string.IsNullOrEmpty(visitor.WantedName)
                ? Loc.GetString("station-visitor-need-dish-any")
                : Loc.GetString("station-visitor-need-dish", ("dish", visitor.WantedName)),
            StationVisitorTask.Laundry => Loc.GetString("station-visitor-need-laundry"),
            StationVisitorTask.Intimate => Loc.GetString("station-visitor-need-intimate"),
            StationVisitorTask.Write => Loc.GetString("station-visitor-need-write"),
            StationVisitorTask.FindItem => visitor.FindKind switch
            {
                StationVisitorFindKind.BoardGame => Loc.GetString("station-visitor-need-board"),
                StationVisitorFindKind.Figurine => Loc.GetString("station-visitor-need-figurine"),
                _ => Loc.GetString("station-visitor-need-book"),
            },
            StationVisitorTask.Produce => string.IsNullOrEmpty(visitor.WantedName)
                ? Loc.GetString("station-visitor-need-produce-wait")
                : Loc.GetString("station-visitor-need-produce", ("item", visitor.WantedName)),
            StationVisitorTask.Escort => Loc.GetString("station-visitor-need-escort"),
            StationVisitorTask.Implant => Loc.GetString("station-visitor-need-implant"),
            StationVisitorTask.ReplaceOrgan => Loc.GetString("station-visitor-need-organ", ("organ", visitor.WantedName)),
            StationVisitorTask.AttachArm => Loc.GetString("station-visitor-need-arm"),
            StationVisitorTask.Heal => Loc.GetString("station-visitor-need-heal"),
            _ => Loc.GetString("station-visitor-unknown-need"),
        };
    }

    private string OrganLabel(string slot)
    {
        return slot switch
        {
            "heart" => Loc.GetString("station-visitor-organ-heart"),
            "lungs" => Loc.GetString("station-visitor-organ-lungs"),
            "liver" => Loc.GetString("station-visitor-organ-liver"),
            "kidneys" => Loc.GetString("station-visitor-organ-kidneys"),
            "stomach" => Loc.GetString("station-visitor-organ-stomach"),
            "eyes" => Loc.GetString("station-visitor-organ-eyes"),
            "brain" => Loc.GetString("station-visitor-organ-brain"),
            _ => Loc.GetString("station-visitor-organ-other"),
        };
    }

    private int CountImplants(EntityUid uid)
    {
        return TryComp<ImplantedComponent>(uid, out var implanted) ? implanted.ImplantContainer.ContainedEntities.Count : 0;
    }

    private bool IsInWheelchair(EntityUid uid)
    {
        return TryComp<BuckleComponent>(uid, out var buckle)
            && buckle.BuckledTo is { } strap
            && HasComp<VehicleComponent>(strap);
    }

    private bool IsWheelchairTarget(EntityCoordinates coords)
    {
        return coords.EntityId.IsValid() && HasComp<VehicleComponent>(coords.EntityId);
    }

    private void PickDrink(StationVisitorComponent visitor)
    {
        var drinks = new List<ReagentPrototype>();
        foreach (var reaction in _proto.EnumeratePrototypes<ReactionPrototype>())
        {
            foreach (var product in reaction.Products.Keys)
            {
                if (!_proto.TryIndex(product, out ReagentPrototype? reagent) || reagent.Abstract || !IsDrinkReagent(reagent))
                    continue;

                if (drinks.All(existing => existing.ID != reagent.ID))
                    drinks.Add(reagent);
            }
        }

        if (drinks.Count == 0)
            return;

        var picked = _random.Pick(drinks);
        visitor.WantedPrototype = picked.ID;
        visitor.WantedName = picked.LocalizedName;
    }

    private void PickDish(StationVisitorComponent visitor)
    {
        var dishes = new List<EntityPrototype>();
        foreach (var recipe in _proto.EnumeratePrototypes<FoodRecipePrototype>())
        {
            if (recipe.SecretRecipe || !_proto.TryIndex(recipe.Result, out EntityPrototype? dish))
                continue;

            if (!dish.TryComp<EdibleComponent>(out _, EntityManager.ComponentFactory))
                continue;

            if (dishes.All(existing => existing.ID != dish.ID))
                dishes.Add(dish);
        }

        if (dishes.Count == 0)
            return;

        var picked = _random.Pick(dishes);
        visitor.WantedPrototype = picked.ID;
        visitor.WantedName = picked.Name;
    }

    private bool IsDrinkReagent(ReagentPrototype reagent)
    {
        if (reagent.Group.Contains("Drink", StringComparison.OrdinalIgnoreCase)
            || reagent.Group.Contains("Alcohol", StringComparison.OrdinalIgnoreCase))
            return true;

        return HasReagentParent(reagent, "BaseDrink") || HasReagentParent(reagent, "BaseAlcohol");
    }

    private bool HasReagentParent(ReagentPrototype reagent, string parent)
    {
        if (reagent.ID == parent)
            return true;

        if (reagent.Parents == null)
            return false;

        foreach (var id in reagent.Parents)
        {
            if (id == parent)
                return true;

            if (_proto.TryIndex(id, out ReagentPrototype? next) && HasReagentParent(next, parent))
                return true;
        }

        return false;
    }

    private bool MatchesDrink(StationVisitorComponent visitor, EntityUid used)
    {
        if (!TryComp<EdibleComponent>(used, out var drink) || drink.Edible != IngestionSystem.Drink)
            return false;

        if (visitor.WantedPrototype == null)
            return true;

        return _solutions.TryGetSolution(used, drink.Solution, out _, out var solution)
            && solution.ContainsPrototype(visitor.WantedPrototype);
    }

    private bool MatchesDish(StationVisitorComponent visitor, EntityUid used)
    {
        if (!TryComp<EdibleComponent>(used, out var food) || food.Edible != IngestionSystem.Food)
            return false;

        if (visitor.WantedPrototype == null)
            return true;

        var proto = MetaData(used).EntityPrototype?.ID;
        return proto == visitor.WantedPrototype;
    }

    private bool TryPickGridTile(EntityUid gridUid, out EntityCoordinates coords)
    {
        coords = default;
        if (!TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var tiles = new List<EntityCoordinates>();
        foreach (var tile in _maps.GetAllTiles(gridUid, grid))
        {
            if (tile.Tile.IsEmpty)
                continue;

            tiles.Add(_maps.GridTileToLocal(gridUid, grid, tile.GridIndices));
        }

        if (tiles.Count == 0)
            return false;

        coords = _random.Pick(tiles);
        return true;
    }
}

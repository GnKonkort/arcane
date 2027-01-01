using System.Linq;
using Content.Server.Traits;
using Content.Shared.CCVar;
using Content.Shared.DetailExaminable;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Configuration;
using Content.Goobstation.Shared.Vehicles;
using Content.Server._Citadel.NPC;
using Content.Server.AlertLevel;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Cargo.Components;
using Content.Server.Humanoid;
using Content.Server.NPC;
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
using Content.Shared.Buckle;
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
    private const float PanicSpeedMultiplier = 1.25f;
    private static readonly ProtoId<DamageTypePrototype> BluntDamage = "Blunt";
    private const float UnderwearChance = 0.9f;

    private static readonly string[] MaleUnderwear =
        ["ClothingUnderwearBoxerShorts", "ClothingUnderwearBoxerShortsBriefs", "ClothingUnderwearBoxerShortsStriped", "ClothingUnderwearBoxerShortsLong", "ClothingUnderwearBoxerShortsHeart"];

    private static readonly string[] FemaleUnderwear =
        ["ClothingUnderwearPanties", "ClothingUnderwearPantiesAlt", "ClothingUnderwearPantiesSlim", "ClothingUnderwearPantiesStriped", "ClothingUnderwearPantiesThin", "ClothingUnderwearThong"];

    private static readonly string[] Bras =
        ["ClothingUndershirtBra", "ClothingUndershirtBraAlt", "ClothingUndershirtBraSport", "ClothingUndershirtBraStrapless", "ClothingUndershirtBraStriped", "ClothingUndershirtBraThin"];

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
    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly StationVisitorCraftSystem _craft = default!;
    [Dependency] private readonly StationVisitorReadingSystem _reading = default!;
    [Dependency] private readonly VisitorPresetSystem _presets = default!;
    [Dependency] private readonly TraitSystem _traits = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    [Dependency] private readonly StationVisitorPersonalitySystem _personality = default!;
    [Dependency] private readonly StationVisitorMindSystem _mind = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;
    [Dependency] private readonly StationVisitorBeaconSystem _beacons = default!;
    [Dependency] private readonly StationVisitorCorridorSystem _corridors = default!;
    [Dependency] private readonly StationVisitorDriveSystem _drives = default!;
    [Dependency] private readonly LodgerMonitorSystem _lodgers = default!;
    [Dependency] private readonly StationVisitorOrderSystem _orders = default!;
    [Dependency] private readonly StationVisitorTraitorSystem _traitors = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly StationVisitorLeisureSystem _leisure = default!;
    [Dependency] private readonly StationVisitorReviewSystem _reviews = default!;
    [Dependency] private readonly StationVisitorDeskSystem _desks = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<StationVisitorSpawnerComponent, MapInitEvent>(OnSpawnerMapInit);
        SubscribeLocalEvent<StationVisitorComponent, MapInitEvent>(OnVisitorMapInit);
        SubscribeLocalEvent<StationVisitorComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<StationVisitorComponent, ArousalOrgasmEvent>(OnOrgasm);
        SubscribeLocalEvent<StationVisitorLaundryComponent, WashingMachineWashedEvent>(OnLaundryWashed);
        SubscribeLocalEvent<StationVisitorComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
        SubscribeLocalEvent<StationVisitorComponent, MobStateChangedEvent>(OnVisitorMobState);
    }

    private void OnSpawnerMapInit(Entity<StationVisitorSpawnerComponent> ent, ref MapInitEvent args)
    {
        var station = _stations.GetOwningStation(ent);
        if (station != null && TryGetSpawnCoordinates(station.Value, out var coords))
            TryArrive(coords, station.Value);
        else
            SpawnVisitor(Transform(ent).Coordinates, station);
        QueueDel(ent);
    }

    private void OnVisitorMapInit(Entity<StationVisitorComponent> ent, ref MapInitEvent args)
    {
        _ui.SetUi(ent.Owner, StationVisitorUiKey.Key, new InterfaceData("Content.Client._Citadel.Visitors.StationVisitorBoundUserInterface", -1f));
        ent.Comp.NextLeisure = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(60f, 240f));
        ent.Comp.NextDestination = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(25f, 50f));
        if (ent.Comp.ArrivedAt == TimeSpan.Zero)
            ent.Comp.ArrivedAt = _timing.CurTime;
        _social.InitializeVisitor(ent, ent.Comp.Station);
        _needs.InitializeVisitor(ent);
        _leisure.InitializeVisitor(ent);
        _craft.InitializeVisitor(ent);
        _reading.InitializeVisitor(ent);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<StationVisitorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var visitor, out var xform))
        {
            if (!_mobState.IsAlive(uid))
                continue;

            if (_traitors.IsRevealed(uid))
            {
                _drives.Tick(uid, visitor);
                SyncBlackboard((uid, visitor));
                continue;
            }

            UpdateMedicine(uid, visitor);
            UpdateTransport(uid, visitor, xform);
            UpdateProduction(uid, visitor);
            UpdateWheelchair(uid, visitor);
            UpdateTimeout(uid, visitor);
            UpdateLeave(uid, visitor, xform);
            UpdateRecallTimeout(uid, visitor);
            _mind.TickLook(uid);
            UpdateWander(uid, visitor);
            _drives.Tick(uid, visitor);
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
        var remaining = MaxVisitors(station) - CountVisitors(station);
        count = Math.Min(count, Math.Max(remaining, 0));
        for (var i = 0; i < count; i++)
        {
            if (!TryGetSpawnCoordinates(station, out var coords))
                break;

            if (TryArrive(coords, station))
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
            error = record.LookMode == StationVisitorLookMode.Presets && CountVisitors(station) < MaxVisitors(station)
                ? "station-visitor-console-all-here"
                : "station-visitor-console-no-room";
            return false;
        }

        record.NextForcedCall = _timing.CurTime + StationVisitorEconomy.ForceCallCooldown;
        return true;
    }

    public void SetArrivalsBlocked(EntityUid station, bool blocked)
    {
        GetRecord(station).ArrivalsBlocked = blocked;
    }

    public void SetLimit(EntityUid station, int? limit)
    {
        GetRecord(station).Limit = limit is { } value ? Math.Clamp(value, 0, StationVisitorEconomy.HighestLimit) : null;
    }

    /// <summary>
    /// How many visitors may be on the station at a time.
    /// </summary>
    public int MaxVisitors(EntityUid station)
    {
        var record = GetRecord(station);
        return record.Limit ?? StationVisitorEconomy.MaxVisitors(record.Popularity);
    }

    /// <summary>
    /// The alert on the visitor's station says that it is not safe to walk around.
    /// </summary>
    public bool IsStationInDanger(EntityUid uid)
    {
        return (CompOrNull<StationVisitorComponent>(uid)?.Station ?? _stations.GetOwningStation(uid)) is { } station
            && _alerts.GetLevel(station) is "red" or "gamma" or "delta";
    }

    public void SetLookMode(EntityUid station, StationVisitorLookMode mode)
    {
        if (Enum.IsDefined(mode))
            GetRecord(station).LookMode = mode;
    }

    public void SetSpawnMode(EntityUid station, StationVisitorSpawnMode mode)
    {
        GetRecord(station).SpawnMode = mode;
    }

    private bool BelongsToStation(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform, EntityUid station)
    {
        // A revealed traitor is nobody's guest any more, and a hired worker never was one.
        if (_traitors.IsLost(uid) || _workers.IsWorker(uid))
            return false;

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

    public EntityUid? StationAt(EntityUid uid)
    {
        return _stations.GetOwningStation(uid);
    }

    /// <summary>
    /// The next arrival. Whether it is a stranger or one of the saved characters is set on the console.
    /// </summary>
    private bool TryArrive(EntityCoordinates coordinates, EntityUid station)
    {
        return _presets.PickArrival(GetRecord(station).LookMode) is { } arrival && SpawnVisitor(coordinates, station, arrival) != null;
    }

    /// <param name="arrival">Who arrives. Null makes up a random visitor.</param>
    /// <param name="left">Gets the names of things from the outfit that found no place.</param>
    public EntityUid? SpawnVisitor(EntityCoordinates coordinates, EntityUid? station, VisitorArrival? arrival = null, List<string>? left = null)
    {
        var (profile, look, outfit) = arrival ?? new VisitorArrival(_presets.RandomProfile());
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
        if (outfit == null)
            DressVisitor(uid, visitor);
        else
            DressVisitor(uid, visitor, outfit, left);

        // What a saved character wears underneath is up to the one who made it.
        if (outfit != null && look == null)
        {
            GiveUnderwear(uid);
            _debug.LogAction(uid, "visitor-costume", extra: outfit.Id);
        }

        EnsureCarryBag(uid);
        if (outfit != null)
            PackBag(uid, outfit, left);
        DeleteNewLooseItems(coordinates, nearby, uid);
        AssignNeed(uid, visitor, station);
        SetupNpc(uid);
        _social.InitializeVisitor(uid, station);
        _personality.InitializeVisitor(uid, visitor.JobId);
        PickVisitMeal(uid, visitor);
        _mind.InitializeVisitor(uid);
        _needs.InitializeVisitor(uid);
        _persona.InitializeVisitor(uid);
        _traitors.TryAssign(uid, station);
        if (look != null)
            ApplyLook(uid, station, look, profile);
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
        GiveUnderwear(uid);
        GiveVisitorId(uid, visitor);
    }

    /// <summary>
    /// What a random visitor does not have: traits, a description, and friends from an earlier visit.
    /// </summary>
    private void ApplyLook(EntityUid uid, EntityUid? station, VisitorLook look, HumanoidCharacterProfile profile)
    {
        EnsureComp<VisitorPresetComponent>(uid).Look = look.Id;
        _traits.ApplyTraits(uid, profile);
        if (_cfg.GetCVar(CCVars.FlavorText))
            EnsureComp<DetailExaminableComponent>(uid).SetProfile(profile);
        if (!look.RandomName && station != null)
            _social.Remember(uid, station.Value, look.Id);
        _debug.LogAction(uid, "visitor-preset", extra: $"look={look.Id} outfit={look.Outfit}");
    }

    private void DressVisitor(EntityUid uid, StationVisitorComponent visitor, VisitorOutfit outfit, List<string>? left)
    {
        visitor.JobName = outfit.JobTitle.Length > 0 ? outfit.JobTitle : Loc.GetString("job-name-visitor");

        // In the order of the body template, so a pocket or a belt has something to hang on.
        foreach (var slot in VisitorOutfitRules.Slots(_proto))
        {
            if (!outfit.Worn.TryGetValue(slot.Name, out var worn) || !_proto.HasIndex<EntityPrototype>(worn))
                continue;

            var item = SpawnAtPosition(worn, Transform(uid).Coordinates);
            if (_inventory.TryEquip(uid, item, slot.Name, silent: true, force: true))
                continue;

            left?.Add(Name(item));
            Del(item);
        }

        // Without its suit a plasmaman burns, whatever the outfit says.
        if (IsPlasmaman(uid) && !outfit.Worn.GetValueOrDefault("jumpsuit", string.Empty).Contains("Envirosuit", StringComparison.Ordinal))
            DressPlasmaman(uid, null);
        GiveVisitorId(uid, visitor);
    }

    private void PackBag(EntityUid uid, VisitorOutfit outfit, List<string>? left)
    {
        foreach (var (id, amount) in outfit.Bag)
        {
            if (!_proto.HasIndex<EntityPrototype>(id))
                continue;

            for (var i = 0; i < amount; i++)
            {
                var item = SpawnAtPosition(id, Transform(uid).Coordinates);
                if (TryPack(uid, item))
                    continue;

                left?.Add(Name(item));
                Del(item);
            }
        }
    }

    private bool TryPack(EntityUid uid, EntityUid item)
    {
        foreach (var slot in new[] { "back", "belt" })
        {
            if (_inventory.TryGetSlotEntity(uid, slot, out var bag)
                && TryComp<StorageComponent>(bag, out var storage)
                && _storage.Insert(bag.Value, item, out _, storageComp: storage, playSound: false))
                return true;
        }

        return false;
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

    private void GiveUnderwear(EntityUid uid)
    {
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var humanoid))
            return;

        var male = humanoid.Sex == Sex.Male;
        if (_random.Prob(UnderwearChance) && !_inventory.TryGetSlotEntity(uid, "underwear", out _))
            TryWear(uid, "underwear", _random.Pick(male ? MaleUnderwear : FemaleUnderwear));
        if (_random.Prob(UnderwearChance) && _social.HasBreasts(uid) && !_inventory.TryGetSlotEntity(uid, "undershirt", out _))
            TryWear(uid, "undershirt", _random.Pick(Bras));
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

    private void AssignNeed(EntityUid uid, StationVisitorComponent visitor, EntityUid? station)
    {
        if (_desks.TryPickPaperwork(uid, station))
        {
            visitor.Need = StationVisitorNeed.Service;
            visitor.Task = StationVisitorTask.Paperwork;
            return;
        }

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

    /// <summary>
    /// Chooses the drink or dish of the visit once the tastes of the visitor are known. A visitor that can have none asks for a note instead.
    /// </summary>
    private void PickVisitMeal(EntityUid uid, StationVisitorComponent visitor)
    {
        if (visitor.Task is not (StationVisitorTask.Drink or StationVisitorTask.Dish))
            return;

        if (!_orders.TryPickFor(uid, visitor.Task == StationVisitorTask.Drink, out var item, out var name))
        {
            visitor.Task = StationVisitorTask.Write;
            return;
        }

        visitor.WantedPrototype = item;
        visitor.WantedName = name;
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

        if (HasComp<LodgerComponent>(uid))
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
        htn.Blackboard.SetValue("NavInteract", true);
        htn.Blackboard.SetValue("NavPreferPublic", true);
        _htn.Replan(htn);
    }

    /// <summary>
    /// The visitor says what it came for. A drink or a dish is ordered right away.
    /// </summary>
    public void TellPurpose(Entity<StationVisitorComponent> ent, EntityUid user)
    {
        ent.Comp.NeedKnown = true;
        if (ent.Comp.Task == StationVisitorTask.Laundry)
            DropLaundry(ent, ent.Comp);
        _speech.AnswerText(ent, NeedText(ent), user);
        _orders.OrderVisit(ent);
    }

    public void RevealNeed(EntityUid uid)
    {
        if (TryComp<StationVisitorComponent>(uid, out var visitor))
            visitor.NeedKnown = true;
    }

    public void StartFollowing(Entity<StationVisitorComponent> ent, EntityUid user)
    {
        if (ent.Comp.Leaving || _traitors.IsRevealed(ent))
            return;

        ent.Comp.FollowTarget = user;
        ent.Comp.TravelTarget = null;
        StandUp(ent);
        _speech.AnswerText(ent, Loc.GetString("station-visitor-follow-start"), user);
        SyncBlackboard(ent);
    }

    public void StopFollowing(Entity<StationVisitorComponent> ent, EntityUid user)
    {
        ent.Comp.FollowTarget = null;
        _speech.AnswerText(ent, Loc.GetString("station-visitor-follow-stop"), user);
        SyncBlackboard(ent);
    }

    public void AskToLeave(Entity<StationVisitorComponent> ent)
    {
        BeginLeave(ent, answer: true);
    }

    /// <summary>
    /// A present is given on purpose, from the talk window.
    /// </summary>
    public bool TryGiveGift(Entity<StationVisitorComponent> ent, EntityUid user, EntityUid item)
    {
        if (ent.Comp.Leaving || _traitors.IsRevealed(ent))
            return false;

        _social.TryGift(ent, user, item);
        return TryTakeItem(ent, user, item);
    }

    private void OnInteractUsing(Entity<StationVisitorComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || ent.Comp.Leaving || _traitors.IsRevealed(ent))
            return;

        var used = args.Used;
        if (_orders.TryServe(ent, args.User, used) || _desks.TryHandBack(ent, args.User, used))
        {
            args.Handled = true;
            return;
        }

        if (ent.Comp.NeedKnown && !ent.Comp.Completed && TryFulfill(ent, used) && TryTakeItem(ent, args.User, used))
        {
            CompleteNeed(ent, args.User);
            args.Handled = true;
            return;
        }

        // Anything nobody asked for keeps its usual use: a scanner scans, a bandage heals, a tool works.
        args.Handled = _lodgers.TryHandIn(ent, args.User, used) || TryRefuseOrder(ent, args.User, used);
    }

    public bool TryTakeItem(Entity<StationVisitorComponent> ent, EntityUid user, EntityUid used)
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

        CompleteNeed(ent, user);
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
        // A visitor that is not a lodger gets its drink or dish only through an open order, so an expired one pays nothing.
        if (ent.Comp.Task is StationVisitorTask.Drink or StationVisitorTask.Dish && !HasComp<LodgerComponent>(ent))
            return false;

        switch (ent.Comp.Task)
        {
            case StationVisitorTask.Drink:
                return MatchesOrder(true, ent.Comp.WantedPrototype, used);
            case StationVisitorTask.Dish:
                return MatchesOrder(false, ent.Comp.WantedPrototype, used);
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

    public bool MatchesFind(StationVisitorFindKind kind, EntityUid used)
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
            CompleteNeed((uid, visitor), _social.RecentHelper(uid));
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
            CompleteNeed((uid, visitor), visitor.FollowTarget);
    }

    /// <summary>
    /// A visitor led by someone takes a wheelchair on the way. Otherwise the wheelchair drive looks for one.
    /// </summary>
    private void UpdateWheelchair(EntityUid uid, StationVisitorComponent visitor)
    {
        if (visitor.FollowTarget == null || !WantsWheelchair(uid) || _timing.CurTime < visitor.NextWheelchairSearch)
            return;

        visitor.NextWheelchairSearch = _timing.CurTime + TimeSpan.FromSeconds(4);
        TryTakeWheelchair(uid);
    }

    private void UpdateTimeout(EntityUid uid, StationVisitorComponent visitor)
    {
        if (visitor.Completed || visitor.Leaving || visitor.ArrivedAt == TimeSpan.Zero || HasComp<LodgerComponent>(uid) || _social.IsHeld(uid) || _orders.IsDining(uid))
            return;

        if (_prison.IsDetained(uid) || _timing.CurTime - visitor.ArrivedAt < TimeSpan.FromMinutes(20))
            return;

        BeginLeave((uid, visitor));
    }

    private void BeginLeave(Entity<StationVisitorComponent> ent, bool answer = false)
    {
        if (_traitors.IsLost(ent) || _prison.IsDetained(ent))
            return;

        ent.Comp.Leaving = true;
        ent.Comp.FollowTarget = null;
        _orders.Cancel(ent);
        StandUp(ent);
        _mind.TryFarewell(ent, ent.Comp);
        if (answer)
            _speech.AnswerText(ent, Loc.GetString(ent.Comp.Recalled ? "station-visitor-recall-start" : "station-visitor-leave-start"));
        ent.Comp.LeaveGoal = null;
        SyncBlackboard(ent);
    }

    /// <summary>
    /// Slips away from arrest. No farewell, and nobody is told.
    /// </summary>
    public void RunAway(Entity<StationVisitorComponent> ent)
    {
        ent.Comp.Leaving = true;
        ent.Comp.LeaveGoal = null;
        ent.Comp.FollowTarget = null;
        EndPlan(ent);
        SyncBlackboard(ent);
    }

    /// <summary>
    /// The way home is cut short by an arrest.
    /// </summary>
    public void CallBack(Entity<StationVisitorComponent> ent)
    {
        ent.Comp.Leaving = false;
        ent.Comp.Recalled = false;
        ent.Comp.RecallDeadline = TimeSpan.Zero;
        ent.Comp.LeaveGoal = null;
        ent.Comp.FollowTarget = null;
        ent.Comp.WanderGoal = null;
        ent.Comp.GlobalWander = false;
        _speed.RefreshMovementSpeedModifiers(ent);
        SyncBlackboard(ent);
    }

    private void BeginRecall(Entity<StationVisitorComponent> ent)
    {
        // Whoever is under arrest stays there.
        if (_prison.IsDetained(ent))
            return;

        ent.Comp.Recalled = true;
        ent.Comp.RecallDeadline = _timing.CurTime + TimeSpan.FromSeconds(90);
        BeginLeave(ent, answer: true);
        _speed.RefreshMovementSpeedModifiers(ent);
    }

    private void UpdateRecallTimeout(EntityUid uid, StationVisitorComponent visitor)
    {
        if (!visitor.Recalled || visitor.RecallDeadline == TimeSpan.Zero || _timing.CurTime < visitor.RecallDeadline)
            return;

        // Nobody vanishes from a hiding place or from handcuffs.
        if (_mind.IsPanicking(uid) || _prison.IsDetained(uid))
        {
            visitor.RecallDeadline = _timing.CurTime + TimeSpan.FromSeconds(45);
            return;
        }

        FinishDeparture(uid, visitor);
    }

    /// <summary>
    /// Keeps one chosen way out until it is gone. The walk there is the Leave drive.
    /// </summary>
    private void UpdateLeave(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform)
    {
        if (!visitor.Leaving || _social.IsHeld(uid) || _prison.IsCuffed(uid))
            return;

        // The shuttle that was the way out has flown off.
        if (visitor.LeaveGoal is { } old
            && (!old.IsValid(EntityManager) || HasComp<FTLComponent>(_transform.GetGrid(old)) || !xform.Coordinates.TryDistance(EntityManager, old, out _)))
        {
            visitor.LeaveGoal = null;
        }

        var hasExit = visitor.LeaveGoal != null;
        if (!hasExit && TryGetLeaveCoordinates((uid, visitor), out var coords))
        {
            hasExit = true;
            if (xform.Coordinates.TryDistance(EntityManager, coords, out _))
            {
                // A visitor already on its way turns to the new exit at once.
                visitor.LeaveGoal = coords;
                if (TryComp<HTNComponent>(uid, out var htn))
                    _htn.Replan(htn);
            }
        }

        if (!visitor.Recalled && xform.GridUid != null && HasComp<ArrivalsShuttleComponent>(xform.GridUid.Value))
        {
            FinishDeparture(uid, visitor);
            return;
        }

        if (visitor.LeaveGoal is not { } goal)
        {
            if (visitor.Recalled && !hasExit)
                FinishDeparture(uid, visitor);
            return;
        }

        if (xform.Coordinates.TryDistance(EntityManager, goal, out var dist) && dist <= LeaveRange)
            FinishDeparture(uid, visitor);
    }

    private void FinishDeparture(EntityUid uid, StationVisitorComponent visitor)
    {
        _reviews.Leave((uid, visitor));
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
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.Leaving || _traitors.IsLost(uid) || _prison.IsDetained(uid) || _workers.IsWorker(uid))
            return;

        visitor.Recalled = true;
        visitor.RecallDeadline = _timing.CurTime + TimeSpan.FromSeconds(90);
        BeginLeave((uid, visitor));
        _speed.RefreshMovementSpeedModifiers(uid);
    }

    /// <summary>
    /// Ends everything the visitor was doing as a guest, because it is about to act as a traitor.
    /// </summary>
    public void DropMask(Entity<StationVisitorComponent> ent)
    {
        _orders.Cancel(ent);
        _social.EndCompany(ent);
        _lodgers.HandleVisitorDeath(ent);
        StandUp(ent);

        // From now on neither its deeds nor its death say anything about the service on the station.
        ent.Comp.PopularitySettled = true;
        ent.Comp.FollowTarget = null;
        ent.Comp.TravelTarget = null;
        ent.Comp.TravelEntity = null;
        ent.Comp.BlackboardReady = false;
        if (!TryComp<HTNComponent>(ent, out var htn))
            return;

        htn.Blackboard.Remove<bool>(NPCBlackboard.NavPreferPublic);
        EndPlan(ent);
    }

    /// <summary>
    /// The opposite of <see cref="DropMask"/>: the visitor goes back to the habits of a guest.
    /// </summary>
    public void PutOnMask(EntityUid uid)
    {
        if (TryComp<HTNComponent>(uid, out var htn))
            htn.Blackboard.SetValue(NPCBlackboard.NavPreferPublic, true);

        EndPlan(uid);
    }

    /// <summary>
    /// A running plan is replaced only by one from an earlier branch. This ends it, so the visitor decides anew at once.
    /// </summary>
    public void EndPlan(EntityUid uid)
    {
        if (!TryComp<HTNComponent>(uid, out var htn))
            return;

        if (htn.Plan != null)
        {
            _htn.ShutdownTask(htn.Plan.CurrentOperator, htn.Blackboard, HTNOperatorStatus.Failed);
            _htn.ShutdownPlan(htn);
        }

        _htn.Replan(htn);
    }

    /// <summary>
    /// Gives the visitor another name, on its card too.
    /// </summary>
    public void Rename(EntityUid uid, string name)
    {
        _meta.SetEntityName(uid, name);
        if (_inventory.TryGetSlotEntity(uid, "id", out var idSlot) && _idCard.TryGetIdCard(idSlot.Value, out var card))
            _idCard.TryChangeFullName(card.Owner, name, card.Comp);
    }

    private void SyncBlackboard(Entity<StationVisitorComponent> ent)
    {
        if (!TryComp<HTNComponent>(ent, out var htn))
            return;

        if (!htn.Enabled && !ent.Comp.Leaving)
            htn.Enabled = true;

        if (ent.Comp.BlackboardReady && ent.Comp.SyncedFollow == ent.Comp.FollowTarget)
            return;

        if (ent.Comp.FollowTarget is { } follow && Exists(follow))
            htn.Blackboard.SetValue("FollowTarget", new EntityCoordinates(follow, Vector2.Zero));
        else
            htn.Blackboard.Remove<EntityCoordinates>("FollowTarget");

        ent.Comp.SyncedFollow = ent.Comp.FollowTarget;
        ent.Comp.BlackboardReady = true;
        _htn.Replan(htn);
    }

    /// <param name="helper">Who did it. Nothing when nobody can be thanked.</param>
    /// <param name="payAt">Where to leave the money. By default the visitor drops it where it stands.</param>
    public void CompleteNeed(Entity<StationVisitorComponent> ent, EntityUid? helper = null, EntityCoordinates? payAt = null)
    {
        if (ent.Comp.Completed)
            return;

        ent.Comp.Completed = true;
        var pay = PayForService(ent, payAt);
        if (PayingStation(ent) is { } station)
            GetRecord(station).SuccessfulServices++;
        if (helper is { } user)
            _social.Thank(ent, user, StationVisitorReputation.Quest, "quest");
        _speech.AnswerText(ent, Loc.GetString("station-visitor-thanks-paid", ("amount", pay)));
        _mind.OnNeedCompleted(ent, ent.Comp);
        _persona.Feel(ent, "helped", 25, 20f);
    }

    private int PayForService(Entity<StationVisitorComponent> ent, EntityCoordinates? payAt)
    {
        if (ent.Comp.Paid)
            return 0;

        ent.Comp.Paid = true;
        return PayOut(ent, ent.Comp.Need, payAt);
    }

    /// <summary>
    /// An order costs the same as a lodger service task and is paid in the same way.
    /// </summary>
    public int OrderPrice(EntityUid uid)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor) ? Rate((uid, visitor), StationVisitorNeed.Service) : 0;
    }

    public void PayForOrder(Entity<StationVisitorComponent> ent)
    {
        _speech.AnswerText(ent, Loc.GetString("station-visitor-thanks-paid", ("amount", PayOut(ent, StationVisitorNeed.Service))));
    }

    /// <summary>
    /// Pays for one finished request of a lodger.
    /// </summary>
    public void PayForTask(Entity<StationVisitorComponent> ent, StationVisitorNeed need)
    {
        _speech.AnswerText(ent, Loc.GetString("station-visitor-thanks-paid", ("amount", PayOut(ent, need))));
        if (PayingStation(ent) is not { } station)
            return;

        GetRecord(station).SuccessfulServices++;
    }

    /// <summary>
    /// A lodger gives up its room and flies home. What it tells about the station depends on the stay.
    /// </summary>
    public void EndStay(Entity<StationVisitorComponent> ent)
    {
        BeginLeave(ent);
    }

    private EntityUid? PayingStation(Entity<StationVisitorComponent> ent)
    {
        return ent.Comp.Station ?? _stations.GetOwningStation(ent);
    }

    private int Rate(Entity<StationVisitorComponent> ent, StationVisitorNeed need)
    {
        var popularity = PayingStation(ent) is { } station ? GetRecord(station).Popularity : 0;
        return StationVisitorEconomy.ServicePay(popularity, need);
    }

    private int PayOut(Entity<StationVisitorComponent> ent, StationVisitorNeed need, EntityCoordinates? payAt = null)
    {
        var pay = Rate(ent, need);
        _stacks.SpawnAtPosition(pay, "Credit", payAt is { } place && place.IsValid(EntityManager) ? place : Transform(ent).Coordinates);
        if (PayingStation(ent) is { } station)
            GetRecord(station).TotalPaid += pay;

        return pay;
    }

    private void OnRefreshSpeed(Entity<StationVisitorComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.Recalled)
            args.ModifySpeed(RecallSpeedMultiplier, RecallSpeedMultiplier);
        else if (_mind.IsPanicking(ent))
            args.ModifySpeed(PanicSpeedMultiplier, PanicSpeedMultiplier);
    }

    private void OnVisitorMobState(Entity<StationVisitorComponent> ent, ref MobStateChangedEvent args)
    {
        _social.HandleMobState(ent, args);
        if (args.NewMobState != MobState.Alive)
            _orders.Cancel(ent);

        if (args.NewMobState == MobState.Dead)
            _lodgers.HandleVisitorDeath(ent.Owner);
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

    /// <summary>
    /// A visitor with an order takes no other food or drink. Clothes are edible for some species, so they do not count.
    /// </summary>
    private bool TryRefuseOrder(Entity<StationVisitorComponent> ent, EntityUid user, EntityUid used)
    {
        if (!TryComp<EdibleComponent>(used, out var edible))
            return false;

        var known = ent.Comp.NeedKnown && !ent.Comp.Completed;
        var wrong = edible.Edible == IngestionSystem.Drink && known && ent.Comp.Task == StationVisitorTask.Drink
            || edible.Edible == IngestionSystem.Food && known && ent.Comp.Task == StationVisitorTask.Dish
            || !edible.RequiresSpecialDigestion && _orders.HasOpen(ent);
        if (!wrong)
            return false;

        _speech.Answer(ent, "wrong-order", user);
        _persona.Feel(ent, "wrong-order", -6, 6f);
        return true;
    }

    public string NeedText(Entity<StationVisitorComponent> ent)
    {
        var visitor = ent.Comp;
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
            StationVisitorTask.Paperwork => _desks.NeedText(ent),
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

    public bool IsInWheelchair(EntityUid uid)
    {
        return TryComp<BuckleComponent>(uid, out var buckle)
            && buckle.BuckledTo is { } strap
            && HasComp<VehicleComponent>(strap);
    }

    /// <summary>
    /// The one check for an ordered drink or dish, for orders and for lodger tasks. Without a named item any of the kind will do.
    /// </summary>
    public bool MatchesOrder(bool drink, string? wanted, EntityUid used)
    {
        if (!TryComp<EdibleComponent>(used, out var edible) || edible.Edible != (drink ? IngestionSystem.Drink : IngestionSystem.Food))
            return false;

        if (wanted == null)
            return true;

        if (!drink)
            return MetaData(used).EntityPrototype?.ID == wanted;

        return _solutions.TryGetSolution(used, edible.Solution, out _, out var solution) && solution.ContainsPrototype(wanted);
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

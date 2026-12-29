using System.Numerics;
using Content.Server._Citadel.NPC;
using Content.Server.Chat.Systems;
using Content.Shared._Arcane.ERP;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Chat;
using Content.Shared.Damage.Components;
using Content.Shared.Destructible;
using Content.Shared.Doors.Components;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Station;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Tag;
using Content.Shared.Tools.Systems;
using Content.Shared.Wall;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Links a dorm beacon to a lodger monitor, checks the room in front of the monitor, and houses visitors there.
/// </summary>
public sealed partial class LodgerMonitorSystem : EntitySystem
{
    private const int MinTiles = 6;
    private const int MaxTiles = 15;
    private static readonly Vector2i[] Offsets = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly SharedToolSystem _tools = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly HungerSystem _hunger = default!;
    [Dependency] private readonly ArousalSystem _arousal = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly StationVisitorSocialSystem _social = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;

    private readonly Dictionary<EntityUid, EntityUid> _pendingBeacon = new();
    private readonly Dictionary<EntityUid, GuestVisit> _guests = new();
    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<LodgerMonitorComponent, InteractUsingEvent>(OnMonitorInteract);
        SubscribeLocalEvent<StationVisitorBeaconComponent, InteractUsingEvent>(OnBeaconInteract);
        SubscribeLocalEvent<LodgerMonitorComponent, ComponentShutdown>(OnMonitorGone);
        SubscribeLocalEvent<LodgerMonitorComponent, BreakageEventArgs>(OnMonitorBroken);
        SubscribeLocalEvent<LodgerMonitorComponent, DestructionEventArgs>(OnMonitorDestroyed);
        SubscribeLocalEvent<StationVisitorBeaconComponent, ComponentShutdown>(OnBeaconGone);
        SubscribeLocalEvent<StationVisitorBeaconComponent, DestructionEventArgs>(OnBeaconDestroyed);
        Subs.BuiEvents<LodgerMonitorComponent>(LodgerMonitorUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnUiOpened);
            subs.Event<LodgerMonitorToggleMessage>(OnToggle);
        });
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + TimeSpan.FromSeconds(2);
        var monitors = EntityQueryEnumerator<LodgerMonitorComponent>();
        while (monitors.MoveNext(out var uid, out var monitor))
            Recheck((uid, monitor));

        HouseVisitors();
        UpdateLodgers();
        UpdateGuests();
    }

    public bool IsResidentOrGuest(EntityUid uid)
    {
        return HasComp<LodgerComponent>(uid) || _guests.ContainsKey(uid);
    }

    public bool HoldInRoom(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform)
    {
        if (!TryComp<LodgerComponent>(uid, out var lodger) || visitor.Leaving)
            return false;

        if (!TryComp<LodgerMonitorComponent>(lodger.Monitor, out var monitor) || monitor.RoomState != LodgerRoomState.Valid)
        {
            Release(uid);
            return false;
        }

        if (!HostingGuest(uid) && _timing.CurTime >= lodger.NextIdle)
        {
            lodger.NextIdle = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(12f, 24f));
            if (TryRoomSpot(lodger.Monitor, out var spot))
            {
                visitor.TravelTarget = spot;
                visitor.RouteReady = false;
            }
        }

        TryRest(uid, visitor, lodger.Monitor);
        TryStore(uid, lodger.Monitor);
        _visitors.SyncVisitor(uid);
        return true;
    }

    private void OnBeaconInteract(Entity<StationVisitorBeaconComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !_tools.HasQuality(args.Used, SharedToolSystem.PulseQuality))
            return;

        if (ent.Comp.Purpose != StationVisitorBeaconPurpose.Dorm)
        {
            _popup.PopupEntity(Loc.GetString("lodger-monitor-need-dorm"), ent, args.User);
            args.Handled = true;
            return;
        }

        _pendingBeacon[args.User] = ent.Owner;
        _popup.PopupEntity(Loc.GetString("lodger-monitor-beacon-ready"), ent, args.User);
        args.Handled = true;
    }

    private void OnMonitorInteract(Entity<LodgerMonitorComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !_tools.HasQuality(args.Used, SharedToolSystem.PulseQuality))
            return;

        if (!_pendingBeacon.TryGetValue(args.User, out var beacon) || !Exists(beacon))
        {
            _popup.PopupEntity(Loc.GetString("lodger-monitor-pick-beacon"), ent, args.User);
            args.Handled = true;
            return;
        }

        ent.Comp.Beacon = beacon;
        Dirty(ent);
        _pendingBeacon.Remove(args.User);
        Recheck(ent);
        _popup.PopupEntity(Loc.GetString("lodger-monitor-linked"), ent, args.User);
        args.Handled = true;
    }

    private void OnToggle(Entity<LodgerMonitorComponent> ent, ref LodgerMonitorToggleMessage args)
    {
        ent.Comp.Accepting = !ent.Comp.Accepting;
        Dirty(ent);
        UpdateUi(ent);
    }

    private void OnUiOpened(Entity<LodgerMonitorComponent> ent, ref BoundUIOpenedEvent args)
    {
        UpdateUi(ent);
    }

    private void OnMonitorGone(Entity<LodgerMonitorComponent> ent, ref ComponentShutdown args) => CloseRoom(ent.Owner);
    private void OnMonitorBroken(Entity<LodgerMonitorComponent> ent, ref BreakageEventArgs args) => CloseRoom(ent.Owner);
    private void OnMonitorDestroyed(Entity<LodgerMonitorComponent> ent, ref DestructionEventArgs args) => CloseRoom(ent.Owner);

    private void OnBeaconGone(Entity<StationVisitorBeaconComponent> ent, ref ComponentShutdown args) => CloseBeacon(ent.Owner);
    private void OnBeaconDestroyed(Entity<StationVisitorBeaconComponent> ent, ref DestructionEventArgs args) => CloseBeacon(ent.Owner);

    public void HandleVisitorDeath(EntityUid uid)
    {
        Release(uid);
    }

    private void CloseBeacon(EntityUid beacon)
    {
        var query = EntityQueryEnumerator<LodgerMonitorComponent>();
        while (query.MoveNext(out var uid, out var monitor))
        {
            if (monitor.Beacon != beacon)
                continue;

            monitor.Beacon = null;
            monitor.RoomState = LodgerRoomState.Unlinked;
            Dirty(uid, monitor);
            CloseRoom(uid);
            UpdateUi((uid, monitor));
        }
    }

    private void CloseRoom(EntityUid monitor)
    {
        var lodgers = EntityQueryEnumerator<LodgerComponent>();
        while (lodgers.MoveNext(out var uid, out var lodger))
        {
            if (lodger.Monitor == monitor)
                Release(uid);
        }
    }

    private void Recheck(Entity<LodgerMonitorComponent> ent)
    {
        if (ent.Comp.Beacon is not { } beacon || !Exists(beacon)
            || !TryComp<StationVisitorBeaconComponent>(beacon, out var purpose))
        {
            ent.Comp.RoomState = LodgerRoomState.Unlinked;
            ent.Comp.TileCount = 0;
            ent.Comp.BedCount = 0;
            Dirty(ent);
            CloseRoom(ent.Owner);
            UpdateUi(ent);
            return;
        }

        if (purpose.Purpose != StationVisitorBeaconPurpose.Dorm)
        {
            ent.Comp.RoomState = LodgerRoomState.WrongPurpose;
            ent.Comp.TileCount = 0;
            ent.Comp.BedCount = 0;
            Dirty(ent);
            CloseRoom(ent.Owner);
            UpdateUi(ent);
            return;
        }

        var result = ScanRoom(ent.Owner, out var tiles, out var beds);
        ent.Comp.TileCount = tiles;
        ent.Comp.BedCount = beds;
        ent.Comp.RoomState = result;
        Dirty(ent);
        if (result != LodgerRoomState.Valid)
            CloseRoom(ent.Owner);
        UpdateUi(ent);
    }

    private LodgerRoomState ScanRoom(EntityUid monitor, out int tiles, out int beds)
    {
        tiles = 0;
        beds = 0;
        var xform = Transform(monitor);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return LodgerRoomState.NoGrid;

        var facing = _transform.GetWorldRotation(monitor);
        if (TryComp<WallMountComponent>(monitor, out var mount))
            facing += mount.Direction;

        var origin = _maps.TileIndicesFor(gridUid, grid, xform.Coordinates);
        if (!TryFrontTile(gridUid, grid, origin, facing, out var start))
            return LodgerRoomState.NoFront;

        var seen = new HashSet<Vector2i> { start };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var tile = queue.Dequeue();
            tiles++;
            if (tiles > MaxTiles)
                return LodgerRoomState.TooLarge;

            foreach (var offset in Offsets)
            {
                var next = tile + offset;
                if (!seen.Add(next) || IsBlocked(gridUid, grid, next))
                    continue;
                queue.Enqueue(next);
            }
        }

        beds = CountBeds(gridUid, grid, seen);
        CountStorage(gridUid, grid, seen);
        if (tiles < MinTiles)
            return LodgerRoomState.TooSmall;
        if (beds <= 0)
            return LodgerRoomState.NoBed;
        return LodgerRoomState.Valid;
    }

    private bool TryFrontTile(EntityUid gridUid, MapGridComponent grid, Vector2i origin, Angle facing, out Vector2i start)
    {
        var step = facing.GetCardinalDir().ToVec();
        start = origin + new Vector2i((int) MathF.Round(step.X), (int) MathF.Round(step.Y));
        if (!IsBlocked(gridUid, grid, start))
            return true;

        foreach (var offset in Offsets)
        {
            var candidate = origin + offset;
            if (IsBlocked(gridUid, grid, candidate))
                continue;

            start = candidate;
            return true;
        }

        return false;
    }

    private bool IsBlocked(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        if (!_maps.TryGetTileRef(gridUid, grid, tile, out var tileRef) || tileRef.Tile.IsEmpty)
            return true;

        var anchored = _maps.GetAnchoredEntitiesEnumerator(gridUid, grid, tile);
        while (anchored.MoveNext(out var uid))
        {
            if (uid == null)
                continue;

            if (IsOpenDivider(uid.Value))
                continue;

            if (_tags.HasTag(uid.Value, "Wall") || HasComp<AirlockComponent>(uid.Value) || HasComp<DoorComponent>(uid.Value))
                return true;
        }

        return false;
    }

    private bool IsOpenDivider(EntityUid uid)
    {
        var id = MetaData(uid).EntityPrototype?.ID ?? string.Empty;
        if (id.Contains("Windoor", StringComparison.OrdinalIgnoreCase) || id.Contains("Window", StringComparison.OrdinalIgnoreCase))
            return true;
        if (id.Contains("Partition", StringComparison.OrdinalIgnoreCase) || id.Contains("Railing", StringComparison.OrdinalIgnoreCase))
            return true;
        return _tags.HasTag(uid, "Window");
    }

    private int CountBeds(EntityUid gridUid, MapGridComponent grid, HashSet<Vector2i> room)
    {
        return BedsOnTiles(gridUid, room).Count;
    }

    private List<EntityUid> BedsOnTiles(EntityUid gridUid, HashSet<Vector2i> room)
    {
        var beds = new List<EntityUid>();
        var seen = new HashSet<EntityUid>();
        foreach (var tile in room)
        {
            foreach (var uid in _lookup.GetLocalEntitiesIntersecting(gridUid, tile))
            {
                if (!seen.Add(uid) || !IsBed(uid))
                    continue;
                beds.Add(uid);
            }
        }

        return beds;
    }

    private void CountStorage(EntityUid gridUid, MapGridComponent grid, HashSet<Vector2i> room)
    {
        foreach (var tile in room)
        {
            var anchored = _maps.GetAnchoredEntitiesEnumerator(gridUid, grid, tile);
            while (anchored.MoveNext(out var uid))
            {
                if (uid == null)
                    continue;
                _ = HasComp<StorageComponent>(uid.Value) || HasComp<EntityStorageComponent>(uid.Value);
            }
        }
    }

    private bool IsBed(EntityUid uid)
    {
        if (!TryComp<StrapComponent>(uid, out var strap) || !strap.Enabled)
            return false;

        var id = MetaData(uid).EntityPrototype?.ID ?? string.Empty;
        if (id.Equals("DogBed", StringComparison.OrdinalIgnoreCase) || id.Contains("Bedsheet", StringComparison.OrdinalIgnoreCase))
            return false;

        // Матрас и операционный стол наследуют метку Bed, но в id слова Bed нет.
        return _tags.HasTag(uid, "Bed") || id.Contains("Bed", StringComparison.OrdinalIgnoreCase);
    }

    private void HouseVisitors()
    {
        var monitors = EntityQueryEnumerator<LodgerMonitorComponent, TransformComponent>();
        while (monitors.MoveNext(out var monitorUid, out var monitor, out var monitorXform))
        {
            if (!monitor.Accepting || monitor.RoomState != LodgerRoomState.Valid)
                continue;

            var free = monitor.BedCount - CountLodgers(monitorUid);
            if (free <= 0)
                continue;

            var visitors = EntityQueryEnumerator<StationVisitorComponent, TransformComponent>();
            while (visitors.MoveNext(out var visitorUid, out var visitor, out var visitorXform) && free > 0)
            {
                if (visitor.Leaving || HasComp<LodgerComponent>(visitorUid) || _guests.ContainsKey(visitorUid))
                    continue;
                if (visitorXform.MapID != monitorXform.MapID)
                    continue;
                if (visitorXform.GridUid != monitorXform.GridUid
                    && _stations.GetOwningStation(visitorUid, visitorXform) != _stations.GetOwningStation(monitorUid, monitorXform))
                    continue;

                MakeLodger(visitorUid, visitor, monitorUid);
                free--;
            }
        }
    }

    private void MakeLodger(EntityUid uid, StationVisitorComponent visitor, EntityUid monitor)
    {
        var lodger = EnsureComp<LodgerComponent>(uid);
        lodger.Monitor = monitor;
        lodger.Tasks.Clear();
        lodger.NextTask = _timing.CurTime + TimeSpan.FromMinutes(2);
        lodger.NextInvite = _timing.CurTime + TimeSpan.FromMinutes(1);
        _visitors.AssignLodgerTask(uid, visitor);
        lodger.Tasks.Add(TaskText(visitor));
    }

    private void UpdateLodgers()
    {
        var query = EntityQueryEnumerator<LodgerComponent, StationVisitorComponent>();
        while (query.MoveNext(out var uid, out var lodger, out var visitor))
        {
            if (visitor.Leaving || !TryComp<MobStateComponent>(uid, out var state) || state.CurrentState == MobState.Dead)
            {
                Release(uid);
                continue;
            }

            if (visitor.Completed)
            {
                if (lodger.Tasks.Count > 0)
                    lodger.Tasks.RemoveAt(0);
                _visitors.AssignLodgerTask(uid, visitor);
                if (lodger.Tasks.Count == 0)
                    lodger.Tasks.Add(TaskText(visitor));
                else
                    lodger.Tasks[0] = TaskText(visitor);
            }

            if (_timing.CurTime >= lodger.NextTask && lodger.Tasks.Count < 5)
            {
                lodger.NextTask = _timing.CurTime + TimeSpan.FromMinutes(3);
                lodger.Tasks.Add(MakeTaskText(visitor));
            }

            if (_timing.CurTime >= lodger.NextInvite)
            {
                lodger.NextInvite = _timing.CurTime + TimeSpan.FromMinutes(2);
                TryInvite(uid, lodger);
            }

            if (TryComp<LodgerMonitorComponent>(lodger.Monitor, out _))
                UpdateUi(lodger.Monitor);
        }
    }

    private string MakeTaskText(StationVisitorComponent visitor)
    {
        return visitor.Need == StationVisitorNeed.Production
            ? Loc.GetString("lodger-monitor-task-production")
            : Loc.GetString("lodger-monitor-task-service");
    }

    private string TaskText(StationVisitorComponent visitor)
    {
        return visitor.Task switch
        {
            StationVisitorTask.Produce => Loc.GetString("station-visitor-need-produce-wait"),
            StationVisitorTask.Dish => Loc.GetString("station-visitor-need-dish-any"),
            StationVisitorTask.Laundry => Loc.GetString("station-visitor-need-laundry"),
            StationVisitorTask.Intimate => Loc.GetString("station-visitor-need-intimate"),
            StationVisitorTask.Write => Loc.GetString("station-visitor-need-write"),
            StationVisitorTask.FindItem => Loc.GetString("station-visitor-need-book"),
            _ => Loc.GetString("station-visitor-need-drink-any"),
        };
    }

    private int CountLodgers(EntityUid monitor)
    {
        var count = 0;
        var query = EntityQueryEnumerator<LodgerComponent>();
        while (query.MoveNext(out _, out var lodger))
        {
            if (lodger.Monitor == monitor)
                count++;
        }

        return count;
    }

    private bool TryRoomSpot(EntityUid monitor, out EntityCoordinates spot)
    {
        spot = Transform(monitor).Coordinates;
        var xform = Transform(monitor);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var facing = _transform.GetWorldRotation(monitor);
        if (TryComp<WallMountComponent>(monitor, out var mount))
            facing += mount.Direction;
        var origin = _maps.TileIndicesFor(gridUid, grid, xform.Coordinates);
        if (!TryFrontTile(gridUid, grid, origin, facing, out var start))
            return false;
        spot = _maps.GridTileToLocal(gridUid, grid, start);
        return true;
    }

    private void TryRest(EntityUid uid, StationVisitorComponent visitor, EntityUid monitor)
    {
        if (TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled)
            return;

        foreach (var bed in BedsInRoom(monitor))
        {
            if (!TryComp<StrapComponent>(bed, out var strap) || strap.BuckledEntities.Count > 0)
                continue;
            visitor.TravelTarget = Transform(bed).Coordinates;
            visitor.RouteReady = false;
            return;
        }
    }

    private void TryStore(EntityUid uid, EntityUid monitor)
    {
        if (!_inventory.TryFind(uid, item => HasComp<EdibleComponent>(item) || MetaData(item).EntityPrototype?.ID.Contains("Clothing") == true, out var item))
            return;

        foreach (var storage in StorageInRoom(monitor))
        {
            if (_interaction.InteractUsing(uid, item, storage, Transform(storage).Coordinates))
                return;
        }
    }

    private List<EntityUid> BedsInRoom(EntityUid monitor)
    {
        var state = ScanRoom(monitor, out _, out _);
        if (state != LodgerRoomState.Valid && state != LodgerRoomState.TooSmall && state != LodgerRoomState.NoBed)
            return new List<EntityUid>();

        var xform = Transform(monitor);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return new List<EntityUid>();

        var facing = _transform.GetWorldRotation(monitor);
        if (TryComp<WallMountComponent>(monitor, out var mount))
            facing += mount.Direction;
        var origin = _maps.TileIndicesFor(gridUid, grid, xform.Coordinates);
        if (!TryFrontTile(gridUid, grid, origin, facing, out var start))
            return new List<EntityUid>();

        var seen = new HashSet<Vector2i> { start };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(start);
        while (queue.Count > 0 && seen.Count <= MaxTiles)
        {
            var tile = queue.Dequeue();
            foreach (var offset in Offsets)
            {
                var next = tile + offset;
                if (!seen.Add(next) || IsBlocked(gridUid, grid, next))
                    continue;
                queue.Enqueue(next);
            }
        }

        return BedsOnTiles(gridUid, seen);
    }

    private List<EntityUid> StorageInRoom(EntityUid monitor)
    {
        var list = new List<EntityUid>();
        foreach (var uid in AnchoredInRoom(monitor))
        {
            if (HasComp<StorageComponent>(uid) || HasComp<EntityStorageComponent>(uid))
                list.Add(uid);
        }

        return list;
    }

    private List<EntityUid> AnchoredInRoom(EntityUid monitor)
    {
        var list = new List<EntityUid>();
        var roomState = ScanRoom(monitor, out _, out _);
        if (roomState != LodgerRoomState.Valid && roomState != LodgerRoomState.TooSmall && roomState != LodgerRoomState.NoBed)
            return list;

        var xform = Transform(monitor);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return list;

        // Re-scan tiles already accepted by the last valid room size. A short flood is enough for beds and storage.
        var facing = _transform.GetWorldRotation(monitor);
        if (TryComp<WallMountComponent>(monitor, out var mount))
            facing += mount.Direction;
        var origin = _maps.TileIndicesFor(gridUid, grid, xform.Coordinates);
        if (!TryFrontTile(gridUid, grid, origin, facing, out var start))
            return list;
        var seen = new HashSet<Vector2i> { start };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(start);
        while (queue.Count > 0 && seen.Count <= MaxTiles)
        {
            var tile = queue.Dequeue();
            var anchored = _maps.GetAnchoredEntitiesEnumerator(gridUid, grid, tile);
            while (anchored.MoveNext(out var uid))
            {
                if (uid != null)
                    list.Add(uid.Value);
            }

            foreach (var offset in Offsets)
            {
                var next = tile + offset;
                if (!seen.Add(next) || IsBlocked(gridUid, grid, next))
                    continue;
                queue.Enqueue(next);
            }
        }

        return list;
    }

    public bool HoldGuest(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform)
    {
        if (!_guests.TryGetValue(uid, out var visit) || visitor.Leaving)
            return false;

        if (!TryComp<LodgerMonitorComponent>(visit.Monitor, out var monitor) || monitor.RoomState != LodgerRoomState.Valid
            || !Exists(visit.Host) || _timing.CurTime >= visit.Until)
        {
            EndGuest(uid, visitor);
            return false;
        }

        if (!TryRoomSpot(visit.Monitor, out var spot))
            return true;

        if (!_transform.InRange(xform.Coordinates, spot, 2.2f))
        {
            visitor.TravelTarget = spot;
            visitor.RouteReady = false;
            return true;
        }

        visitor.TravelTarget = null;
        TryGuestRest(uid, visitor, visit.Monitor);
        if (!visit.Spoke && Exists(visit.Host))
        {
            visit.Spoke = true;
            visit.Chat = _random.Next(1, 4);
            visit.ReplyAt = _timing.CurTime + TimeSpan.FromSeconds(1.2);
            Speak(visit.Host, "station-visitor-mind-chat-" + visit.Chat);
        }
        else if (visit.Spoke && !visit.Replied && _timing.CurTime >= visit.ReplyAt)
        {
            visit.Replied = true;
            Speak(uid, "station-visitor-mind-chat-reply-" + visit.Chat);
        }

        return true;
    }

    private void UpdateGuests()
    {
        var stale = new List<EntityUid>();
        foreach (var (uid, visit) in _guests)
        {
            if (!Exists(uid) || _timing.CurTime >= visit.Until)
                stale.Add(uid);
        }

        foreach (var uid in stale)
        {
            if (TryComp<StationVisitorComponent>(uid, out var visitor))
                EndGuest(uid, visitor);
            else
                _guests.Remove(uid);
        }

        if (!_random.Prob(0.35f))
            return;

        var monitors = EntityQueryEnumerator<LodgerMonitorComponent, TransformComponent>();
        while (monitors.MoveNext(out var monitorUid, out var monitor, out var monitorXform))
        {
            if (monitor.RoomState != LodgerRoomState.Valid || !TryPickHost(monitorUid, out var host))
                continue;

            var visitors = EntityQueryEnumerator<StationVisitorComponent, TransformComponent>();
            while (visitors.MoveNext(out var visitorUid, out var visitor, out var visitorXform))
            {
                if (visitorUid == host || visitor.Leaving || HasComp<LodgerComponent>(visitorUid) || _guests.ContainsKey(visitorUid))
                    continue;
                if (visitorXform.MapID != monitorXform.MapID)
                    continue;
                if (_stations.GetOwningStation(visitorUid, visitorXform) != _stations.GetOwningStation(monitorUid, monitorXform))
                    continue;
                if (_social.IsOccupied(visitorUid) || _social.IsHeld(visitorUid))
                    continue;

                _guests[visitorUid] = new GuestVisit
                {
                    Monitor = monitorUid,
                    Host = host,
                    Until = _timing.CurTime + TimeSpan.FromSeconds(45),
                    ReplyAt = _timing.CurTime + TimeSpan.FromSeconds(8),
                };
                return;
            }
        }
    }

    private void TryInvite(EntityUid lodger, LodgerComponent lodgerComp)
    {
        if (!TryRoomSpot(lodgerComp.Monitor, out var spot) || HostingGuest(lodger))
            return;

        if (!TryComp<LodgerMonitorComponent>(lodgerComp.Monitor, out var monitor) || monitor.RoomState != LodgerRoomState.Valid)
            return;

        if (!_social.CanTakePartInSex(lodger))
            return;

        var visitors = EntityQueryEnumerator<StationVisitorComponent, TransformComponent>();
        while (visitors.MoveNext(out var other, out var visitor, out _))
        {
            if (other == lodger || visitor.Leaving || _guests.ContainsKey(other))
                continue;
            if (_stations.GetOwningStation(other) != _stations.GetOwningStation(lodger))
                continue;

            if (_social.TryBeginRoomSex(lodger, other, spot))
            {
                Speak(lodger, "lodger-invite-room");
                return;
            }
        }

        var players = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (players.MoveNext(out var player, out _, out var playerXform))
        {
            if (HasComp<StationVisitorComponent>(player))
                continue;
            if (_stations.GetOwningStation(player, playerXform) != _stations.GetOwningStation(lodger))
                continue;
            if (!_social.AcceptsPlayerInvite(lodger, player))
                continue;

            Speak(lodger, "lodger-invite-room");
            return;
        }
    }

    private bool TryPickHost(EntityUid monitor, out EntityUid host)
    {
        host = default;
        var query = EntityQueryEnumerator<LodgerComponent>();
        while (query.MoveNext(out var uid, out var lodger))
        {
            if (lodger.Monitor != monitor || HostingGuest(uid) || _social.IsHeld(uid))
                continue;

            host = uid;
            return true;
        }

        return false;
    }

    private bool HostingGuest(EntityUid lodger)
    {
        foreach (var visit in _guests.Values)
        {
            if (visit.Host == lodger)
                return true;
        }

        return false;
    }

    private void TryGuestRest(EntityUid uid, StationVisitorComponent visitor, EntityUid monitor)
    {
        if (_buckle.IsBuckled(uid))
            return;

        foreach (var strap in AnchoredInRoom(monitor))
        {
            if (!TryComp<StrapComponent>(strap, out var seat) || seat.BuckledEntities.Count > 0)
                continue;
            if (!_buckle.TryBuckle(uid, uid, strap, popup: false))
                continue;

            visitor.SitUntil = _timing.CurTime + TimeSpan.FromSeconds(30);
            return;
        }
    }

    private void EndGuest(EntityUid uid, StationVisitorComponent visitor)
    {
        _guests.Remove(uid);
        visitor.TravelTarget = null;
        visitor.SitUntil = TimeSpan.Zero;
        if (_buckle.IsBuckled(uid))
            _buckle.TryUnbuckle(uid, uid, popup: false);
    }

    private void Speak(EntityUid uid, string key)
    {
        _chat.TrySendInGameICMessage(uid, Loc.GetString(key), InGameICChatType.Speak, false, checkRadioPrefix: false, ignoreActionBlocker: true);
    }

    private void Release(EntityUid uid)
    {
        RemComp<LodgerComponent>(uid);
    }

    private sealed class GuestVisit
    {
        public EntityUid Monitor;
        public EntityUid Host;
        public TimeSpan Until;
        public TimeSpan ReplyAt;
        public int Chat = 1;
        public bool Spoke;
        public bool Replied;
    }

    private void UpdateUi(EntityUid uid)
    {
        if (TryComp<LodgerMonitorComponent>(uid, out var monitor))
            UpdateUi((uid, monitor));
    }

    private void UpdateUi(Entity<LodgerMonitorComponent> ent)
    {
        var state = new LodgerMonitorBuiState
        {
            RoomState = ent.Comp.RoomState,
            Accepting = ent.Comp.Accepting,
            TileCount = ent.Comp.TileCount,
            BedCount = ent.Comp.BedCount,
            Status = StatusText(ent.Owner, ent.Comp),
        };

        var lodgers = EntityQueryEnumerator<LodgerComponent, StationVisitorComponent, MetaDataComponent>();
        while (lodgers.MoveNext(out var uid, out var lodger, out var visitor, out var meta))
        {
            if (lodger.Monitor != ent.Owner)
                continue;

            var entry = new LodgerMonitorEntry
            {
                Lodger = GetNetEntity(uid),
                Name = meta.EntityName,
                Health = HealthText(uid),
                Lust = LustText(uid),
                Hunger = HungerText(uid),
                Need = TaskText(visitor),
                Tasks = new List<string>(lodger.Tasks),
            };
            state.Lodgers.Add(entry);
            foreach (var task in lodger.Tasks)
                state.Tasks.Add($"{meta.EntityName}: {task}");
        }

        _ui.SetUiState(ent.Owner, LodgerMonitorUiKey.Key, state);
    }

    private string StatusText(EntityUid uid, LodgerMonitorComponent monitor)
    {
        return monitor.RoomState switch
        {
            LodgerRoomState.TooLarge => Loc.GetString("lodger-monitor-too-large", ("tiles", monitor.TileCount)),
            LodgerRoomState.TooSmall => Loc.GetString("lodger-monitor-too-small", ("tiles", monitor.TileCount)),
            LodgerRoomState.NoBed => Loc.GetString("lodger-monitor-no-bed", ("tiles", monitor.TileCount)),
            LodgerRoomState.NoGrid => Loc.GetString("lodger-monitor-no-grid"),
            LodgerRoomState.NoFront => Loc.GetString("lodger-monitor-no-front"),
            LodgerRoomState.WrongPurpose => Loc.GetString("lodger-monitor-wrong-purpose"),
            LodgerRoomState.Invalid => Loc.GetString("lodger-monitor-invalid"),
            LodgerRoomState.Valid when monitor.BedCount - CountLodgers(uid) <= 0
                => Loc.GetString("lodger-monitor-no-places", ("tiles", monitor.TileCount), ("beds", monitor.BedCount)),
            LodgerRoomState.Valid => Loc.GetString("lodger-monitor-valid", ("tiles", monitor.TileCount), ("beds", monitor.BedCount)),
            _ => Loc.GetString("lodger-monitor-unlinked"),
        };
    }

    private string HealthText(EntityUid uid)
    {
        if (TryComp<MobStateComponent>(uid, out var state) && state.CurrentState != MobState.Alive)
            return Loc.GetString("lodger-monitor-health-bad");
        if (TryComp<DamageableComponent>(uid, out var damage) && damage.TotalDamage > 20)
            return Loc.GetString("lodger-monitor-health-hurt");
        return Loc.GetString("lodger-monitor-health-ok");
    }

    private string LustText(EntityUid uid)
    {
        if (!TryComp<ArousalComponent>(uid, out var arousal))
            return Loc.GetString("lodger-monitor-lust", ("value", 0));
        return Loc.GetString("lodger-monitor-lust", ("value", (int) _arousal.GetArousal(arousal)));
    }

    private string HungerText(EntityUid uid)
    {
        if (!TryComp<HungerComponent>(uid, out var hunger))
            return Loc.GetString("lodger-monitor-hunger-ok");
        var threshold = _hunger.GetHungerThreshold(hunger);
        return threshold is HungerThreshold.Peckish or HungerThreshold.Starving or HungerThreshold.Dead
            ? Loc.GetString("lodger-monitor-hunger-low")
            : Loc.GetString("lodger-monitor-hunger-ok");
    }
}

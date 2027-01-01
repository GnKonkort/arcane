using System.Linq;
using Content.Server._Citadel.NPC;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Body.Systems;
using Content.Shared.Buckle;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Paper;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Station;
using Content.Shared.Tag;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Food and drink orders of visitors: from the order monitor to the cook and the bartender, and back to the table.
/// </summary>
public sealed partial class StationVisitorOrderSystem : EntitySystem
{
    private const float MonitorReach = 2.8f;

    // A second order is only worth a walk when everything is close to where the visitor already waits.
    private const float SecondOrderRange = 20f;
    private const float AgainChance = 0.3f;
    private const int MaxRounds = 2;
    private static readonly TimeSpan OrderTime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan PrintCooldown = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CancelPause = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan FinishPause = TimeSpan.FromMinutes(5);
    private static readonly EntProtoId Paper = "Paper";
    private static readonly SoundSpecifier PrintSound = new SoundPathSpecifier("/Audio/Machines/printer.ogg");

    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly PaperSystem _paper = default!;
    [Dependency] private readonly RotateToFaceSystem _rotate = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly StationVisitorBeaconSystem _beacons = default!;
    [Dependency] private readonly StationVisitorDriveSystem _drives = default!;
    [Dependency] private readonly StationVisitorSocialSystem _social = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly LodgerMonitorSystem _lodgers = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;

    private int _lastId;
    private TimeSpan _nextUpdate;

    public override void Initialize()
    {
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
        SubscribeLocalEvent<StationVisitorOrdersComponent, ComponentShutdown>(OnShutdown);
        Subs.BuiEvents<VisitorOrderListComponent>(VisitorOrderUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnListOpened);
            subs.Event<VisitorOrderPrintMessage>(OnPrint);
        });
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextUpdate)
            return;

        _nextUpdate = _timing.CurTime + TimeSpan.FromSeconds(1);
        var query = EntityQueryEnumerator<StationVisitorOrdersComponent, StationVisitorComponent>();
        while (query.MoveNext(out var uid, out var orders, out var visitor))
        {
            if (orders.Dining)
                UpdateDining(uid, orders, visitor);
        }

        var monitors = EntityQueryEnumerator<VisitorOrderListComponent>();
        while (monitors.MoveNext(out var uid, out var list))
        {
            if (_ui.IsUiOpen(uid, VisitorOrderUiKey.Key) && TotalPrice(uid, list) != list.ShownPrice)
                SendState(uid, list);
        }
    }

    public bool HasOpen(EntityUid uid)
    {
        return TryComp<StationVisitorOrdersComponent>(uid, out var orders) && orders.Open.Count > 0;
    }

    public bool HasOpen(EntityUid uid, bool drink)
    {
        return TryComp<StationVisitorOrdersComponent>(uid, out var orders) && orders.Open.Exists(order => order.Drink == drink);
    }

    /// <summary>
    /// True from the first order until the visitor has received and finished everything.
    /// </summary>
    public bool IsDining(EntityUid uid)
    {
        return TryComp<StationVisitorOrdersComponent>(uid, out var orders) && orders.Dining;
    }

    public bool TryGetServed(EntityUid uid, out EntityUid item)
    {
        item = default;
        if (!TryComp<StationVisitorOrdersComponent>(uid, out var orders))
            return false;

        foreach (var served in orders.Served)
        {
            if (TerminatingOrDeleted(served))
                continue;

            item = served;
            return true;
        }

        return false;
    }

    /// <summary>
    /// The visitor came to the station for this drink or dish. Lodgers get their tasks through their own monitor.
    /// </summary>
    public bool WantsVisitOrder(EntityUid uid, bool drink)
    {
        return TryComp<StationVisitorComponent>(uid, out var visitor)
            && !visitor.Completed
            && !visitor.Leaving
            && visitor.Task == (drink ? StationVisitorTask.Drink : StationVisitorTask.Dish)
            && !HasComp<LodgerComponent>(uid);
    }

    public bool HasMonitor(EntityUid uid)
    {
        if (_stations.GetOwningStation(uid) is not { } station)
            return false;

        var query = EntityQueryEnumerator<VisitorOrderMonitorComponent>();
        while (query.MoveNext(out var monitor, out _))
        {
            if (_stations.GetOwningStation(monitor) == station)
                return true;
        }

        return false;
    }

    /// <summary>
    /// The nearest working order monitor this visitor may use now. Somebody must be able to see the order too.
    /// </summary>
    public bool TryFindMonitor(EntityUid uid, bool drink, out EntityUid monitor)
    {
        monitor = default;
        var waiting = false;
        if (TryComp<StationVisitorOrdersComponent>(uid, out var orders))
        {
            if (_timing.CurTime < orders.NextOrder)
                return false;

            waiting = orders.Open.Count > 0;
        }

        var xform = Transform(uid);
        if (_stations.GetOwningStation(uid, xform) is not { } station || !HasList(station, drink))
            return false;

        if (waiting
            && (!_beacons.TryFindPlace(uid, Purpose(drink), out var place) || !_transform.InRange(uid, place, SecondOrderRange)))
            return false;

        var best = waiting ? SecondOrderRange : float.MaxValue;
        var query = EntityQueryEnumerator<VisitorOrderMonitorComponent, TransformComponent>();
        while (query.MoveNext(out var candidate, out _, out var candidateXform))
        {
            if (candidateXform.MapID != xform.MapID
                || _stations.GetOwningStation(candidate, candidateXform) != station
                || !_power.IsPowered(candidate)
                || _needs.IsFailed(uid, candidate)
                || !_prison.Allows(uid, candidate)
                || !xform.Coordinates.TryDistance(EntityManager, candidateXform.Coordinates, out var distance)
                || distance >= best)
                continue;

            best = distance;
            monitor = candidate;
        }

        return monitor.IsValid();
    }

    /// <summary>
    /// The tile in front of the screen. The monitor hangs on a wall, and the nearest tile can be behind it.
    /// </summary>
    public EntityCoordinates Front(EntityUid monitor)
    {
        var xform = Transform(monitor);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return xform.Coordinates;

        var step = xform.LocalRotation.GetCardinalDir().ToIntVec();
        return _maps.GridTileToLocal(gridUid, grid, _maps.TileIndicesFor(gridUid, grid, xform.Coordinates) + step);
    }

    /// <summary>
    /// Orders at a monitor the visitor has walked up to.
    /// </summary>
    public bool TryPlace(EntityUid uid, EntityUid monitor, bool drink)
    {
        if (TerminatingOrDeleted(monitor)
            || !_power.IsPowered(monitor)
            || !_examine.InRangeUnOccluded(uid, Front(monitor), MonitorReach))
            return false;

        _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(monitor));
        return TryOpen(uid, drink, monitor);
    }

    /// <summary>
    /// Someone asked a visitor what it came for, so it orders by word of mouth.
    /// </summary>
    public void OrderVisit(EntityUid uid)
    {
        foreach (var drink in new[] { true, false })
        {
            if (WantsVisitOrder(uid, drink) && !HasOpen(uid, drink))
                TryOpen(uid, drink, null);
        }
    }

    private bool TryOpen(EntityUid uid, bool drink, EntityUid? monitor)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.Leaving || _stations.GetOwningStation(uid) is not { } station)
            return false;

        var orders = EnsureComp<StationVisitorOrdersComponent>(uid);
        var visit = WantsVisitOrder(uid, drink);
        string? item;
        string name;
        if (visit && visitor.WantedPrototype is { } wanted)
        {
            item = wanted;
            name = visitor.WantedName;
        }
        else if (_lodgers.TryGetWantedMeal(uid, drink, out var asked, out name))
        {
            item = asked;
        }
        else if (!TryPickFor(uid, drink, out item, out name))
        {
            orders.NextOrder = _timing.CurTime + OrderTime;
            return false;
        }

        if (visit)
        {
            visitor.WantedPrototype = item;
            visitor.WantedName = name;
            _visitors.RevealNeed(uid);
        }

        if (orders.Open.Count == 0)
            orders.NextStroll = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(60f, 120f));

        orders.Dining = true;
        orders.Monitor = monitor ?? orders.Monitor;
        orders.Open.Add(new VisitorOrder
        {
            Id = ++_lastId,
            Drink = drink,
            Item = item,
            Name = name,
            Station = station,
            Expires = _timing.CurTime + OrderTime,
            ForVisit = visit,
        });

        // An order by word of mouth has already been spoken in the talk window.
        if (monitor != null)
            _speech.Answer(uid, drink ? "order-drink" : "order-dish", null, ("item", name));
        Log.Info($"visitor {ToPrettyString(uid)} ordered {item}");
        Refresh(station, drink);
        return true;
    }

    /// <summary>
    /// Hands an ordered item over to its customer. Anything else is left to the caller.
    /// </summary>
    public bool TryServe(Entity<StationVisitorComponent> ent, EntityUid user, EntityUid used)
    {
        if (!TryComp<StationVisitorOrdersComponent>(ent, out var orders)
            || orders.Open.Find(order => _visitors.MatchesOrder(order.Drink, order.Item, used)) is not { } order
            || !_inventory.TryTakeFrom(ent, user, used))
            return false;

        orders.Open.Remove(order);
        orders.Delivered = true;
        orders.Served.Add(used);
        if (order.Drink)
            orders.Glasses.Add(used);
        else if (TryComp<EdibleComponent>(used, out var edible))
        {
            foreach (var trash in edible.Trash)
                orders.Plates.Add(trash);
        }

        Log.Info($"visitor {ToPrettyString(ent)} received {order.Item} from {ToPrettyString(user)}");
        if (order.ForVisit && WantsVisitOrder(ent, order.Drink) && ent.Comp.WantedPrototype == order.Item)
            _visitors.CompleteNeed(ent, user);
        else
        {
            _visitors.PayForOrder(ent);
            _social.Thank(ent, user, StationVisitorReputation.Order, "order");
        }

        _speech.SayLater(ent, "served", 3.5f, user);
        _persona.Feel(ent, "fed", 20, 15f);

        // An earlier failure to find a meal must not keep the visitor from this one.
        _drives.Unblock(ent, VisitorDrive.Meal);
        Refresh(order.Station, order.Drink);
        return true;
    }

    /// <summary>
    /// A served item is empty or was refused. True when it was an empty glass that now stands beside the visitor.
    /// </summary>
    public bool FinishServed(EntityUid uid, EntityUid item, bool empty)
    {
        if (!TryComp<StationVisitorOrdersComponent>(uid, out var orders)
            || !TryComp<StationVisitorComponent>(uid, out var visitor)
            || !orders.Served.Remove(item))
            return false;

        var glass = orders.Glasses.Remove(item);
        foreach (var held in _inventory.EnumerateCarried(uid).ToArray())
        {
            if (held != item && MetaData(held).EntityPrototype?.ID is { } id && orders.Plates.Contains(id))
                _inventory.TryPutDown(uid, held);
        }

        var left = empty && glass && _inventory.TryPutDown(uid, item);

        // Closed at once, so a visitor that is still hungry decides about another order before it looks elsewhere.
        if (orders.Open.Count == 0 && orders.Served.Count == 0)
            FinishDining(uid, orders, visitor);
        return left;
    }

    /// <summary>
    /// The visitor gives up everything it has ordered: it was hurt, runs away, leaves, or died.
    /// </summary>
    public void Cancel(EntityUid uid)
    {
        if (!TryComp<StationVisitorOrdersComponent>(uid, out var orders) || !orders.Dining)
            return;

        var open = TakeOpen(orders);
        orders.Served.Clear();
        orders.Rounds = 0;
        LeaveTable(uid, orders);
        Pause(orders, CancelPause);
        Refresh(open);
        if (open.Count > 0)
            Log.Info($"visitor {ToPrettyString(uid)} cancelled {open.Count} orders");
    }

    private void OnShutdown(Entity<StationVisitorOrdersComponent> ent, ref ComponentShutdown args)
    {
        Refresh(TakeOpen(ent.Comp));
    }

    private void UpdateDining(EntityUid uid, StationVisitorOrdersComponent orders, StationVisitorComponent visitor)
    {
        if (visitor.Leaving || !_mobState.IsAlive(uid))
        {
            Cancel(uid);
            return;
        }

        if (orders.Open.Count > 0)
        {
            var station = _stations.GetOwningStation(uid);
            if (orders.Open.Exists(order => order.Station != station))
            {
                Cancel(uid);
                return;
            }

            ExpireOrders(uid, orders);
        }

        // It is still eating, and the plate or glass is put down after that.
        if (TryComp<StationVisitorNeedsComponent>(uid, out var needs) && needs.BoughtItem != null)
            return;

        orders.Served.RemoveAll(item => TerminatingOrDeleted(item)
            || !_inventory.IsWornOrCarried(uid, item) && !_transform.InRange(uid, item, MonitorReach));
        if (orders.Open.Count == 0 && orders.Served.Count == 0)
            FinishDining(uid, orders, visitor);
    }

    private void ExpireOrders(EntityUid uid, StationVisitorOrdersComponent orders)
    {
        var expired = orders.Open.FindAll(order => order.Expires <= _timing.CurTime);
        if (expired.Count == 0)
            return;

        orders.Open.RemoveAll(expired.Contains);
        Pause(orders, TimeSpan.FromMinutes(_random.NextFloat(10f, 15f)));
        _persona.Feel(uid, "waited", -18, 12f);
        if (_random.Prob(0.5f))
            _persona.Sound(uid, "Sigh");
        _speech.Answer(uid, "order-expired", null, ("item", expired[0].Name));
        Refresh(expired);
    }

    private void FinishDining(EntityUid uid, StationVisitorOrdersComponent orders, StationVisitorComponent visitor)
    {
        LeaveTable(uid, orders);
        orders.Rounds++;
        var delivered = orders.Delivered;
        orders.Delivered = false;
        if (delivered && orders.Rounds < MaxRounds && _random.Prob(AgainChance))
            return;

        orders.Rounds = 0;
        Pause(orders, FinishPause);
        if (HasComp<LodgerComponent>(uid))
            return;

        visitor.NextGlobalWander = _timing.CurTime;
        visitor.NextDestination = _timing.CurTime;
    }

    private void LeaveTable(EntityUid uid, StationVisitorOrdersComponent orders)
    {
        orders.Dining = false;
        orders.Settled = false;
        orders.Monitor = null;
        orders.Place = null;
        orders.Seat = null;
        orders.Stroll = null;
        orders.StrollUntil = TimeSpan.Zero;
        orders.Glasses.Clear();
        orders.Plates.Clear();

        // The seat was the visitor's own choice, so it gets up by itself when nothing else keeps it there.
        if (TryComp<StationVisitorComponent>(uid, out var visitor) && visitor.SitUntil > _timing.CurTime)
            visitor.SitUntil = _timing.CurTime;
    }

    private void Pause(StationVisitorOrdersComponent orders, TimeSpan time)
    {
        var until = _timing.CurTime + time;
        if (orders.NextOrder < until)
            orders.NextOrder = until;
    }

    private static List<VisitorOrder> TakeOpen(StationVisitorOrdersComponent orders)
    {
        var open = new List<VisitorOrder>(orders.Open);
        orders.Open.Clear();
        orders.Delivered = false;
        return open;
    }

    private static StationVisitorBeaconPurpose Purpose(bool drink)
    {
        return drink ? StationVisitorBeaconPurpose.Bar : StationVisitorBeaconPurpose.Cafeteria;
    }

    private bool HasList(EntityUid station, bool drink)
    {
        var query = EntityQueryEnumerator<VisitorOrderListComponent>();
        while (query.MoveNext(out var uid, out var list))
        {
            if (list.Drinks == drink && _stations.GetOwningStation(uid) == station)
                return true;
        }

        return false;
    }

    private void OnListOpened(Entity<VisitorOrderListComponent> ent, ref BoundUIOpenedEvent args)
    {
        SendState(ent, ent.Comp);
    }

    private void OnPrint(Entity<VisitorOrderListComponent> ent, ref VisitorOrderPrintMessage args)
    {
        var id = args.Id;
        if (_timing.CurTime < ent.Comp.NextPrint || ListOrders(ent, ent.Comp).Find(entry => entry.Order.Id == id).Order is not { } order)
            return;

        ent.Comp.NextPrint = _timing.CurTime + PrintCooldown;
        var paper = SpawnAtPosition(Paper, Transform(ent).Coordinates);
        _meta.SetEntityName(paper, Loc.GetString("visitor-order-recipe-name", ("item", order.Name)));
        _paper.SetContent(paper, RecipeText(order));
        _hands.PickupOrDrop(args.Actor, paper);
        _audio.PlayPvs(PrintSound, ent);
        SendState(ent, ent.Comp);
    }

    private List<(EntityUid Customer, VisitorOrder Order)> ListOrders(EntityUid monitor, VisitorOrderListComponent list)
    {
        var found = new List<(EntityUid Customer, VisitorOrder Order)>();
        if (_stations.GetOwningStation(monitor) is not { } station)
            return found;

        var query = EntityQueryEnumerator<StationVisitorOrdersComponent>();
        while (query.MoveNext(out var customer, out var orders))
        {
            foreach (var order in orders.Open)
            {
                if (order.Drink == list.Drinks && order.Station == station)
                    found.Add((customer, order));
            }
        }

        found.Sort((left, right) => left.Order.Id.CompareTo(right.Order.Id));
        return found;
    }

    private int TotalPrice(EntityUid monitor, VisitorOrderListComponent list)
    {
        var total = 0;
        foreach (var (customer, _) in ListOrders(monitor, list))
            total += _visitors.OrderPrice(customer);

        return total;
    }

    private void SendState(EntityUid monitor, VisitorOrderListComponent list)
    {
        var entries = new List<VisitorOrderEntry>();
        foreach (var (customer, order) in ListOrders(monitor, list))
            entries.Add(new VisitorOrderEntry(order.Id, order.Name, Name(customer), _visitors.OrderPrice(customer), order.Expires));

        list.ShownPrice = TotalPrice(monitor, list);
        _ui.SetUiState(monitor, VisitorOrderUiKey.Key, new VisitorOrderBuiState(list.Drinks, entries, list.NextPrint));
    }

    private void Refresh(List<VisitorOrder> closed)
    {
        foreach (var order in closed)
            Refresh(order.Station, order.Drink);
    }

    private void Refresh(EntityUid station, bool drink)
    {
        var query = EntityQueryEnumerator<VisitorOrderListComponent>();
        while (query.MoveNext(out var uid, out var list))
        {
            if (list.Drinks == drink && _ui.IsUiOpen(uid, VisitorOrderUiKey.Key) && _stations.GetOwningStation(uid) == station)
                SendState(uid, list);
        }
    }
}

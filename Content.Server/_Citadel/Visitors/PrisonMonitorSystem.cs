using System.Linq;
using Content.Server._Citadel.NPC;
using Content.Server.Radio.EntitySystems;
using Content.Server.Stack;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Radio;
using Content.Shared.Station;
using Content.Shared.Tools.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Screens that watch a cell or the permanent brig: who is inside, what shape the walls are in, and the money for the keep.
/// </summary>
public sealed partial class PrisonMonitorSystem : EntitySystem
{
    private static readonly TimeSpan CheckTime = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PayTime = TimeSpan.FromMinutes(5);
    private static readonly ProtoId<RadioChannelPrototype> AlarmChannel = "Security";

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly LodgerMonitorSystem _lodgers = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly RadioSystem _radio = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly SharedToolSystem _tools = default!;
    [Dependency] private readonly StackSystem _stacks = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    private readonly Dictionary<EntityUid, EntityUid> _picked = new();
    private readonly Dictionary<EntityUid, PrisonZone> _zones = new();
    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<PrisonMonitorComponent, InteractUsingEvent>(OnInteract);
        SubscribeLocalEvent<PrisonMonitorComponent, ComponentShutdown>(OnShutdown);
        Subs.BuiEvents<PrisonMonitorComponent>(PrisonMonitorUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnOpened);
            subs.Event<PrisonMonitorWithdrawMessage>(OnWithdraw);
            subs.Event<PrisonMonitorRescanMessage>(OnRescan);
        });
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + CheckTime;
        var monitors = new List<Entity<PrisonMonitorComponent>>();
        var query = EntityQueryEnumerator<PrisonMonitorComponent>();
        while (query.MoveNext(out var uid, out var monitor))
        {
            monitors.Add((uid, monitor));
        }

        foreach (var ent in monitors)
        {
            Check(ent);
        }

        _prison.TakeIn(_zones);
        foreach (var ent in monitors)
        {
            Earn(ent);
            UpdateUi(ent);
        }
    }

    public bool TryGetZone(EntityUid monitor, out PrisonZone zone)
    {
        return _zones.TryGetValue(monitor, out zone!);
    }

    /// <summary>
    /// Tells the security channel, in the name of the screen.
    /// </summary>
    public void Alarm(EntityUid monitor, string message)
    {
        if (!TerminatingOrDeleted(monitor))
            _radio.SendRadioMessage(monitor, message, AlarmChannel, monitor);
    }

    /// <summary>
    /// Called by the beacon, because only one system may listen to the tool used on it.
    /// </summary>
    public void PickBeacon(EntityUid user, EntityUid beacon)
    {
        _picked[user] = beacon;
        _popup.PopupEntity(Loc.GetString("prison-monitor-beacon-ready"), beacon, user);
    }

    private void OnInteract(Entity<PrisonMonitorComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !_tools.HasQuality(args.Used, SharedToolSystem.PulseQuality))
            return;

        args.Handled = true;
        if (!_picked.Remove(args.User, out var beacon) || !Exists(beacon))
        {
            _popup.PopupEntity(Loc.GetString("prison-monitor-pick-beacon"), ent, args.User);
            return;
        }

        ent.Comp.Beacon = beacon;
        _zones.Remove(ent);
        Check(ent);
        UpdateUi(ent);
        _popup.PopupEntity(Loc.GetString("prison-monitor-linked"), ent, args.User);
    }

    private void OnShutdown(Entity<PrisonMonitorComponent> ent, ref ComponentShutdown args)
    {
        _zones.Remove(ent);
    }

    private void OnOpened(Entity<PrisonMonitorComponent> ent, ref BoundUIOpenedEvent args)
    {
        UpdateUi(ent);
    }

    private void OnRescan(Entity<PrisonMonitorComponent> ent, ref PrisonMonitorRescanMessage args)
    {
        if (!IsAllowed(ent, args.Actor))
            return;

        _zones.Remove(ent);
        Check(ent);
        UpdateUi(ent);
    }

    private void OnWithdraw(Entity<PrisonMonitorComponent> ent, ref PrisonMonitorWithdrawMessage args)
    {
        if (!IsAllowed(ent, args.Actor))
            return;

        var sum = (int) ent.Comp.Money;
        if (sum <= 0)
            return;

        ent.Comp.Money -= sum;
        _hands.PickupOrDrop(args.Actor, _stacks.SpawnAtPosition(sum, "Credit", Transform(args.Actor).Coordinates));
        if (_stations.GetOwningStation(ent) is { } station)
            _visitors.GetRecord(station).TotalPaid += sum;
        _debug.LogAction(ent, "prison-pay", args.Actor, $"sum={sum}");
        UpdateUi(ent);
    }

    private bool IsAllowed(EntityUid monitor, EntityUid user)
    {
        if (_access.IsAllowed(user, monitor))
            return true;

        _popup.PopupEntity(Loc.GetString("prison-monitor-denied"), monitor, user);
        return false;
    }

    /// <summary>
    /// Only the permanent brig is paid for. Nobody pays for the dead or for those on the run.
    /// </summary>
    private void Earn(Entity<PrisonMonitorComponent> ent)
    {
        if (_zones.TryGetValue(ent, out var zone) && zone.Perma)
            ent.Comp.Money += Income(ent) * (float) (CheckTime / PayTime);
    }

    private float Income(EntityUid monitor)
    {
        if (_stations.GetOwningStation(monitor) is not { } station)
            return 0f;

        var popularity = _visitors.GetRecord(station).Popularity;
        return _prison.Prisoners(monitor)
            .Where(prisoner => !prisoner.Comp.Fugitive && prisoner.Comp.OutsideSince == null && !_mobState.IsDead(prisoner))
            .Sum(prisoner => StationVisitorEconomy.PrisonPay(popularity, _persona.Mood(prisoner)));
    }

    private void UpdateUi(Entity<PrisonMonitorComponent> ent)
    {
        if (!_ui.IsUiOpen(ent.Owner, PrisonMonitorUiKey.Key))
            return;

        var state = new PrisonMonitorBuiState
        {
            Beacon = _lodgers.BeaconText(ent.Comp.Beacon),
            Money = (int) ent.Comp.Money,
        };
        if (_zones.TryGetValue(ent, out var zone))
        {
            state.Perma = zone.Perma;
            state.TileCount = zone.Tiles.Count;
            state.BedCount = zone.Beds;
            state.Status = Loc.GetString(zone.Perma ? "prison-monitor-perma" : "prison-monitor-cell");
            state.Income = zone.Perma ? (int) Income(ent) : 0;
            if (zone.Breach)
                state.Alarm = Loc.GetString("prison-monitor-breach");
            else if (zone.Hazard)
                state.Alarm = Loc.GetString("prison-monitor-hazard");
        }
        else
        {
            state.Status = Loc.GetString(_faults.GetValueOrDefault(ent, "prison-monitor-unlinked"));
        }

        foreach (var prisoner in _prison.Prisoners(ent).OrderBy(prisoner => prisoner.Comp.Since))
        {
            state.Prisoners.Add(Describe(prisoner));
        }

        _ui.SetUiState(ent.Owner, PrisonMonitorUiKey.Key, state);
    }

    private PrisonMonitorEntry Describe(Entity<PrisonerComponent> prisoner)
    {
        var term = _prison.TermText(prisoner);
        var entry = new PrisonMonitorEntry
        {
            Prisoner = GetNetEntity(prisoner),
            Name = Name(prisoner),
            Note = term,
            Trouble = prisoner.Comp.Fugitive || prisoner.Comp.ServedAt != null || _mobState.IsIncapacitated(prisoner),
        };
        entry.Lines.Add(term);
        if (_prison.CrimeText(prisoner) is { Length: > 0 } crime)
            entry.Lines.Add(Loc.GetString("prison-monitor-crime", ("crime", crime)));
        entry.Lines.Add(_lodgers.HealthText(prisoner));
        entry.Lines.Add(_lodgers.HungerText(prisoner));
        entry.Lines.Add(_lodgers.LustText(prisoner));
        entry.Lines.Add(Loc.GetString("lodger-monitor-mood", ("mood", Loc.GetString($"station-visitor-mood-{_persona.Level(prisoner).ToString().ToLowerInvariant()}"))));
        return entry;
    }
}

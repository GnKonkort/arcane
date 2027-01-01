using System.Linq;
using Content.Server._Citadel.NPC;
using Content.Server._Citadel.Visitors;
using Content.Server.Administration.Logs;
using Content.Server.Cargo.Systems;
using Content.Server.Chat.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Server.Spawners.Components;
using Content.Shared._Citadel.Calls;
using Content.Shared.Cargo.Components;
using Content.Shared.Database;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.Mech.Components;
using Content.Shared.Physics;
using Content.Shared.Mobs.Systems;
using Content.Shared.Pinpointer;
using Content.Shared.Station;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Calls;

/// <summary>
/// Hires teams for station money. Each comes out of a teleport near the arrivals beacon and goes the same way when its time is up.
/// </summary>
public sealed class StationCallSystem : EntitySystem
{
    private const string ArrivalsBeacon = "station-beacon-arrivals";
    private const string EvacBeacon = "station-beacon-evac";
    private const int ArrivalSpread = 2;

    // The same flash that takes a dead Blueshield officer away, without the core it leaves behind.
    private static readonly EntProtoId Flash = "BluespaceLifeline";
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.25);
    private static readonly TimeSpan FlashTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ArrivalPause = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan GatherTime = TimeSpan.FromSeconds(12);

    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly CargoSystem _cargo = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcInternalsSystem _internals = default!;
    [Dependency] private readonly NpcMechSystem _mechs = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly NpcSquadSystem _squads = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    private TimeSpan _nextCheck;

    public StationCallsState? GetState(EntityUid station)
    {
        if (!TryComp<StationBankAccountComponent>(station, out var bank))
            return null;

        var active = new List<StationCallInfo>();
        if (TryComp<StationCallsComponent>(station, out var calls))
        {
            foreach (var call in calls.Calls)
            {
                var able = call.Members.Count(member => IsEmployed(member) && _mobState.IsAlive(member));
                active.Add(new StationCallInfo(call.Id, call.Until, able, call.Total, call.Arriving.Count));
            }
        }

        return new StationCallsState(bank.Accounts.ToDictionary(pair => pair.Key.Id, pair => pair.Value), active);
    }

    /// <summary>
    /// Takes the money and sends the team. The answer is for the one who pressed the button.
    /// </summary>
    public string Call(EntityUid station, EntityUid console, EntityUid user, string id, string account)
    {
        if (!_proto.TryIndex<StationCallPrototype>(id, out var call))
            return Loc.GetString("station-calls-failed");

        var calls = EnsureComp<StationCallsComponent>(station);
        if (!_cargo.TryGetAccount(station, account, out var balance))
            return Loc.GetString("station-calls-failed");

        if (balance < call.Price)
            return Loc.GetString("station-calls-poor");

        if (!TryFindArrival(station, out var place))
            return Loc.GetString("station-calls-no-place");

        if (!_cargo.TryAdjustBankAccount(station, account, -call.Price))
            return Loc.GetString("station-calls-failed");

        var sent = new StationCall { Id = call.ID, Until = _timing.CurTime + call.Duration, Place = place, NextArrival = _timing.CurTime + TimeSpan.FromSeconds(3) };
        for (var i = 0; i < call.Squad.Count + (call.Work?.Count ?? 0); i++)
        {
            sent.Arriving.Enqueue(i);
        }

        sent.Total = sent.Arriving.Count;

        calls.Calls.Add(sent);
        _adminLog.Add(LogType.Action, LogImpact.High, $"{ToPrettyString(user):player} called {call.ID} for {call.Price} from the account {account} with {ToPrettyString(console)}");
        _debug.LogAction(user, "station-call", console, $"{call.ID} price={call.Price} account={account}");
        _chat.DispatchStationAnnouncement(
            console,
            Loc.GetString("station-calls-announce", ("call", Loc.GetString(call.Name)), ("minutes", (int) call.Duration.TotalMinutes)),
            Loc.GetString("station-calls-sender"),
            colorOverride: Color.Gold);
        return Loc.GetString("station-calls-sent");
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + CheckInterval;
        var stations = new List<Entity<StationCallsComponent>>();
        var query = EntityQueryEnumerator<StationCallsComponent>();
        while (query.MoveNext(out var uid, out var calls))
        {
            if (calls.Calls.Count > 0)
                stations.Add((uid, calls));
        }

        foreach (var station in stations)
        {
            for (var i = station.Comp.Calls.Count - 1; i >= 0; i--)
            {
                var call = station.Comp.Calls[i];
                if (_timing.CurTime >= call.Until)
                {
                    SendHome(station, call);
                    station.Comp.Calls.RemoveAt(i);
                    continue;
                }

                if (call.Arriving.Count > 0 && _timing.CurTime >= call.NextArrival)
                    LetIn(station, call);
            }
        }
    }

    /// <summary>
    /// First the flash, and then somebody steps out of it.
    /// </summary>
    private void LetIn(EntityUid station, StationCall call)
    {
        if (!call.Place.IsValid(EntityManager) && !TryFindArrival(station, out call.Place))
            return;

        if (call.Opened is not { } spot)
        {
            call.Opened = PickSpot(call.Place);
            Spawn(Flash, call.Opened.Value);
            call.NextArrival = _timing.CurTime + FlashTime;
            return;
        }

        call.Opened = null;
        call.NextArrival = _timing.CurTime + ArrivalPause;
        var index = call.Arriving.Dequeue();
        if (!_proto.TryIndex(call.Id, out var proto))
            return;

        if (index < proto.Squad.Count)
            AddFighter(call, SpawnAtPosition(proto.Squad[index], spot));
        else if (proto.Work is { } work && _visitors.SpawnWorker(spot, station, work) is { } worker)
            call.Members.Add(worker);
    }

    private void AddFighter(StationCall call, EntityUid fighter)
    {
        _npc.SetBlackboard(fighter, NPCBlackboard.NavInteract, true);
        call.Members.Add(fighter);
        if (HasComp<NpcMechComponent>(fighter))
        {
            if (_mechs.Crew(fighter) is { } pilot)
            {
                _npc.SetBlackboard(pilot, NPCBlackboard.NavInteract, true);
                call.Members.Add(pilot);
            }
        }
        else
        {
            _internals.GiveTank(fighter);
        }

        var squad = call.Members.Select(member => CompOrNull<NpcSquadMemberComponent>(member)?.Squad).FirstOrDefault(squad => squad is { Raid: true });
        if (squad == null)
            squad = _squads.CreateRaid(fighter);
        else
            _squads.AddMember(squad, fighter);

        squad.NextRaidMove = _timing.CurTime + GatherTime;
    }

    private bool IsEmployed(EntityUid member)
    {
        return !TerminatingOrDeleted(member) && (HasComp<NpcSquadMemberComponent>(member) || HasComp<CallWorkerComponent>(member));
    }

    /// <summary>
    /// The living and the dead go home together. Only those who have lost their job stay and leave on their own.
    /// </summary>
    private void SendHome(EntityUid station, StationCall call)
    {
        foreach (var member in call.Members)
        {
            if (!IsEmployed(member))
                continue;

            _visitors.DismissWorker(member);
            var place = _transform.GetMoverCoordinates(member);
            if (place.IsValid(EntityManager) && !HasComp<MechPilotComponent>(member))
                Spawn(Flash, place);
            QueueDel(member);
        }

        _debug.LogAction(station, "station-call-over", extra: call.Id);
    }

    private bool TryFindArrival(EntityUid station, out EntityCoordinates place)
    {
        place = default;
        EntityCoordinates? evac = null;
        var beacons = EntityQueryEnumerator<NavMapBeaconComponent, TransformComponent>();
        while (beacons.MoveNext(out var uid, out var beacon, out var xform))
        {
            if (!beacon.Enabled || _stations.GetOwningStation(uid, xform) != station)
                continue;

            if (beacon.DefaultText?.Id == ArrivalsBeacon)
            {
                place = xform.Coordinates;
                return true;
            }

            if (beacon.DefaultText?.Id == EvacBeacon)
                evac = xform.Coordinates;
        }

        if (evac is { } other)
        {
            place = other;
            return true;
        }

        // A map without beacons still has a place where late crew appears.
        var points = new List<EntityCoordinates>();
        var spawns = EntityQueryEnumerator<SpawnPointComponent, TransformComponent>();
        while (spawns.MoveNext(out var uid, out var point, out var xform))
        {
            if (point.SpawnType == SpawnPointType.LateJoin && _stations.GetOwningStation(uid, xform) == station)
                points.Add(xform.Coordinates);
        }

        if (points.Count == 0)
            return false;

        place = _random.Pick(points);
        return true;
    }

    private EntityCoordinates PickSpot(EntityCoordinates center)
    {
        if (_transform.GetGrid(center) is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return center;

        var middle = _maps.LocalToTile(gridUid, grid, center);
        var options = new List<EntityCoordinates>();
        for (var x = -ArrivalSpread; x <= ArrivalSpread; x++)
        {
            for (var y = -ArrivalSpread; y <= ArrivalSpread; y++)
            {
                var tile = middle + new Vector2i(x, y);
                if (!_maps.TryGetTileRef(gridUid, grid, tile, out var tileRef)
                    || tileRef.Tile.IsEmpty
                    || _turf.IsTileBlocked(gridUid, tile, CollisionGroup.MobMask, grid))
                    continue;

                // Not behind a wall: the way from the beacon has to be free.
                var spot = _maps.GridTileToLocal(gridUid, grid, tile);
                if (IsOpenBetween((gridUid, grid), middle, tile))
                    options.Add(spot);
            }
        }

        return options.Count == 0 ? center : _random.Pick(options);
    }

    private bool IsOpenBetween(Entity<MapGridComponent> grid, Vector2i from, Vector2i to)
    {
        for (var step = 1; step <= ArrivalSpread; step++)
        {
            var tile = from + new Vector2i((to.X - from.X) * step / ArrivalSpread, (to.Y - from.Y) * step / ArrivalSpread);
            if (_turf.IsTileBlocked(grid, tile, CollisionGroup.Impassable, grid.Comp))
                return false;
        }

        return true;
    }
}

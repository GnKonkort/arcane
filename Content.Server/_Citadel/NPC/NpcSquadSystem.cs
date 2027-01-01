using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Content.Shared.NPC.Systems;
using Content.Shared.Pinpointer;
using Content.Shared.Prying.Components;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Forms squads and gives them one order. The order only names a place: HTN and steering do the walking and shooting,
/// and factions still decide who is an enemy.
/// </summary>
public sealed class NpcSquadSystem : EntitySystem
{
    private const int MaxMembers = 6;

    /// <summary>
    /// A raid moves from one station beacon to another within these distances.
    /// </summary>
    private const float RaidNear = 8f;
    private const float RaidFar = 30f;
    private const float RaidCloseRange = 3f;
    private const float RaidLeaveFactor = 2f;
    private const int RaidMemory = 5;

    /// <summary>
    /// The march to a goal: length of one walk, when the squad counts as arrived, and how far it lets an enemy lure it away.
    /// </summary>
    private const float MarchStop = 10f;
    private const float GoalRange = 2.2f;
    private const int WalksToBreach = 2;
    private const int WalksToGiveUp = 5;
    private const int GoalRadius = 1;
    private const float GuardRange = 12f;
    private const float StragglerRange = 10f;
    private const float StragglerShare = 0.6f;

    private const float FollowCloseRange = 2.5f;
    private const float AttackCloseRange = 2f;

    /// <summary>
    /// A squad mate this close to a line of fire blocks it.
    /// </summary>
    private const float ShotClearance = 0.6f;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.5);
    private static readonly TimeSpan MovePause = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long the squad searches after it lost sight of the enemy.
    /// </summary>
    private static readonly TimeSpan SearchTime = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan RaidMoveTime = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RaidStay = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan MarchTime = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan MarchRetry = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan StragglerTime = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan RaidRetry = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Outlasts the pause between checks, so guns stay out during the whole attack.
    /// </summary>
    private static readonly TimeSpan AlertTime = TimeSpan.FromSeconds(2);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly PathfindingSystem _paths = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private readonly List<NpcSquad> _squads = new();
    private TimeSpan _nextCheck;

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + CheckInterval;
        FormSquads();
        for (var i = _squads.Count - 1; i >= 0; i--)
        {
            var squad = _squads[i];
            RemoveLostMembers(squad);
            if (squad.Members.Count < (squad.Raid ? 1 : 2))
            {
                Disband(squad);
                _squads.RemoveAt(i);
                continue;
            }

            UpdateOrder(squad);
            if (squad.Raid && squad.Order == NpcSquadOrder.Follow)
                UpdateRaid(squad);
        }
    }

    /// <summary>
    /// Forms a squad that roams the station. It exists as long as one member is left.
    /// </summary>
    public NpcSquad CreateRaid(EntityUid leader)
    {
        var squad = new NpcSquad { Raid = true };
        _squads.Add(squad);
        AddMember(squad, leader);
        return squad;
    }

    /// <summary>
    /// Puts an NPC into a squad, whatever its size. It leaves the one it was in.
    /// </summary>
    public void AddMember(NpcSquad squad, EntityUid npc)
    {
        var member = EnsureComp<NpcSquadMemberComponent>(npc);
        if (member.Squad == squad)
            return;

        if (member.Squad is { } old)
        {
            old.Members.Remove(npc);
            Leave(npc, old);
        }

        // The squad may have fallen apart while the rest of it was still on the way.
        if (!_squads.Contains(squad))
            _squads.Add(squad);

        Join((npc, member), squad);
    }

    /// <summary>
    /// The place the current order sends this NPC to. False when it has no such order or cannot follow it now.
    /// </summary>
    public bool TryGetDestination(EntityUid npc, NpcSquadOrder order, out EntityCoordinates spot, out float range)
    {
        spot = default;
        range = 0f;
        if (!TryGetSquad(npc, out var member, out var squad) ||
            squad.Order != order ||
            _timing.CurTime < member.NextMove)
            return false;

        if (order == NpcSquadOrder.Attack)
        {
            // A badly hurt member backs away instead.
            if (TryComp<NpcTacticsComponent>(npc, out var tactics) && _timing.CurTime < tactics.RetreatUntil)
                return false;

            if (IsLure(squad))
                return false;

            spot = squad.TargetSpot;
            range = AttackCloseRange;
        }
        else
        {
            if (squad.Leader == npc)
            {
                if (squad.RaidSpot is not { } raid)
                    return false;

                spot = raid;
                range = squad.RaidRange;
            }
            else
            {
                spot = new EntityCoordinates(squad.Leader, Vector2.Zero);
                range = FollowCloseRange;
            }
        }

        return spot.IsValid(EntityManager);
    }

    /// <summary>
    /// True when the NPC is far enough from the place it was ordered to that it should start walking.
    /// </summary>
    public bool ShouldMove(EntityUid npc, NpcSquadOrder order)
    {
        if (!TryGetDestination(npc, order, out var spot, out var range))
            return false;

        if (order == NpcSquadOrder.Follow && !IsLeader(npc))
            range = Comp<NpcSquadMemberComponent>(npc).FollowRange;

        return !_transform.InRange(Transform(npc).Coordinates, spot, range);
    }

    public IEnumerable<EntityUid> GetMates(EntityUid npc)
    {
        return TryGetSquad(npc, out _, out var squad) ? squad.Members.Where(mate => mate != npc) : [];
    }

    public bool IsAttacking(EntityUid npc)
    {
        return TryGetSquad(npc, out _, out var squad) && squad.Order == NpcSquadOrder.Attack;
    }

    public void PauseMoving(EntityUid npc)
    {
        if (!TryComp<NpcSquadMemberComponent>(npc, out var member))
            return;

        // The leader of a raid simply goes somewhere else.
        if (member.Squad is { Raid: true, Order: NpcSquadOrder.Follow } squad && squad.Leader == npc)
        {
            squad.RaidSpot = null;
            squad.Route.Clear();
            squad.FailedWalks++;
            squad.NextRaidMove = _timing.CurTime + RaidRetry;
            _debug.LogAction(npc, "squad-raid-no-path", extra: $"at={Transform(npc).Coordinates.Position} failed={squad.FailedWalks}");
            return;
        }

        member.NextMove = _timing.CurTime + MovePause;
        _debug.LogAction(npc, "squad-no-path");
    }

    /// <summary>
    /// True when a squad mate stands between the NPC and its target.
    /// </summary>
    public bool IsMateInLine(EntityUid npc, MapCoordinates from, MapCoordinates to)
    {
        if (!TryGetSquad(npc, out _, out var squad))
            return false;

        var line = to.Position - from.Position;
        var length = line.Length();
        if (length < 0.1f)
            return false;

        var direction = line / length;
        foreach (var mate in squad.Members)
        {
            if (mate == npc || TerminatingOrDeleted(mate))
                continue;

            var place = _transform.GetMapCoordinates(mate);
            if (place.MapId != from.MapId)
                continue;

            var offset = place.Position - from.Position;
            var along = Vector2.Dot(offset, direction);
            if (along > 0f && along < length && (offset - direction * along).Length() < ShotClearance)
                return true;
        }

        return false;
    }

    private bool IsLeader(EntityUid npc)
    {
        return TryGetSquad(npc, out _, out var squad) && squad.Leader == npc;
    }

    /// <summary>
    /// True when the squad guards its goal and the enemy is too far from there. Whoever sees the enemy still shoots.
    /// </summary>
    private bool IsLure(NpcSquad squad)
    {
        if (squad.Goal is not { } goal || TerminatingOrDeleted(goal) || TerminatingOrDeleted(squad.Leader) || !squad.TargetSpot.IsValid(EntityManager))
            return false;

        var place = Transform(goal).Coordinates;
        return _transform.InRange(Transform(squad.Leader).Coordinates, place, GuardRange) && !_transform.InRange(squad.TargetSpot, place, GuardRange);
    }

    /// <summary>
    /// Leads the squad to its goal, one short walk after another, and waits for those who fall behind.
    /// False when there is no way now, so the squad roams in the meantime.
    /// </summary>
    private bool UpdateMarch(NpcSquad squad, EntityUid goal)
    {
        // A mech cannot arm a bomb and does not fit everywhere, so somebody on foot leads.
        if (HasComp<NpcMechComponent>(squad.Leader) && squad.Members.FindIndex(npc => !HasComp<NpcMechComponent>(npc)) is > 0 and var first)
            (squad.Members[0], squad.Members[first]) = (squad.Members[first], squad.Members[0]);

        var now = _timing.CurTime;
        var leader = squad.Leader;
        var here = Transform(leader).Coordinates;
        if (_interaction.InRangeUnobstructed(leader, goal, Math.Max(GoalRange, squad.GuardRange)))
        {
            squad.FailedWalks = 0;
            squad.RaidSpot = null;
            squad.Route.Clear();
            return true;
        }

        if (squad.RaidSpot is { } spot)
        {
            var arrived = _transform.InRange(here, spot, squad.RaidRange + 0.5f);
            if (!arrived && now < squad.RaidSpotUntil)
                return true;

            squad.RaidSpot = null;
            if (arrived)
            {
                squad.FailedWalks = 0;
            }
            else
            {
                squad.Route.Clear();
                squad.FailedWalks++;
                _debug.LogAction(leader, "squad-walk-late", extra: $"at={here.Position} to={spot.Position} failed={squad.FailedWalks}");
            }
        }

        if (now < squad.NextRaidMove)
            return true;

        if (squad.Route.Count == 0 || squad.RouteLeader != leader)
        {
            if (now < squad.NextRoute)
                return !squad.Breaching;

            squad.NextRoute = now + MarchRetry;
            squad.Route.Clear();
            if (squad.FailedWalks >= WalksToGiveUp)
            {
                // Somewhere else there may be a better way.
                squad.FailedWalks = 0;
                squad.NextRoute = now + MarchRetry * 5;
                return false;
            }

            if (squad.FailedWalks >= WalksToBreach && !squad.Breaching)
                StartBreaching(squad);

            if (_paths.GetReach(leader) is not { } reach || !_paths.TryFindNear(reach, Transform(goal).Coordinates, GoalRadius, out var place, out _))
            {
                _debug.LogAction(leader, "squad-goal-no-path", goal, $"breaching={squad.Breaching}");
                if (squad.Breaching)
                {
                    squad.NextRoute = now + MarchRetry * 5;
                    return false;
                }

                StartBreaching(squad);
                return true;
            }

            foreach (var stop in _paths.GetStops(reach, place, MarchStop))
            {
                squad.Route.Enqueue(stop);
            }

            squad.RouteLeader = leader;
            _debug.LogAction(leader, "squad-march", goal, $"walks={squad.Route.Count} members={squad.Members.Count}");
        }

        var close = squad.Members.Count(npc => _transform.InRange(here, Transform(npc).Coordinates, StragglerRange));
        if (close < squad.Members.Count * StragglerShare)
        {
            squad.WaitUntil ??= now + StragglerTime;
            if (now < squad.WaitUntil)
                return true;
        }

        squad.WaitUntil = null;
        squad.RaidSpot = squad.Route.Dequeue();
        squad.RaidRange = squad.Route.Count == 0 ? 1f : 2.5f;
        squad.RaidSpotUntil = now + MarchTime;
        return true;
    }

    private void StartBreaching(NpcSquad squad)
    {
        squad.Breaching = true;
        _debug.LogAction(squad.Leader, "squad-breaching");
        foreach (var npc in squad.Members)
        {
            _npc.SetBlackboard(npc, NPCBlackboard.NavPry, true);
            _npc.SetBlackboard(npc, NPCBlackboard.NavSmash, true);
            if (HasComp<PryingComponent>(npc))
                continue;

            var prying = EnsureComp<PryingComponent>(npc);
            prying.PryPowered = true;
            prying.InstaPry = false;
            Dirty(npc, prying);
        }
    }

    private void UpdateRaid(NpcSquad squad)
    {
        if (squad.Goal is { } goal)
        {
            if (TerminatingOrDeleted(goal))
                squad.Goal = null;
            else if (UpdateMarch(squad, goal))
                return;

            squad.RaidRange = RaidCloseRange;
        }

        var now = _timing.CurTime;
        var leader = squad.Leader;
        if (squad.RaidSpot is { } spot)
        {
            if (now < squad.RaidSpotUntil && !_transform.InRange(Transform(leader).Coordinates, spot, RaidCloseRange + 1f))
                return;

            squad.RaidSpot = null;
            squad.NextRaidMove = now + RaidStay;
            return;
        }

        if (now < squad.NextRaidMove)
            return;

        squad.NextRaidMove = now + RaidRetry;
        if (!TryPickRaidBeacon(squad, leader, out var beacon))
            return;

        squad.Visited.Enqueue(beacon);
        while (squad.Visited.Count > RaidMemory)
        {
            squad.Visited.Dequeue();
        }

        squad.RaidSpot = Transform(beacon).Coordinates;
        squad.RaidSpotUntil = now + RaidMoveTime;
        _debug.LogAction(leader, "squad-raid", beacon, $"members={squad.Members.Count}");
    }

    private bool TryPickRaidBeacon(NpcSquad squad, EntityUid leader, out EntityUid beacon)
    {
        beacon = default;
        if (Transform(leader).GridUid is not { } grid)
            return false;

        var origin = _transform.GetMapCoordinates(leader);
        var options = new List<EntityUid>();
        var query = EntityQueryEnumerator<NavMapBeaconComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var info, out var xform))
        {
            if (!info.Enabled || xform.GridUid != grid || squad.Visited.Contains(uid))
                continue;

            var distance = (_transform.GetMapCoordinates(uid, xform).Position - origin.Position).Length();
            if (distance is >= RaidNear and <= RaidFar)
                options.Add(uid);
        }

        if (options.Count == 0)
        {
            squad.Visited.Clear();
            return false;
        }

        beacon = _random.Pick(options);
        return true;
    }

    private bool TryGetSquad(
        EntityUid npc,
        [NotNullWhen(true)] out NpcSquadMemberComponent? member,
        [NotNullWhen(true)] out NpcSquad? squad)
    {
        squad = null;
        if (TryComp(npc, out member))
            squad = member.Squad;

        return squad != null;
    }

    private void FormSquads()
    {
        var available = new List<Entity<NpcSquadMemberComponent>>();
        var query = EntityQueryEnumerator<NpcSquadMemberComponent, ActiveNPCComponent>();
        while (query.MoveNext(out var uid, out var member, out _))
        {
            if (member.Squad == null || member.Squad.Members.Count < MaxMembers)
                available.Add((uid, member));
        }

        foreach (var npc in available)
        {
            if (npc.Comp.Squad != null || FindMate(npc, available) is not { } mate)
                continue;

            if (mate.Comp.Squad is not { } squad)
            {
                squad = new NpcSquad();
                _squads.Add(squad);
                Join(mate, squad);
            }

            Join(npc, squad);
        }
    }

    private Entity<NpcSquadMemberComponent>? FindMate(
        Entity<NpcSquadMemberComponent> npc,
        List<Entity<NpcSquadMemberComponent>> available)
    {
        Entity<NpcSquadMemberComponent>? nearest = null;
        var origin = _transform.GetMapCoordinates(npc);
        var best = npc.Comp.JoinRange;
        foreach (var other in available)
        {
            if (other.Owner == npc.Owner || other.Comp.Squad?.Members.Count >= MaxMembers)
                continue;

            var place = _transform.GetMapCoordinates(other);
            if (place.MapId != origin.MapId)
                continue;

            var distance = (place.Position - origin.Position).Length();
            if (distance > best ||
                !_factions.IsEntityFriendly(npc.Owner, other.Owner) ||
                !_examine.InRangeUnOccluded(npc, other, npc.Comp.JoinRange))
                continue;

            best = distance;
            nearest = other;
        }

        return nearest;
    }

    private void Join(Entity<NpcSquadMemberComponent> npc, NpcSquad squad)
    {
        squad.Members.Add(npc);
        npc.Comp.Squad = squad;
        npc.Comp.NextMove = TimeSpan.Zero;
        _debug.LogAction(npc, "squad-join", squad.Leader, $"members={squad.Members.Count}");
    }

    private void RemoveLostMembers(NpcSquad squad)
    {
        var leader = squad.Leader;
        for (var i = squad.Members.Count - 1; i >= 0; i--)
        {
            var npc = squad.Members[i];
            if (BelongsTo(npc, squad))
                continue;

            squad.Members.RemoveAt(i);
            Leave(npc, squad);
        }

        if (squad.Members.Count > 1 && squad.Leader != leader)
            _debug.LogAction(squad.Leader, "squad-leader", extra: $"members={squad.Members.Count}");
    }

    private bool BelongsTo(EntityUid npc, NpcSquad squad)
    {
        // Death, a critical state, and a player in control all make an NPC inactive.
        if (TerminatingOrDeleted(npc) ||
            !HasComp<ActiveNPCComponent>(npc) ||
            !TryComp<NpcSquadMemberComponent>(npc, out var member))
            return false;

        var leader = squad.Leader;
        if (leader == npc || TerminatingOrDeleted(leader))
            return true;

        if (!_factions.IsEntityFriendly(npc, leader))
            return false;

        var place = _transform.GetMapCoordinates(npc);
        var leaderPlace = _transform.GetMapCoordinates(leader);
        return place.MapId == leaderPlace.MapId &&
               (squad.Order == NpcSquadOrder.Attack ||
                (place.Position - leaderPlace.Position).Length() <= member.LeaveRange * (squad.Raid ? RaidLeaveFactor : 1f));
    }

    private void Leave(EntityUid npc, NpcSquad squad)
    {
        if (TerminatingOrDeleted(npc) || !TryComp<NpcSquadMemberComponent>(npc, out var member) || member.Squad != squad)
            return;

        member.Squad = null;
        _debug.LogAction(npc, "squad-leave");
    }

    private void Disband(NpcSquad squad)
    {
        foreach (var npc in squad.Members)
        {
            Leave(npc, squad);
        }

        squad.Members.Clear();
    }

    private void UpdateOrder(NpcSquad squad)
    {
        var now = _timing.CurTime;
        if (TryFindEnemy(squad, out var enemy, out var spotter))
        {
            if (squad.Order != NpcSquadOrder.Attack || squad.Target != enemy)
                _debug.LogAction(spotter, "squad-attack", enemy, $"members={squad.Members.Count}");

            squad.Order = NpcSquadOrder.Attack;
            squad.Target = enemy;
            squad.TargetSpot = _transform.GetMoverCoordinates(enemy);
            squad.TargetSeen = now;
        }
        else if (squad.Order == NpcSquadOrder.Attack &&
                 (now > squad.TargetSeen + SearchTime ||
                  !squad.TargetSpot.IsValid(EntityManager) ||
                  squad.Target is not { } target ||
                  TerminatingOrDeleted(target) ||
                  !_mobState.IsAlive(target)))
        {
            squad.Order = NpcSquadOrder.Follow;
            squad.Target = null;
            _debug.LogAction(squad.Leader, "squad-follow", extra: $"members={squad.Members.Count}");
        }

        if (squad.Order != NpcSquadOrder.Attack)
            return;

        // The alert makes members draw and reload even when they do not see the enemy themselves.
        foreach (var npc in squad.Members)
        {
            var timers = EnsureComp<NpcCombatGunComponent>(npc);
            if (timers.AlertUntil < now + AlertTime)
                timers.AlertUntil = now + AlertTime;
        }
    }

    /// <summary>
    /// Finds an enemy that a member sees: the current target if possible, otherwise the one nearest to any member.
    /// </summary>
    private bool TryFindEnemy(NpcSquad squad, out EntityUid enemy, out EntityUid spotter)
    {
        enemy = default;
        spotter = default;
        var best = float.MaxValue;
        foreach (var npc in squad.Members)
        {
            if (!TryComp<HTNComponent>(npc, out var htn))
                continue;

            var range = htn.Blackboard.GetValueOrDefault<float>(htn.Blackboard.GetVisionRadiusKey(EntityManager), EntityManager);
            var origin = _transform.GetMapCoordinates(npc);
            foreach (var hostile in _factions.GetNearbyHostiles(npc, range))
            {
                var place = _transform.GetMapCoordinates(hostile);
                if (place.MapId != origin.MapId || !_mobState.IsAlive(hostile))
                    continue;

                var distance = (place.Position - origin.Position).Length();
                var current = hostile == squad.Target;
                if (distance > range ||
                    !current && distance >= best ||
                    !_examine.InRangeUnOccluded(npc, hostile, range))
                    continue;

                enemy = hostile;
                spotter = npc;
                best = distance;
                if (current)
                    return true;
            }
        }

        return best < float.MaxValue;
    }
}

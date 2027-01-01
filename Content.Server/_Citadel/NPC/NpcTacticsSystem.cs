using System.Linq;
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Chooses where a fighting NPC stands: at gun range, with a line of fire, or away from the enemy when badly hurt.
/// Steering walks there and juking moves it around the spot; the HTN plan decides when this runs.
/// </summary>
public sealed class NpcTacticsSystem : EntitySystem
{
    private const float MeleeReach = 1.8f;
    private const float PointRange = 0.5f;

    /// <summary>
    /// An NPC already in place tolerates this much more before it moves again.
    /// </summary>
    private const float HoldSlack = 0.75f;

    private const int Directions = 12;
    private const int MaxChecked = 14;
    private const CollisionGroup FireMask = CollisionGroup.Impassable | CollisionGroup.InteractImpassable;

    private static readonly float[] Steps = [2f, 3.5f, 5f];
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.3);
    private static readonly TimeSpan MoveTime = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan CorneredTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MeleeTime = TimeSpan.FromSeconds(3);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly HTNSystem _htn = default!;
    [Dependency] private readonly NPCSteeringSystem _steering = default!;
    [Dependency] private readonly NpcCombatGunSystem _guns = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcSquadSystem _squads = default!;
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<NpcPositionComponent, ActiveNPCComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var position, out _, out var xform))
        {
            if (now < position.NextCheck)
                continue;

            position.NextCheck = now + CheckInterval;
            UpdatePosition((uid, position, xform));
        }
    }

    public void StartPositioning(EntityUid npc, EntityUid target)
    {
        var position = EnsureComp<NpcPositionComponent>(npc);
        position.Target = target;
        position.NextCheck = TimeSpan.Zero;
    }

    public void StopPositioning(EntityUid npc)
    {
        RemComp<NpcPositionComponent>(npc);
        RemComp<NPCJukeComponent>(npc);
        _steering.Unregister(npc);
    }

    /// <summary>
    /// True while a badly hurt NPC backs away. Starts a retreat when health has dropped far enough.
    /// </summary>
    public bool UpdateRetreat(EntityUid npc)
    {
        var tactics = EnsureComp<NpcTacticsComponent>(npc);
        var now = _timing.CurTime;
        if (now < tactics.RetreatUntil)
            return true;

        if (tactics.RetreatHealth <= 0f || now < tactics.NextRetreat)
            return false;

        if (!TryComp<DamageableComponent>(npc, out var damage) ||
            !_thresholds.TryGetIncapPercentage(npc, damage.TotalDamage, out var hurt) ||
            hurt.Value.Float() < 1f - tactics.RetreatHealth)
            return false;

        tactics.RetreatUntil = now + tactics.RetreatTime;
        tactics.NextRetreat = now + tactics.RetreatPause;
        _debug.LogAction(npc, "tactic-retreat", extra: $"hurt={hurt.Value}");
        return true;
    }

    /// <summary>
    /// True when the enemy has the NPC pinned at arm's length.
    /// </summary>
    public bool IsCornered(EntityUid npc)
    {
        return TryComp<NpcTacticsComponent>(npc, out var tactics) && _timing.CurTime < tactics.MeleeUntil;
    }

    public bool FinishesDowned(EntityUid npc)
    {
        return TryComp<NpcTacticsComponent>(npc, out var tactics) && tactics.FinishDowned;
    }

    private void UpdatePosition(Entity<NpcPositionComponent, TransformComponent> npc)
    {
        var position = npc.Comp1;
        var target = TryComp<NPCRangedCombatComponent>(npc, out var ranged) ? ranged.Target : position.Target;
        if (TerminatingOrDeleted(target))
            return;

        var from = _transform.GetMapCoordinates(npc, npc.Comp2);
        var enemy = _transform.GetMapCoordinates(target);
        if (from.MapId != enemy.MapId)
            return;

        var tactics = EnsureComp<NpcTacticsComponent>(npc);
        var retreat = UpdateRetreat(npc);
        var (min, max) = GetRange(npc, tactics);
        var distance = (enemy.Position - from.Position).Length();
        var sees = HasLineOfFire(from, enemy, npc, target);
        var canShoot = sees && !_squads.IsMateInLine(npc, from, enemy);
        var slack = position.Moving ? 0f : HoldSlack;

        var inPlace = retreat
            ? !sees || distance >= tactics.RetreatRange
            : canShoot && distance >= min - slack && distance <= max + slack;
        if (inPlace)
        {
            Hold(npc, juke: sees);
            position.CorneredSince = null;
            return;
        }

        if (position.Moving &&
            _timing.CurTime < position.MoveUntil &&
            TryComp<NPCSteeringComponent>(npc, out var steering) &&
            steering.Status == SteeringStatus.Moving)
            return;

        if (TryFindPosition(npc, target, from, enemy, min, max, retreat, out var spot))
        {
            Walk(npc, spot, PointRange, stopOnSight: false);
            position.CorneredSince = null;
            return;
        }

        // Too far or no line of fire, and no good spot in view: follow a real path to the enemy.
        if (!retreat && (!sees || distance > max))
        {
            Walk(npc, new EntityCoordinates(target, Vector2.Zero), (min + max) / 2f, stopOnSight: !sees);
            position.CorneredSince = null;
            return;
        }

        Hold(npc, juke: true);
        if (distance > MeleeReach)
        {
            position.CorneredSince = null;
            return;
        }

        position.CorneredSince ??= _timing.CurTime;
        if (_timing.CurTime - position.CorneredSince < CorneredTime)
            return;

        tactics.MeleeUntil = _timing.CurTime + MeleeTime;
        tactics.RetreatUntil = TimeSpan.Zero;
        _debug.LogAction(npc, "tactic-cornered", target);
        RestartPlan(npc);
    }

    private (float Min, float Max) GetRange(EntityUid npc, NpcTacticsComponent tactics)
    {
        return _guns.TryGetHeldGun(npc, out var gun) && _guns.IsShotgun(gun)
            ? (tactics.ShotgunMinRange, tactics.ShotgunMaxRange)
            : (tactics.MinRange, tactics.MaxRange);
    }

    private void Hold(Entity<NpcPositionComponent, TransformComponent> npc, bool juke)
    {
        // Juking only works on a steered NPC, so it stays registered at the spot where it stopped.
        if (npc.Comp1.Moving || !HasComp<NPCSteeringComponent>(npc))
        {
            npc.Comp1.Moving = false;
            Steer(npc, npc.Comp2.Coordinates, PointRange, stopOnSight: false);
        }

        if (juke)
            EnsureComp<NPCJukeComponent>(npc).JukeType = JukeType.AdjacentTile;
        else
            RemComp<NPCJukeComponent>(npc);
    }

    private void Walk(Entity<NpcPositionComponent, TransformComponent> npc, EntityCoordinates spot, float range, bool stopOnSight)
    {
        // A juke stops seeking, so it would pull the NPC off its way.
        RemComp<NPCJukeComponent>(npc);
        npc.Comp1.Moving = true;
        npc.Comp1.MoveUntil = _timing.CurTime + MoveTime;
        Steer(npc, spot, range, stopOnSight);
    }

    private void Steer(EntityUid npc, EntityCoordinates spot, float range, bool stopOnSight)
    {
        var steering = _steering.Register(npc, spot);
        steering.Range = range;
        steering.ArriveOnLineOfSight = stopOnSight;
        steering.LineOfSightTimer = 0f;
        steering.ForceMove = false;
        steering.DirectMove = false;
        steering.FailedPathCount = 0;
        steering.Status = SteeringStatus.Moving;
    }

    private bool TryFindPosition(
        Entity<NpcPositionComponent, TransformComponent> npc,
        EntityUid target,
        MapCoordinates from,
        MapCoordinates enemy,
        float min,
        float max,
        bool retreat,
        out EntityCoordinates spot)
    {
        spot = default;
        if (npc.Comp2.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var distance = (enemy.Position - from.Position).Length();
        var toEnemy = distance > 0.1f ? (enemy.Position - from.Position) / distance : Vector2.Zero;
        var ownError = RangeError(distance, min, max);
        var ownTile = _maps.TileIndicesFor(gridUid, grid, from);
        var seen = new HashSet<Vector2i> { ownTile };
        var candidates = new List<(EntityCoordinates Spot, MapCoordinates Place, float Cost)>();

        foreach (var step in Steps)
        {
            for (var i = 0; i < Directions; i++)
            {
                var direction = Angle.FromDegrees(360.0 * i / Directions).ToVec();

                // Getting away never leads past the enemy.
                if ((retreat || distance < min) && Vector2.Dot(direction, toEnemy) > 0.3f)
                    continue;

                var tile = _maps.TileIndicesFor(gridUid, grid, new MapCoordinates(from.Position + direction * step, from.MapId));
                if (!seen.Add(tile) ||
                    !_maps.TryGetTileRef(gridUid, grid, tile, out var tileRef) ||
                    tileRef.Tile.IsEmpty ||
                    _turf.IsSpace(tileRef))
                    continue;

                var coords = _maps.GridTileToLocal(gridUid, grid, tile);
                var place = _transform.ToMapCoordinates(coords);
                var newDistance = (enemy.Position - place.Position).Length();
                if (retreat)
                {
                    if (newDistance > distance + 0.5f)
                        candidates.Add((coords, place, -newDistance));
                    continue;
                }

                // A spot outside the range is worth the walk only when it is clearly better than the current one.
                var error = RangeError(newDistance, min, max);
                if (error == 0f || error < ownError - 1f)
                    candidates.Add((coords, place, error * 10f + step));
            }
        }

        // Rays are the expensive part, so only the best few spots get them.
        var best = float.MaxValue;
        foreach (var candidate in candidates.OrderBy(c => c.Cost).Take(MaxChecked))
        {
            if (!CanWalkStraight(from, candidate.Place, npc, target))
                continue;

            var visible = HasLineOfFire(candidate.Place, enemy, npc, target);
            if (!retreat)
            {
                if (!visible || _squads.IsMateInLine(npc, candidate.Place, enemy))
                    continue;

                spot = candidate.Spot;
                return true;
            }

            // Out of sight beats a few more tiles of distance.
            var cost = candidate.Cost - (visible ? 0f : 5f);
            if (cost >= best)
                continue;

            best = cost;
            spot = candidate.Spot;
        }

        return best < float.MaxValue;
    }

    private static float RangeError(float distance, float min, float max)
    {
        return distance < min ? min - distance : Math.Max(0f, distance - max);
    }

    private bool HasLineOfFire(MapCoordinates from, MapCoordinates to, EntityUid npc, EntityUid target)
    {
        return IsClear(from, to, FireMask, npc, target);
    }

    private bool CanWalkStraight(MapCoordinates from, MapCoordinates to, EntityUid npc, EntityUid target)
    {
        return IsClear(from, to, CollisionGroup.MobMask, npc, target);
    }

    private bool IsClear(MapCoordinates from, MapCoordinates to, CollisionGroup mask, EntityUid npc, EntityUid target)
    {
        var range = (to.Position - from.Position).Length() + 0.1f;
        return _interaction.InRangeUnobstructed(from, to, range, mask, ent => ent == npc || ent == target);
    }

    /// <summary>
    /// Drops the current plan, because a running plan is replaced only by one from an earlier branch.
    /// </summary>
    private void RestartPlan(EntityUid npc)
    {
        if (!TryComp<HTNComponent>(npc, out var htn))
            return;

        if (htn.Plan != null)
        {
            _htn.ShutdownTask(htn.Plan.CurrentOperator, htn.Blackboard, HTNOperatorStatus.Failed);
            _htn.ShutdownPlan(htn);
        }

        _htn.Replan(htn);
    }
}

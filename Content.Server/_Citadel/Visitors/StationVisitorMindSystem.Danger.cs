using Content.Server._Citadel.NPC;
using Content.Server.NPC.Pathfinding;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Examine;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Running and hiding. A visitor that sees or hears violence looks for a place out of sight on real paths, runs there,
/// and stays until it has been quiet for a while. If the danger comes closer, it runs on.
/// </summary>
public sealed partial class StationVisitorMindSystem
{
    private const float ShelterReach = 45f;
    private const float ShelterMin = 5f;
    private const int ShelterTries = 50;
    private const float WalkLength = 9f;
    private const float ShotHearing = 9f;
    private const float ShotSight = 14f;
    private const float BrawlSight = 4.5f;
    private const float PanicSpread = 4.5f;

    /// <summary>
    /// A hiding visitor stays put while the danger is farther than this or out of sight.
    /// </summary>
    private const float FoundRange = 7f;
    private static readonly TimeSpan PanicCheck = TimeSpan.FromSeconds(0.6);
    private static readonly TimeSpan ShelterPause = TimeSpan.FromSeconds(3);

    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly LodgerMonitorSystem _lodgers = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movement = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly PathfindingSystem _paths = default!;
    [Dependency] private readonly StationVisitorDriveSystem _drives = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;

    /// <summary>
    /// The visitor fears for its life now: it runs or hides and does nothing else.
    /// </summary>
    public bool IsPanicking(EntityUid uid)
    {
        return TryComp<StationVisitorMindComponent>(uid, out var mind) && mind.PanicUntil > _timing.CurTime;
    }

    public bool WantsThreat(EntityUid uid)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || social.Hostile)
            return false;

        if (_timing.CurTime >= mind.NextThreatCheck)
        {
            mind.NextThreatCheck = _timing.CurTime + PanicCheck;
            if (TryNoticeDanger(uid, mind, social, out var source, out var beast))
                Panic(uid, mind, source, beast);
            else if (mind.Panicked && mind.PanicUntil <= _timing.CurTime)
                CalmDown(uid, mind);
        }

        return mind.PanicUntil > _timing.CurTime;
    }

    private void Panic(EntityUid uid, StationVisitorMindComponent mind, EntityUid source, bool beast)
    {
        var first = mind.PanicUntil <= _timing.CurTime;
        mind.Threat = source;
        mind.ThreatPlace = Transform(source).Coordinates;
        mind.ThreatSeen = _timing.CurTime;
        mind.PanicUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(25f, 45f));
        mind.LookTarget = source;
        if (!first)
            return;

        mind.Panicked = true;
        mind.Shelter = null;
        mind.NextShelter = TimeSpan.Zero;

        // Whoever talks to the visitor or keeps it busy loses it at once.
        _social.InterruptSex(uid);
        _social.EndDialogue(uid);
        _social.ReleaseHold(uid);
        if (TryComp<StationVisitorComponent>(uid, out var visitor))
        {
            visitor.FollowTarget = null;
            _visitors.StandUp((uid, visitor));
        }

        _movement.RefreshMovementSpeedModifiers(uid);
        _persona.Feel(uid, "scared", -25, 12f);
        if (_speech.Urgent(uid, beast ? "beast" : "threat", source) && (beast || CompOrNull<StationVisitorSocialComponent>(uid)?.Character == StationVisitorCharacter.Shy))
            _persona.Sound(uid, "Scream", urgent: true);
        _debug.LogAction(uid, "visitor-panic", source, $"beast={beast}");
    }

    private void CalmDown(EntityUid uid, StationVisitorMindComponent mind)
    {
        mind.Panicked = false;
        mind.Threat = null;
        mind.ThreatPlace = null;
        mind.Shelter = null;
        _movement.RefreshMovementSpeedModifiers(uid);
        _speech.SayLater(uid, "calm-down", _random.NextFloat(1f, 6f));
        _debug.LogAction(uid, "visitor-calm");
    }

    private bool TryNoticeDanger(EntityUid uid, StationVisitorMindComponent mind, StationVisitorSocialComponent social, out EntityUid source, out bool beast)
    {
        var xform = Transform(uid);

        // Somebody who attacked this visitor is remembered even when the faction says friend.
        if (mind.Threat is { } attacker && mind.AvoidUntil > _timing.CurTime && Exists(attacker))
        {
            source = attacker;
            beast = false;
            return true;
        }

        if (TryFindThreat(uid, social, xform, out source, out beast) && _examine.InRangeUnOccluded(uid, source, ShotSight))
            return true;

        beast = false;
        foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(xform.Coordinates, ShotSight))
        {
            if (mob.Owner == uid || mob.Comp.CurrentState != MobState.Alive)
                continue;

            var distance = (_transform.GetWorldPosition(mob) - _transform.GetWorldPosition(xform)).Length();
            if (_speech.IsShooting(mob))
            {
                if (distance > ShotHearing && !_examine.InRangeUnOccluded(uid, mob.Owner, ShotSight))
                    continue;

                source = mob;
                return true;
            }

            // A brawl only scares those right next to it, and some even like to watch.
            if (distance <= BrawlSight && social.Character != StationVisitorCharacter.Aggressive && _speech.IsFighting(mob) && _examine.InRangeUnOccluded(uid, mob.Owner, BrawlSight))
            {
                source = mob;
                return true;
            }
        }

        // Fear is catching: a neighbour who has just begun to run knows something.
        foreach (var other in _lookup.GetEntitiesInRange<StationVisitorMindComponent>(xform.Coordinates, PanicSpread))
        {
            if (other.Owner == uid
                || other.Comp.PanicUntil <= _timing.CurTime
                || _timing.CurTime - other.Comp.ThreatSeen > TimeSpan.FromSeconds(2)
                || other.Comp.Threat is not { } cause
                || !Exists(cause)
                || mind.PanicUntil > _timing.CurTime
                || !_examine.InRangeUnOccluded(uid, other.Owner, PanicSpread))
                continue;

            source = cause;
            return true;
        }

        source = default;
        return false;
    }

    /// <summary>
    /// Chooses a hiding place and the way to it. Stays where it is while that is still a good one.
    /// </summary>
    public bool FindThreatMove(EntityUid uid)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind)
            || !TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorDriveComponent>(uid, out var drive))
            return false;

        if (mind.Shelter is { } current && !IsFound(uid, mind) && current.IsValid(EntityManager))
        {
            if (!_transform.InRange(Transform(uid).Coordinates, current, 1.5f))
                _visitors.SetMoveTarget(uid, current);
            return true;
        }

        mind.NextShelter = _timing.CurTime + ShelterPause;
        if (TryPickShelter(uid, mind, out var shelter, out var route))
        {
            mind.Shelter = shelter;
            _visitors.SetMoveTarget(uid, shelter);
            drive.Route = route;
            _debug.LogAction(uid, "visitor-run", mind.Threat, $"walks={route.Count} to={shelter.Position}");
            return true;
        }

        // Nowhere to hide, so at least away from it.
        mind.Shelter = null;
        mind.NextDangerMove = TimeSpan.Zero;
        if (mind.ThreatPlace is not { } place || !place.IsValid(EntityManager))
            return false;

        FleeFromPlace(uid, visitor, mind, Transform(uid), place, 6f);
        return visitor.TravelTarget != null;
    }

    /// <summary>
    /// Sits in the hiding place until it is over or the danger comes too close.
    /// </summary>
    public VisitorStep ShelterStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind) || mind.PanicUntil <= _timing.CurTime)
            return VisitorStep.Done;

        if (mind.Shelter == null || _timing.CurTime >= mind.NextShelter && IsFound(uid, mind))
            return VisitorStep.Done;

        if (_timing.CurTime >= mind.NextHideGesture)
        {
            mind.NextHideGesture = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(25f, 50f));
            _persona.Gesture(uid, "hide");
        }

        return VisitorStep.Running;
    }

    private bool IsFound(EntityUid uid, StationVisitorMindComponent mind)
    {
        return mind.Threat is { } threat
            && Exists(threat)
            && _mobState.IsAlive(threat)
            && _examine.InRangeUnOccluded(uid, threat, FoundRange);
    }

    private bool TryPickShelter(EntityUid uid, StationVisitorMindComponent mind, out EntityCoordinates shelter, out List<EntityCoordinates> route)
    {
        shelter = default;
        route = new List<EntityCoordinates>();
        if (mind.ThreatPlace is not { } place || !place.IsValid(EntityManager) || _paths.GetReach(uid, ShelterReach) is not { } reach)
            return false;

        var danger = _transform.ToMapCoordinates(place);
        var here = _transform.GetMapCoordinates(uid);
        var near = (here.Position - danger.Position).Length();
        var options = new List<PathPoly>();
        foreach (var (poly, cost) in reach.Cost)
        {
            if (cost >= ShelterMin && poly.Data.IsFreeSpace)
                options.Add(poly);
        }

        if (options.Count == 0)
            return false;

        var home = _lodgers.HomeSpot(uid);
        var ranked = new List<(EntityCoordinates Spot, float Score)>();
        if (home is { } room && _paths.CanReach(reach, room))
            ranked.Add((room, ScoreShelter(room, 0f) + 15f));
        for (var i = 0; i < ShelterTries; i++)
        {
            var poly = _random.Pick(options);
            ranked.Add((poly.Coordinates, ScoreShelter(poly.Coordinates, reach.Cost[poly])));
        }

        ranked.Sort((left, right) => right.Score.CompareTo(left.Score));
        for (var i = 0; i < ranked.Count && i < 6; i++)
        {
            var stops = _paths.GetStops(reach, ranked[i].Spot, WalkLength);

            // A way that leads past the danger is worse than any place behind it.
            if (stops.Exists(stop => (_transform.ToMapCoordinates(stop).Position - danger.Position).Length() < Math.Min(near, 4f)))
                continue;

            shelter = ranked[i].Spot;
            route = stops;
            return true;
        }

        return false;

        float ScoreShelter(EntityCoordinates spot, float cost)
        {
            var map = _transform.ToMapCoordinates(spot);
            var distance = (map.Position - danger.Position).Length();
            var score = Math.Min(distance, 25f) - cost * 0.4f;
            if (distance < near)
                score -= 12f;
            if (!_examine.InRangeUnOccluded(danger, map, 30f, null))
                score += 14f;
            return score;
        }
    }
}

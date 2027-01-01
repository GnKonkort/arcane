using Content.Server._Citadel.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Shared.Buckle;
using Content.Server.NPC.Systems;
using Content.Shared._Citadel.Shower;
using Content.Shared._Citadel.Visitors;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The single place that decides what a visitor does now. HTN only runs the chosen drive: find a place, walk, act.
/// </summary>
public sealed class StationVisitorDriveSystem : EntitySystem
{
    // Enough to stop beside a machine that fills its own tile.
    public const float ArriveRange = 1.2f;

    // A corridor beacon on the way is passed, not reached, so visitors do not queue for its tile.
    public const float TransitRange = 2f;
    private const float CloseArriveRange = 0.6f;

    // The shower does not block its tile. Stop near the shower, which sits at the tile center.
    public const float ShowerArriveRange = 0.2f;
    private const float FirstBlock = 20f;
    private const float LongestBlock = 160f;
    private const float OverdueBlock = 120f;

    // A place that moved farther than this is walked to anew.
    private const float GoalShift = 1.5f;
    private const int MaxDetours = 4;
    private const int MaxPlans = 10;
    private static readonly TimeSpan PlansWindow = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan GoalCheckTime = TimeSpan.FromSeconds(1);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly HTNSystem _htn = default!;
    [Dependency] private readonly NPCSteeringSystem _steering = default!;
    [Dependency] private readonly LodgerMonitorSystem _lodgers = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly StationVisitorBeaconSystem _beacons = default!;
    [Dependency] private readonly StationVisitorDeskSystem _desks = default!;
    [Dependency] private readonly StationVisitorCorridorSystem _corridors = default!;
    [Dependency] private readonly StationVisitorMindSystem _mind = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;
    [Dependency] private readonly StationVisitorOrderSystem _orders = default!;
    [Dependency] private readonly StationVisitorPersonalitySystem _personality = default!;
    [Dependency] private readonly StationVisitorSocialSystem _social = default!;
    [Dependency] private readonly StationVisitorHygieneSystem _hygiene = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly StationVisitorTraitorSystem _traitors = default!;
    [Dependency] private readonly StationVisitorLeisureSystem _leisure = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly StationVisitorLustSystem _lust = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly StationVisitorCraftSystem _craft = default!;
    [Dependency] private readonly StationVisitorReadingSystem _reading = default!;
    [Dependency] private readonly StationVisitorTreatSystem _treats = default!;
    [Dependency] private readonly CallWorkerSystem _workers = default!;

    private DriveEntry[] _pyramid = [];
    private readonly Dictionary<VisitorDrive, DriveEntry> _entries = new();

    public override void Initialize()
    {
        // Highest need first. A higher entry interrupts a lower one unless it is patient, never the reverse.
        _pyramid =
        [
            // A revealed traitor has only its role left. Its goal is a trip like any other, and the first HTN branch fights.
            new(VisitorDrive.Traitor, _traitors.IsRevealed, _traitors.FindGoal, _traitors.GoalStep, _traitors.StopGoal, Retry: 5f),

            // Nothing matters more than staying alive, not even the flight home.
            new(VisitorDrive.Threat, _mind.WantsThreat, _mind.FindThreatMove, _mind.ShelterStep, Retry: 1f),

            // In handcuffs there is nothing left to decide. Behind bars, the way out comes first when there is a reason to take it.
            new(VisitorDrive.Custody, _prison.WantsCustody, Act: _prison.CustodyStep),
            new(VisitorDrive.Escape, _prison.WantsEscape, _prison.FindEscape, _prison.EscapeStep, _prison.StopEscape, Limit: 120f, Retry: 4f),

            // A leaving visitor does nothing else.
            new(VisitorDrive.Leave, _visitors.WantsLeave, _visitors.FindLeave, _visitors.LeaveStep, _visitors.StopLeave, Retry: 5f),

            // Safety and escape. These places are always close, so the walk is direct.
            new(VisitorDrive.Danger, _mind.WantsDanger, _mind.FindDangerMove, Retry: 2f),
            new(VisitorDrive.Disembark, _visitors.WantsDisembark, _visitors.FindDisembark, Retry: 5f),

            // Someone else is busy with the visitor, so it stays put for anything short of danger.
            new(VisitorDrive.SexWalk, _visitors.WantsSexWalk, _visitors.FindSexWalk, Retry: 1f),
            new(VisitorDrive.Hold, _visitors.WantsHold, Act: _visitors.HoldStep),
            // A hired worker has its job in place of everything below.
            new(VisitorDrive.Work, _workers.WantsWork, _workers.FindWork, _workers.WorkStep, _workers.StopWork, Retry: 3f),
            new(VisitorDrive.Flee, _personality.WantsFlee, _personality.FindFleeMove, _personality.FleeStep, Limit: 30f, Retry: 10f),
            new(VisitorDrive.WatchLeave, _social.WantsWatchLeave, _social.FindWatchLeave, _social.WatchLeaveStep, _social.StopWatchLeave, Limit: 15f),

            // Injury and medical.
            new(VisitorDrive.Wheelchair, _visitors.WantsWheelchair, _visitors.FindWheelchair, _visitors.WheelchairStep, Limit: 180f, Retry: 10f),
            new(VisitorDrive.Treatment, _beacons.WantsTreatment, _beacons.FindTreatment, _beacons.TripStep, _beacons.ClearTrip),
            new(VisitorDrive.Plasma, _mind.WantsPlasma, _mind.FindPlasmaMove, _mind.PlasmaStep, Limit: 60f),

            // Body needs. Hunger and thirst share one entry and are compared by severity inside it.
            new(VisitorDrive.Meal, _needs.WantsMeal, _needs.FindMeal, _needs.MealStep, _needs.AbandonTrip, Limit: 300f),
            new(VisitorDrive.Treat, _treats.WantsTreat, _treats.FindTreat, _treats.TreatStep, _treats.StopTreat, Limit: 120f, Retry: 5f),
            new(VisitorDrive.Rest, _needs.WantsRest, _needs.FindRest, _needs.RestStep, _needs.AbandonTrip, Limit: 120f, Patient: true),

            // Clothing and privacy.
            new(VisitorDrive.Dress, _mind.WantsDress, _mind.FindDressMove, _mind.DressStep, Limit: 60f),
            new(VisitorDrive.Clothes, _needs.WantsClothes, _needs.FindClothes, _needs.ClothesStep, _needs.AbandonTrip, Limit: 180f),

            // The reason for the visit.
            new(VisitorDrive.Arrival, _mind.WantsArrival, Act: _mind.ArrivalStep),
            new(VisitorDrive.Order, _orders.WantsWait, _orders.FindWait, _orders.WaitStep, _orders.StopWait, Retry: 10f),
            new(VisitorDrive.Escort, _mind.WantsEscort, _mind.FindEscortMove, _mind.EscortStep, Limit: 300f),
            new(VisitorDrive.Desk, _desks.WantsDesk, _desks.FindDesk, _desks.DeskStep, _desks.StopDesk, Retry: 10f),
            new(VisitorDrive.Errand, _beacons.WantsErrand, _beacons.FindErrand, _beacons.TripStep, _beacons.ClearTrip),

            // Dirt on the body or the clothes. Below injury and an open order, above company and wandering.
            new(VisitorDrive.Hygiene, _hygiene.WantsHygiene, _hygiene.FindHygiene, _hygiene.HygieneStep, _hygiene.StopHygiene, Limit: 420f),

            // Arousal that has lasted for too long.
            new(VisitorDrive.Relief, _lust.WantsRelief, _lust.FindRelief, _lust.ReliefStep, _lust.StopRelief, Limit: 150f, Retry: 30f),

            // Company.
            new(VisitorDrive.Visit, _lodgers.WantsVisit, _lodgers.FindVisitMove, _lodgers.VisitStep, _lodgers.StopVisit, Patient: true),
            new(VisitorDrive.Talk, _needs.WantsTalk, _needs.FindTalkMove, _needs.TalkStep, _needs.AbandonTrip, Limit: 45f, Patient: true),

            // Leisure.
            new(VisitorDrive.Play, _leisure.WantsPlay, _leisure.FindPlay, _leisure.PlayStep, _leisure.StopPlay, Limit: 240f, Retry: 20f, Patient: true),
            new(VisitorDrive.Reading, _reading.WantsReading, _reading.FindReading, _reading.ReadingStep, _reading.StopReading, Limit: 360f, Retry: 30f, Patient: true),
            new(VisitorDrive.Cook, _craft.WantsCook, _craft.FindCook, _craft.CookStep, _craft.StopCook, Limit: 900f, Retry: 30f, Patient: true),
            new(VisitorDrive.Garden, _craft.WantsGarden, _craft.FindGarden, _craft.GardenStep, _craft.StopGarden, Limit: 120f, Retry: 30f, Patient: true),
            new(VisitorDrive.Alcohol, _personality.WantsAlcohol, _personality.FindAlcoholMove, _personality.PendingStep, _personality.DropPending, Limit: 60f, Retry: 15f, Patient: true),
            new(VisitorDrive.Grope, _lust.WantsGrope, _lust.FindGrope, _lust.GropeStep, _lust.StopGrope, Limit: 20f, Retry: 30f),
            new(VisitorDrive.Graffiti, _personality.WantsGraffiti, Act: _personality.GraffitiStep, Retry: 15f, Patient: true),
            new(VisitorDrive.Collect, _personality.WantsCollect, _personality.FindCollectMove, _personality.PendingStep, _personality.DropPending, Limit: 60f, Retry: 15f, Patient: true),
            new(VisitorDrive.Seat, _visitors.WantsSeat, _visitors.FindSeat, _visitors.SeatStep, Limit: 120f, Retry: 15f, Patient: true),
            new(VisitorDrive.Listen, _visitors.WantsListen, _visitors.FindJukebox, _visitors.ListenStep, _visitors.StopListening, Limit: 60f, Retry: 15f, Patient: true),
            new(VisitorDrive.StepAside, _mind.WantsSecurityStep, _mind.FindSecurityStep, Limit: 15f, Patient: true),
            new(VisitorDrive.HomeLife, _lodgers.WantsHomeLife, _lodgers.FindHomeLife, _lodgers.HomeLifeStep, _lodgers.StopHomeLife, Limit: 180f, Retry: 30f, Patient: true),
            new(VisitorDrive.Room, _lodgers.WantsRoom, _lodgers.FindRoomMove, _lodgers.RoomStep, Patient: true),

            // Nothing else to do here.
            new(VisitorDrive.PrisonLife, _prison.WantsPrisonLife, _prison.FindPrisonLife, _prison.PrisonLifeStep, _prison.StopPrisonLife, Limit: 180f, Retry: 15f, Patient: true),
            new(VisitorDrive.Wander, _visitors.WantsWander, _visitors.FindWander, _visitors.WanderStep, _visitors.StopWander, Limit: 360f, Retry: 1f),
        ];

        foreach (var entry in _pyramid)
            _entries[entry.Drive] = entry;
    }

    public void Tick(EntityUid uid, StationVisitorComponent visitor)
    {
        var drive = EnsureComp<StationVisitorDriveComponent>(uid);
        // Being led somewhere does not keep anybody from running. Fear lets go of the guide.
        if (visitor.FollowTarget != null)
            _mind.WantsThreat(uid);

        if (visitor.FollowTarget != null || TryComp<StationVisitorSocialComponent>(uid, out var social) && social.Hostile)
        {
            // A visitor led somewhere can still get its order, but not one that is out for a fight.
            if (visitor.FollowTarget == null)
                _orders.Cancel(uid);
            Switch(uid, visitor, drive, VisitorDrive.None, false);
            return;
        }

        if (_timing.CurTime < drive.NextCheck)
            return;

        drive.NextCheck = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(0.35f, 0.5f));
        if (drive.Current != VisitorDrive.None
            && _entries[drive.Current].Limit > 0f
            && _timing.CurTime - drive.Since > TimeSpan.FromSeconds(_entries[drive.Current].Limit))
        {
            Drop(uid, visitor, drive, OverdueBlock);
        }

        // A failed goal is tried again. Meanwhile a traitor does not go back to the life of a guest.
        if (IsBlocked(drive, VisitorDrive.Traitor) && _traitors.IsRevealed(uid))
        {
            Switch(uid, visitor, drive, VisitorDrive.None, false);
            return;
        }

        foreach (var entry in _pyramid)
        {
            if (visitor.Leaving && entry.Drive is not (VisitorDrive.Leave or VisitorDrive.Threat or VisitorDrive.Custody or VisitorDrive.Escape))
                continue;

            if (!_prison.MayDo(uid, entry.Drive) || !_workers.MayDo(uid, entry.Drive))
                continue;

            if (IsBlocked(drive, entry.Drive))
                continue;

            if (entry.Patient && IsEngaged(drive.Current) && entry.Drive != drive.Current)
                continue;

            if (!entry.Wants(uid))
                continue;

            var next = entry.Drive == VisitorDrive.Order && WaitsInCompany(uid, drive) ? VisitorDrive.Talk : entry.Drive;
            Switch(uid, visitor, drive, next, false);
            return;
        }

        Switch(uid, visitor, drive, VisitorDrive.None, false);
    }

    public bool IsBlocked(EntityUid uid, VisitorDrive which)
    {
        return TryComp<StationVisitorDriveComponent>(uid, out var drive) && IsBlocked(drive, which);
    }

    private bool IsBlocked(StationVisitorDriveComponent drive, VisitorDrive which)
    {
        return drive.BlockedUntil.TryGetValue(which, out var until) && until > _timing.CurTime;
    }

    /// <summary>
    /// Lets a drive run again at once, because what it failed to find has turned up.
    /// </summary>
    public void Unblock(EntityUid uid, VisitorDrive which)
    {
        if (!TryComp<StationVisitorDriveComponent>(uid, out var drive))
            return;

        drive.BlockedUntil.Remove(which);
        drive.Failures.Remove(which);
    }

    /// <summary>
    /// Small talk is the one thing that fits into the wait for an order. The visitor goes back to waiting after it.
    /// </summary>
    private bool WaitsInCompany(EntityUid uid, StationVisitorDriveComponent drive)
    {
        return !IsBlocked(drive, VisitorDrive.Talk)
            && (drive.Current == VisitorDrive.Talk || _orders.IsSettled(uid))
            && _needs.WantsTalkWhileWaiting(uid);
    }

    private static bool IsEngaged(VisitorDrive drive)
    {
        return drive is not (VisitorDrive.None or VisitorDrive.Seat);
    }

    public bool IsSeated(EntityUid uid)
    {
        return _buckle.IsBuckled(uid) && !_visitors.IsInWheelchair(uid);
    }

    public bool HasDrive(EntityUid uid)
    {
        return TryComp<StationVisitorDriveComponent>(uid, out var drive) && drive.Current != VisitorDrive.None;
    }

    /// <summary>
    /// True while the visitor runs from danger. A talk window or an interaction panel does not stop it then.
    /// </summary>
    public bool IsEscaping(EntityUid uid)
    {
        return TryComp<StationVisitorDriveComponent>(uid, out var drive)
            && drive.Current is VisitorDrive.Threat or VisitorDrive.Danger or VisitorDrive.Disembark;
    }

    /// <summary>
    /// True when the visitor has nothing better to do than small talk, a guest visit, or moving into a room.
    /// </summary>
    public bool IsFree(EntityUid uid)
    {
        return TryComp<StationVisitorDriveComponent>(uid, out var drive)
            && !IsEngaged(drive.Current)
            && !_workers.IsWorker(uid)
            && TryComp<StationVisitorComponent>(uid, out var visitor)
            && !visitor.Leaving
            && visitor.FollowTarget == null
            && !_social.IsOccupied(uid);
    }

    /// <summary>
    /// True when another visitor may start small talk with this one. Waiting for an order at a table or resting on a chair is a good time for it.
    /// </summary>
    public bool CanChat(EntityUid uid)
    {
        return IsFree(uid)
            || TryComp<StationVisitorDriveComponent>(uid, out var drive)
            && (drive.Current == VisitorDrive.Order && _orders.IsSettled(uid) || drive.Current == VisitorDrive.Rest && _needs.IsResting(uid))
            && TryComp<StationVisitorComponent>(uid, out var visitor)
            && !visitor.Leaving
            && visitor.FollowTarget == null
            && !_social.IsOccupied(uid);
    }

    /// <summary>
    /// True when nothing keeps the visitor here. Small talk between visitors does not count as something to do.
    /// </summary>
    public bool CanLeavePlace(EntityUid uid)
    {
        return TryComp<StationVisitorDriveComponent>(uid, out var drive)
            && drive.Current is VisitorDrive.None or VisitorDrive.Talk or VisitorDrive.Wander
            && TryComp<StationVisitorComponent>(uid, out var visitor)
            && !visitor.Leaving
            && visitor.FollowTarget == null
            && !_social.IsHeld(uid)
            && !_orders.IsDining(uid)
            && !(TryComp<StationVisitorSocialComponent>(uid, out var social) && social.Hostile);
    }

    public VisitorStep Find(EntityUid uid)
    {
        if (!TryComp<StationVisitorDriveComponent>(uid, out var drive)
            || !TryComp<StationVisitorComponent>(uid, out var visitor)
            || drive.Current == VisitorDrive.None)
            return VisitorStep.Failed;

        if (GoesInCircles(drive))
        {
            _debug.LogAction(uid, "drive-loop", extra: $"{drive.Current}");
            var urgent = drive.Current is VisitorDrive.Threat or VisitorDrive.Leave or VisitorDrive.Danger or VisitorDrive.Disembark or VisitorDrive.Traitor or VisitorDrive.Escape;
            Drop(uid, visitor, drive, urgent ? 2f : 30f);
            return VisitorStep.Failed;
        }

        drive.Planned = drive.Current;
        drive.Goal = null;
        drive.Legs.Clear();
        ResetRoute(visitor, null);
        visitor.TravelEntity = null;
        var entry = _entries[drive.Current];
        if (entry.Find == null || entry.Find(uid))
        {
            // A prisoner gives up on everything beyond the walls. Fear and a way out do not ask.
            if (drive.Current is not (VisitorDrive.Escape or VisitorDrive.Threat)
                && visitor.TravelTarget is { } place
                && !_prison.Allows(uid, place))
            {
                drive.Route.Clear();
                Fail(uid, visitor, drive);
                return VisitorStep.Failed;
            }

            if (visitor.TravelTarget is { } goal)
                StartTrip(uid, visitor, drive, goal);
            if (drive.Current == VisitorDrive.Hygiene)
                _hygiene.ShowerDebug($"find ok {ToPrettyString(uid)} target={visitor.TravelTarget} entity={visitor.TravelEntity}");
            return VisitorStep.Done;
        }

        if (drive.Current == VisitorDrive.Hygiene)
            _hygiene.ShowerDebug($"find failed {ToPrettyString(uid)}");
        Fail(uid, visitor, drive);
        return VisitorStep.Failed;
    }

    /// <summary>
    /// A drive that ends at once while its need still stands would be planned anew every tick.
    /// </summary>
    private bool GoesInCircles(StationVisitorDriveComponent drive)
    {
        if (drive.Planned != drive.Current || _timing.CurTime - drive.PlansSince > PlansWindow)
        {
            drive.Plans = 0;
            drive.PlansSince = _timing.CurTime;
        }

        return ++drive.Plans > MaxPlans;
    }

    public VisitorStep Move(EntityUid uid)
    {
        if (!TryGetPlanned(uid, out var drive, out var visitor))
            return VisitorStep.Failed;

        // The thing is gone, so the need looks for another one.
        if (!FollowGoal(uid, visitor, drive))
        {
            _entries[drive.Current].Stop?.Invoke(uid, true);
            return VisitorStep.Failed;
        }

        if (visitor.RouteFailed)
        {
            if (drive.Current == VisitorDrive.Hygiene)
                _hygiene.ShowerDebug($"path failed {ToPrettyString(uid)} route failed, detour");
            return Detour(uid, visitor, drive);
        }

        // Without a target there is nowhere to walk, unless somebody stopped the visitor halfway.
        if (visitor.TravelTarget is not { } target)
            return drive.Legs.Count == 0 ? VisitorStep.Done : VisitorStep.Failed;

        if (!visitor.RouteReady || !Nullable.Equals(visitor.RouteChecked, target))
            return VisitorStep.Running;

        var xform = Transform(uid);
        var range = visitor.RouteTransit
            ? TransitRange
            : drive.Current is VisitorDrive.SexWalk or VisitorDrive.Room or VisitorDrive.Visit ? CloseArriveRange : ArriveRange;
        if (!visitor.RouteTransit && drive.Current == VisitorDrive.Desk)
            range = StationVisitorDeskSystem.ArriveRange;
        if (!visitor.RouteTransit
            && drive.Current == VisitorDrive.Hygiene
            && visitor.TravelEntity is { } shower
            && HasComp<ShowerComponent>(shower))
            range = ShowerArriveRange;
        if (xform.Coordinates.TryDistance(EntityManager, target, out var distance) && distance <= range)
            return Arrive(visitor, drive);

        if (!TryComp<NPCSteeringComponent>(uid, out var steering) || !steering.Coordinates.Equals(target))
        {
            _steering.Unregister(uid);
            _visitors.StandUp((uid, visitor));
            steering = _steering.Register(uid, target);
            steering.Range = range;
            steering.DirectMove = visitor.RouteDirect;
            if (drive.Current == VisitorDrive.Hygiene)
                _hygiene.ShowerDebug($"approach {ToPrettyString(uid)} dist={distance:0.00} range={range:0.00} target={target}");
            return VisitorStep.Running;
        }

        steering.Range = range;

        switch (steering.Status)
        {
            case SteeringStatus.InRange:
                return Arrive(visitor, drive);
            case SteeringStatus.NoPath:
                if (drive.Current == VisitorDrive.Hygiene)
                    _hygiene.ShowerDebug($"path failed {ToPrettyString(uid)} steering no path");
                return Detour(uid, visitor, drive);
            default:
                return VisitorStep.Running;
        }
    }

    private VisitorStep Arrive(StationVisitorComponent visitor, StationVisitorDriveComponent drive)
    {
        if (drive.Legs.Count > 1)
        {
            // A long way is not a stuck visitor, so every finished walk starts the time limit again.
            drive.Since = _timing.CurTime;
            drive.Legs.RemoveAt(0);
            ResetRoute(visitor, drive.Legs);
            return VisitorStep.Running;
        }

        drive.Legs.Clear();
        visitor.TravelTarget = null;
        return VisitorStep.Done;
    }

    /// <summary>
    /// Plans the way from where the visitor stands now. A far place is reached through corridor beacons, one walk after another.
    /// </summary>
    private void StartTrip(EntityUid uid, StationVisitorComponent visitor, StationVisitorDriveComponent drive, EntityCoordinates goal)
    {
        drive.Goal = goal;
        drive.Blocked.Clear();
        drive.Detours = 0;
        drive.NextGoalCheck = _timing.CurTime + GoalCheckTime;
        drive.Legs.Clear();
        drive.ViaCorridors = false;
        if (drive.Route.Count > 0)
        {
            foreach (var stop in drive.Route)
            {
                drive.Legs.Add(new VisitorLeg(stop));
            }

            drive.Route.Clear();
        }
        else
        {
            drive.ViaCorridors = _corridors.IsFar(uid, goal) && _corridors.TryBuildPath(uid, goal, drive.Blocked, drive.Legs);
            if (!drive.ViaCorridors)
                drive.Legs.Add(new VisitorLeg(goal));
        }

        // An escape has already accepted its target, and it must not wait for another check.
        if (!Nullable.Equals(visitor.TravelTarget, drive.Legs[0].Place))
            ResetRoute(visitor, drive.Legs);
        visitor.RouteTransit = drive.Legs.Count > 1;
    }

    private static void ResetRoute(StationVisitorComponent visitor, List<VisitorLeg>? legs)
    {
        visitor.RouteFailed = false;
        visitor.RouteReady = false;
        visitor.RouteChecked = null;
        visitor.RouteDirect = false;
        visitor.RouteTransit = legs is { Count: > 1 };
        visitor.TravelTarget = legs is { Count: > 0 } ? legs[0].Place : null;
    }

    /// <summary>
    /// Keeps the trip pointed at a thing that moves. False when the thing was taken or destroyed.
    /// </summary>
    private bool FollowGoal(EntityUid uid, StationVisitorComponent visitor, StationVisitorDriveComponent drive)
    {
        if (visitor.TravelEntity is not { } target || drive.Goal is not { } goal || drive.Legs.Count == 0 || _timing.CurTime < drive.NextGoalCheck)
            return true;

        drive.NextGoalCheck = _timing.CurTime + GoalCheckTime;
        if (TerminatingOrDeleted(target) || _containers.IsEntityOrParentInContainer(target))
            return false;

        var now = Transform(target).Coordinates;
        if (goal.IsValid(EntityManager) && now.TryDistance(EntityManager, goal, out var moved) && moved <= GoalShift)
            return true;

        if (Transform(target).MapID != Transform(uid).MapID)
            return false;

        StartTrip(uid, visitor, drive, now);
        return true;
    }

    /// <summary>
    /// A walk failed. A long one is cut into pieces, then the corridors are searched for another way, then the visitor
    /// goes straight to the place, and only after that the drive gives up.
    /// </summary>
    private VisitorStep Detour(EntityUid uid, StationVisitorComponent visitor, StationVisitorDriveComponent drive)
    {
        _steering.Unregister(uid);
        if (drive.Goal is { } goal && drive.Legs.Count > 0 && TryDetour(uid, drive, goal))
        {
            ResetRoute(visitor, drive.Legs);
            return VisitorStep.Running;
        }

        if (drive.Current == VisitorDrive.Hygiene)
            _hygiene.ShowerDebug($"path failed {ToPrettyString(uid)} detour gave up");
        Fail(uid, visitor, drive);
        return VisitorStep.Failed;
    }

    private bool TryDetour(EntityUid uid, StationVisitorDriveComponent drive, EntityCoordinates goal)
    {
        if (_corridors.TrySplit(uid, drive.Legs))
            return true;

        if (!drive.ViaCorridors)
            return false;

        var (_, from, to, _) = drive.Legs[0];
        drive.Blocked.Add((from, to));
        if (to.IsValid())
        {
            drive.Blocked.Add((EntityUid.Invalid, to));
            if (from.IsValid())
                drive.Blocked.Add((to, from));
        }

        // Every other way to a place that does not open ends at the same wall, so it is tried less.
        drive.Detours += to.IsValid() ? 1 : 2;
        if (drive.Detours <= MaxDetours && _corridors.TryBuildPath(uid, goal, drive.Blocked, drive.Legs))
        {
            Log.Debug($"visitor {ToPrettyString(uid)} takes another way for {drive.Current}");
            return true;
        }

        // Going straight only helps when a corridor was in the way and not the place itself.
        drive.ViaCorridors = false;
        drive.Legs.Clear();
        if (!to.IsValid())
            return false;

        drive.Legs.Add(new VisitorLeg(goal));
        return true;
    }

    public void StopMoving(EntityUid uid)
    {
        _steering.Unregister(uid);
    }

    public VisitorStep Act(EntityUid uid)
    {
        if (!TryGetPlanned(uid, out var drive, out var visitor))
            return VisitorStep.Failed;

        var step = _entries[drive.Current].Act?.Invoke(uid) ?? VisitorStep.Done;
        if (step == VisitorStep.Failed)
            Fail(uid, visitor, drive);
        else if (step == VisitorStep.Done)
        {
            drive.Failures.Remove(drive.Current);
            drive.NextCheck = TimeSpan.Zero;
            if (TryComp<HTNComponent>(uid, out var htn))
                _htn.Replan(htn);
        }

        return step;
    }

    private bool TryGetPlanned(EntityUid uid, out StationVisitorDriveComponent drive, out StationVisitorComponent visitor)
    {
        visitor = default!;
        return TryComp(uid, out drive!)
            && TryComp(uid, out visitor!)
            && drive.Current != VisitorDrive.None
            && drive.Current == drive.Planned;
    }

    /// <summary>
    /// Keeps a drive that just failed out of the choice for a while. Repeated failures wait longer.
    /// </summary>
    private void Fail(EntityUid uid, StationVisitorComponent visitor, StationVisitorDriveComponent drive)
    {
        var failed = drive.Current;
        var count = drive.Failures.GetValueOrDefault(failed) + 1;
        drive.Failures[failed] = count;
        var retry = _entries[failed].Retry;
        var seconds = retry > 0f ? retry : Math.Min(LongestBlock, FirstBlock * MathF.Pow(2f, Math.Min(count, 5) - 1));
        Drop(uid, visitor, drive, seconds);
    }

    private void Drop(EntityUid uid, StationVisitorComponent visitor, StationVisitorDriveComponent drive, float seconds)
    {
        Log.Debug($"visitor {ToPrettyString(uid)} dropped {drive.Current} for {seconds:0} s");
        drive.BlockedUntil[drive.Current] = _timing.CurTime + TimeSpan.FromSeconds(seconds);
        drive.NextCheck = TimeSpan.Zero;
        Switch(uid, visitor, drive, VisitorDrive.None, true);
    }

    private void Switch(EntityUid uid, StationVisitorComponent visitor, StationVisitorDriveComponent drive, VisitorDrive next, bool failed)
    {
        if (drive.Current == next)
            return;

        if (next is VisitorDrive.Threat or VisitorDrive.Danger or VisitorDrive.Flee)
            _orders.Cancel(uid);
        if (next is VisitorDrive.Threat or VisitorDrive.Danger)
            _social.InterruptSex(uid);

        var old = drive.Current;
        drive.Current = next;
        drive.Since = _timing.CurTime;
        if (old != VisitorDrive.None)
            _entries[old].Stop?.Invoke(uid, failed);

        if (next != VisitorDrive.Talk)
            _social.EndDialogue(uid);

        visitor.TravelTarget = null;
        visitor.TravelEntity = null;
        drive.Goal = null;
        drive.Legs.Clear();

        if (TryComp<HTNComponent>(uid, out var htn))
            _htn.Replan(htn);
    }

    /// <param name="Wants">True while the need stands.</param>
    /// <param name="Find">Sets the place to walk to, if any. False gives up for now.</param>
    /// <param name="Act">What to do there. Done plans the drive again while the need still stands.</param>
    /// <param name="Stop">Cleans up when the drive ends. The flag tells that it failed.</param>
    /// <param name="Limit">Longest time in seconds, zero for none.</param>
    /// <param name="Retry">Fixed pause in seconds after a failure instead of a growing one.</param>
    /// <param name="Patient">Company and leisure wait for the current business to end instead of cutting it short.</param>
    private sealed record DriveEntry(
        VisitorDrive Drive,
        Predicate<EntityUid> Wants,
        Predicate<EntityUid>? Find = null,
        Func<EntityUid, VisitorStep>? Act = null,
        Action<EntityUid, bool>? Stop = null,
        float Limit = 0f,
        float Retry = 0f,
        bool Patient = false);
}

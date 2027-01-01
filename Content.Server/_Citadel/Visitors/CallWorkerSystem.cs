using Content.Server._Citadel.NPC;
using Content.Server.NPC.Pathfinding;
using Content.Shared._Citadel.Calls;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Audio;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Pinpointer;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The job of a hired worker. It is one drive of the visitor pyramid: find something to do, walk there, do it. With nothing
/// to do nearby the worker goes to another part of the station.
/// </summary>
public sealed partial class CallWorkerSystem : EntitySystem
{
    private const float WorkReach = 2f;
    private const float SearchReach = 60f;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SkipTime = TimeSpan.FromMinutes(1);

    /// <summary>
    /// All a worker may do besides its work: save itself, answer to somebody, and leave when it has lost the job.
    /// </summary>
    private static readonly HashSet<VisitorDrive> Allowed =
    [
        VisitorDrive.Work, VisitorDrive.Threat, VisitorDrive.Danger, VisitorDrive.Custody, VisitorDrive.Hold,
        VisitorDrive.SexWalk, VisitorDrive.Leave,
    ];

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly PathfindingSystem _paths = default!;
    [Dependency] private readonly RotateToFaceSystem _rotate = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorBeaconSystem _beacons = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly StationVisitorSocialSystem _social = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;

    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<CallWorkerComponent, MobStateChangedEvent>(OnMobState);
    }

    public void Hire(EntityUid uid, StationCallRole role)
    {
        var worker = EnsureComp<CallWorkerComponent>(uid);
        worker.Role = role;
        worker.NextShout = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(8f, 20f));
        if (role == StationCallRole.Paramedic)
            EnsureComp<NpcMedicComponent>(uid);
    }

    public bool IsWorker(EntityUid uid)
    {
        return HasComp<CallWorkerComponent>(uid);
    }

    public bool MayDo(EntityUid uid, VisitorDrive drive)
    {
        return Allowed.Contains(drive) || !HasComp<CallWorkerComponent>(uid);
    }

    /// <summary>
    /// Whoever was killed has no job any more, even if somebody brings it back.
    /// </summary>
    private void OnMobState(Entity<CallWorkerComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        Finish(ent);
        _debug.LogAction(ent, "worker-killed", extra: $"{ent.Comp.Role}");
        EnsureComp<RetiredWorkerComponent>(ent);
        RemCompDeferred<CallWorkerComponent>(ent);
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + CheckInterval;
        var risen = new List<EntityUid>();
        var retired = EntityQueryEnumerator<RetiredWorkerComponent>();
        while (retired.MoveNext(out var uid, out _))
        {
            if (_mobState.IsAlive(uid))
                risen.Add(uid);
        }

        foreach (var uid in risen)
        {
            RemComp<RetiredWorkerComponent>(uid);
            _visitors.SendVisitorToCryo(uid);
        }

        var workers = EntityQueryEnumerator<CallWorkerComponent, StationVisitorComponent>();
        while (workers.MoveNext(out var uid, out var worker, out var visitor))
        {
            UpdateClient((uid, visitor), worker);
            Shout(uid, worker);
        }
    }

    public bool WantsWork(EntityUid uid)
    {
        return HasComp<CallWorkerComponent>(uid);
    }

    public bool FindWork(EntityUid uid)
    {
        if (!TryComp<CallWorkerComponent>(uid, out var worker) || _paths.GetReach(uid, SearchReach) is not { } reach)
            return false;

        worker.Until = null;
        var found = worker.Role switch
        {
            StationCallRole.Pizza or StationCallRole.Santa => FindGuest(uid, worker, reach),
            StationCallRole.Janitor or StationCallRole.Maid => FindDirt(uid, worker, reach),
            _ => FindPatientMove(uid, worker, reach),
        };
        return found || Roam(uid, worker, reach);
    }

    public VisitorStep WorkStep(EntityUid uid)
    {
        if (!TryComp<CallWorkerComponent>(uid, out var worker))
            return VisitorStep.Failed;

        return worker.Stage switch
        {
            WorkStage.Deliver => DeliverStep(uid, worker),
            WorkStage.Pick => PickStep(uid, worker),
            WorkStage.Mop => MopStep(uid, worker),
            WorkStage.Reach => ReachStep(uid, worker),
            WorkStage.Carry => CarryStep(uid, worker),
            WorkStage.Treat => TreatStep(uid, worker),
            _ => LookAroundStep(uid, worker),
        };
    }

    public void StopWork(EntityUid uid, bool failed)
    {
        if (!TryComp<CallWorkerComponent>(uid, out var worker))
            return;

        // A paramedic that failed to walk somewhere still has a patient, and the next plan picks up from there.
        if (failed && worker.Role == StationCallRole.Paramedic && worker.Target != null)
        {
            StopAid(uid);
            if (++worker.Tries < MostTries)
                return;
        }

        if (failed && worker.Target is { } target)
        {
            Skip(worker, target, SkipTime);
            _debug.LogAction(uid, "worker-failed", TerminatingOrDeleted(target) ? null : target, $"{worker.Stage}");
        }

        Finish(uid);
    }

    /// <summary>
    /// Drops the current piece of work and everything it holds.
    /// </summary>
    public void Finish(EntityUid uid)
    {
        if (!TryComp<CallWorkerComponent>(uid, out var worker))
            return;

        if (worker.Role == StationCallRole.Paramedic)
            ReleasePatient(uid, worker);

        worker.Stage = WorkStage.None;
        worker.Target = null;
        worker.Until = null;
        worker.Tries = 0;
    }

    private bool Roam(EntityUid uid, CallWorkerComponent worker, PathReach reach)
    {
        var grid = Transform(uid).GridUid;
        var places = new List<EntityUid>();
        var beacons = EntityQueryEnumerator<NavMapBeaconComponent, TransformComponent>();
        while (beacons.MoveNext(out var beacon, out var info, out var xform))
        {
            if (info.Enabled && xform.GridUid == grid && beacon != worker.LastPlace)
                places.Add(beacon);
        }

        _random.Shuffle(places);
        foreach (var place in places)
        {
            // The search has an end, so the far side of the station is reached in several walks.
            if (!IsReachable(reach, place) || _transform.InRange(uid, place, 4f))
                continue;

            worker.Stage = WorkStage.Roam;
            worker.Target = null;
            worker.LastPlace = place;
            _visitors.SetMoveTarget(uid, place);
            return true;
        }

        return false;
    }

    private VisitorStep LookAroundStep(EntityUid uid, CallWorkerComponent worker)
    {
        if (IsBusy(uid, worker, _random.NextFloat(2f, 5f)))
            return VisitorStep.Running;

        worker.Stage = WorkStage.None;
        return VisitorStep.Done;
    }

    private bool IsReachable(PathReach reach, EntityUid thing)
    {
        return _paths.TryFindNear(reach, Transform(thing).Coordinates, 1, out _, out _);
    }

    private bool IsSkipped(CallWorkerComponent worker, EntityUid target)
    {
        return worker.Skipped.TryGetValue(target, out var until) && _timing.CurTime < until;
    }

    private void Skip(CallWorkerComponent worker, EntityUid target, TimeSpan time)
    {
        worker.Skipped[target] = _timing.CurTime + time;
    }

    /// <summary>
    /// Two of a team do not go to the same thing.
    /// </summary>
    private bool IsTaken(EntityUid uid, EntityUid target)
    {
        var query = EntityQueryEnumerator<CallWorkerComponent>();
        while (query.MoveNext(out var other, out var worker))
        {
            if (other != uid && worker.Target == target)
                return true;
        }

        return false;
    }

    /// <summary>
    /// A moment of work, with a gesture at its start.
    /// </summary>
    private bool IsBusy(EntityUid uid, CallWorkerComponent worker, float seconds, string? gesture = null)
    {
        if (worker.Until is { } until)
        {
            if (_timing.CurTime < until)
                return true;

            worker.Until = null;
            return false;
        }

        worker.Until = _timing.CurTime + TimeSpan.FromSeconds(seconds);
        if (gesture != null)
            _persona.Gesture(uid, gesture);
        return true;
    }

    private void Face(EntityUid uid, EntityUid target)
    {
        _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(target));
    }

    /// <summary>
    /// Lets everybody around know what it is here for.
    /// </summary>
    private void Shout(EntityUid uid, CallWorkerComponent worker)
    {
        if (worker.Role is not (StationCallRole.Pizza or StationCallRole.Santa) || _timing.CurTime < worker.NextShout || !_mobState.IsAlive(uid))
            return;

        worker.NextShout = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(45f, 90f));
        if (!_social.IsHeld(uid))
            _speech.Answer(uid, worker.Role == StationCallRole.Pizza ? "work-shout-pizza" : "work-shout-santa");
    }
}

using Content.Server._Citadel.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Pathfinding;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Foldable;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.NPC.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Paramedics: find somebody dead or dying, take them to the medbay on a rollerbed, and treat them there.
/// </summary>
public sealed partial class CallWorkerSystem
{
    private const int MostTries = 3;
    private const float MedbayRange = 9f;
    private const float BedRange = 2.5f;
    private static readonly TimeSpan PatientTime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan TreatTime = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan HopelessTime = TimeSpan.FromMinutes(5);
    private static readonly EntProtoId NewBed = "EmergencyRollerBedSpawnFolded";

    [Dependency] private readonly FoldableSystem _folding = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly NpcFirstAidSystem _aid = default!;
    [Dependency] private readonly PullingSystem _pulling = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;

    private bool FindPatientMove(EntityUid uid, CallWorkerComponent worker, PathReach reach)
    {
        if (worker.Target is { } old && (TerminatingOrDeleted(old) || _containers.IsEntityOrParentInContainer(old) || _timing.CurTime >= worker.Deadline))
        {
            if (!TerminatingOrDeleted(old))
                Skip(worker, old, HopelessTime);
            Finish(uid);
        }

        if (worker.Target is not { } patient)
        {
            if (!TryFindPatient(uid, worker, reach, out patient))
                return false;

            worker.Target = patient;
            worker.Stage = WorkStage.Reach;
            worker.Tries = 0;
            worker.Deadline = _timing.CurTime + PatientTime;
            _debug.LogAction(uid, "worker-patient", patient, $"dead={_mobState.IsDead(patient)}");
        }

        // The bed got stuck behind somewhere, or somebody took it. After a few tries the patient is treated where it lies.
        if (worker.Stage == WorkStage.Carry && worker.Tries >= MostTries - 1)
            BeginTreatment(worker);
        else if (worker.Stage == WorkStage.Carry && (worker.Bed is not { } bed || _pulling.GetPulling(uid) != bed))
            worker.Stage = WorkStage.Reach;

        if (worker.Stage == WorkStage.Carry && _beacons.TryFindPlace(uid, StationVisitorBeaconPurpose.Medical, out var medbay))
        {
            _visitors.SetMoveTarget(uid, medbay);
            return true;
        }

        if (!_transform.InRange(uid, patient, 1.2f))
            _visitors.SetMoveTarget(uid, patient);
        return true;
    }

    private bool TryFindPatient(EntityUid uid, CallWorkerComponent worker, PathReach reach, out EntityUid patient)
    {
        patient = default;
        var best = float.MaxValue;
        var place = Transform(uid).Coordinates;
        var grid = Transform(uid).GridUid;
        var people = EntityQueryEnumerator<HumanoidAppearanceComponent, MobStateComponent, TransformComponent>();
        while (people.MoveNext(out var other, out _, out _, out var xform))
        {
            if (other == uid
                || xform.GridUid != grid
                || !_mobState.IsIncapacitated(other)
                || _containers.IsEntityOrParentInContainer(other)
                || !_factions.IsEntityFriendly(uid, other)
                || IsSkipped(worker, other)
                || IsTaken(uid, other)
                || TryComp<PullableComponent>(other, out var pulled) && pulled.BeingPulled
                || !place.TryDistance(EntityManager, xform.Coordinates, out var distance))
                continue;

            // The dying cannot wait, the dead can.
            distance += _mobState.IsDead(other) ? 200f : 0f;
            if (distance >= best || !_aid.CanHelp(uid, other) || !IsReachable(reach, other))
                continue;

            best = distance;
            patient = other;
        }

        return patient.IsValid();
    }

    private bool IsInMedbay(EntityUid uid, EntityUid patient)
    {
        return !_beacons.TryFindPlace(uid, StationVisitorBeaconPurpose.Medical, out var medbay) || _transform.InRange(patient, medbay, MedbayRange);
    }

    /// <summary>
    /// Unfolds the bed beside the patient, lays the patient on it, and takes it by the handle.
    /// </summary>
    private VisitorStep ReachStep(EntityUid uid, CallWorkerComponent worker)
    {
        if (worker.Target is not { } patient || TerminatingOrDeleted(patient) || !_transform.InRange(uid, patient, WorkReach))
            return VisitorStep.Failed;

        Face(uid, patient);
        if (IsInMedbay(uid, patient))
            return BeginTreatment(worker);

        if (IsBusy(uid, worker, 1.5f, "work-bed"))
            return VisitorStep.Running;

        if (worker.Bed is not { } bed || TerminatingOrDeleted(bed))
        {
            if (!_inventory.TryFind(uid, item => HasComp<FoldableComponent>(item) && HasComp<StrapComponent>(item), out bed))
                bed = Spawn(NewBed, Transform(uid).Coordinates);
            worker.Bed = bed;
        }

        _inventory.Free(bed);
        _transform.SetCoordinates(bed, Transform(patient).Coordinates);
        if (TryComp<FoldableComponent>(bed, out var folding))
            _folding.SetFolded(bed, folding, false);

        // Hands full of medicine cannot pull.
        _inventory.TryFreeHand(uid);
        if (!_buckle.IsBuckled(patient) && !_buckle.TryBuckle(patient, uid, bed, popup: false) || !_pulling.TryStartPull(uid, bed))
        {
            _debug.LogAction(uid, "worker-no-carry", patient);
            return BeginTreatment(worker);
        }

        _speech.Answer(uid, "work-patient", patient);
        worker.Stage = WorkStage.Carry;
        return VisitorStep.Done;
    }

    private VisitorStep CarryStep(EntityUid uid, CallWorkerComponent worker)
    {
        if (worker.Target is not { } patient)
            return VisitorStep.Failed;

        if (worker.Bed is { } bed && TryComp<PullableComponent>(bed, out var pullable))
            _pulling.TryStopPull(bed, pullable, uid, ignoreGrab: true);
        _debug.LogAction(uid, "worker-brought", patient);
        return BeginTreatment(worker);
    }

    private VisitorStep BeginTreatment(CallWorkerComponent worker)
    {
        worker.Stage = WorkStage.Treat;
        worker.Until = null;
        worker.Tries = 0;
        var until = _timing.CurTime + TreatTime;
        if (worker.Deadline < until)
            worker.Deadline = until;
        return VisitorStep.Done;
    }

    private VisitorStep TreatStep(EntityUid uid, CallWorkerComponent worker)
    {
        if (worker.Target is not { } patient || TerminatingOrDeleted(patient) || !_transform.InRange(uid, patient, WorkReach))
            return VisitorStep.Failed;

        if (_aid.IsAiding(uid))
        {
            if (_aid.UpdateAid(uid) == HTNOperatorStatus.Continuing)
                return VisitorStep.Running;

            _aid.StopAid(uid);
            return VisitorStep.Running;
        }

        // Between two steps the hands are busy for a moment, and that is not a reason to give up.
        if (_aid.IsResting(uid))
            return VisitorStep.Running;

        if (_timing.CurTime < worker.Deadline && _aid.CanHelp(uid, patient))
        {
            _aid.StartAid(uid, patient);
            return VisitorStep.Running;
        }

        var alive = _mobState.IsAlive(patient);
        if (alive)
            _speech.Answer(uid, "work-healed", patient);
        _debug.LogAction(uid, "worker-treated", patient, $"alive={alive}");
        Skip(worker, patient, alive ? SkipTime : HopelessTime);
        Finish(uid);
        return VisitorStep.Done;
    }

    private void StopAid(EntityUid uid)
    {
        if (_aid.IsAiding(uid))
            _aid.StopAid(uid);
    }

    private void ReleasePatient(EntityUid uid, CallWorkerComponent worker)
    {
        StopAid(uid);
        if (worker.Bed is not { } bed || TerminatingOrDeleted(bed))
        {
            worker.Bed = null;
            return;
        }

        if (TryComp<PullableComponent>(bed, out var pullable) && _pulling.GetPulling(uid) == bed)
            _pulling.TryStopPull(bed, pullable, uid, ignoreGrab: true);

        // Somebody who still cannot walk keeps the bed.
        if (worker.Target is { } patient && !TerminatingOrDeleted(patient) && !_mobState.IsAlive(patient)
            && TryComp<BuckleComponent>(patient, out var lying) && lying.BuckledTo == bed)
        {
            worker.Bed = null;
            return;
        }

        if (TryComp<StrapComponent>(bed, out var strap))
        {
            foreach (var other in new List<EntityUid>(strap.BuckledEntities))
            {
                _buckle.TryUnbuckle(other, uid, popup: false);
            }
        }

        if (!_transform.InRange(uid, bed, BedRange) || !TryComp<FoldableComponent>(bed, out var folding))
        {
            worker.Bed = null;
            return;
        }

        _folding.SetFolded(bed, folding, true);
        _inventory.TryPickupLoose(uid, bed);
    }
}

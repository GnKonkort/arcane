using Content.Server._Citadel.Visitors;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// True while <see cref="StationVisitorDriveSystem"/> has something for this visitor to do.
/// </summary>
public sealed partial class VisitorDrivePrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorDriveSystem _drives = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _drives = sysManager.GetEntitySystem<StationVisitorDriveSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _drives.HasDrive(uid);
    }
}

public abstract partial class VisitorDriveOperator : HTNOperator
{
    protected StationVisitorDriveSystem Drives = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Drives = sysManager.GetEntitySystem<StationVisitorDriveSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return Step(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) switch
        {
            VisitorStep.Running => HTNOperatorStatus.Continuing,
            VisitorStep.Done => HTNOperatorStatus.Finished,
            _ => HTNOperatorStatus.Failed,
        };
    }

    protected abstract VisitorStep Step(EntityUid uid);
}

public sealed partial class VisitorDriveFindOperator : VisitorDriveOperator
{
    protected override VisitorStep Step(EntityUid uid)
    {
        return Drives.Find(uid);
    }
}

/// <summary>
/// Walks to the visitor's current travel target. The target is chosen while the plan runs, so it is read here and not while planning.
/// </summary>
public sealed partial class VisitorDriveMoveOperator : VisitorDriveOperator
{
    protected override VisitorStep Step(EntityUid uid)
    {
        return Drives.Move(uid);
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        Drives.StopMoving(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

public sealed partial class VisitorDriveActOperator : VisitorDriveOperator
{
    protected override VisitorStep Step(EntityUid uid)
    {
        return Drives.Act(uid);
    }
}

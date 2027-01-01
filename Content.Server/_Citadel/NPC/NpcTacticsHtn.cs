using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Base for conditions answered by <see cref="NpcTacticsSystem"/>.
/// </summary>
public abstract partial class NpcTacticsPrecondition : HTNPrecondition
{
    protected NpcTacticsSystem Tactics = default!;

    [DataField]
    public bool Invert;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Tactics = sysManager.GetEntitySystem<NpcTacticsSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return Check(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) ^ Invert;
    }

    protected abstract bool Check(EntityUid owner);
}

public sealed partial class RetreatingPrecondition : NpcTacticsPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Tactics.UpdateRetreat(owner);
    }
}

public sealed partial class CorneredPrecondition : NpcTacticsPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Tactics.IsCornered(owner);
    }
}

public sealed partial class FinishesDownedPrecondition : NpcTacticsPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Tactics.FinishesDowned(owner);
    }
}

/// <summary>
/// Keeps a good distance to the target in the background until the plan ends.
/// </summary>
public sealed partial class KeepPositionOperator : HTNOperator, IHtnConditionalShutdown
{
    private NpcTacticsSystem _tactics = default!;

    [DataField]
    public string TargetKey = "Target";

    [DataField]
    public HTNPlanState ShutdownState { get; private set; } = HTNPlanState.PlanFinished;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _tactics = sysManager.GetEntitySystem<NpcTacticsSystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        _tactics.StartPositioning(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), blackboard.GetValue<EntityUid>(TargetKey));
    }

    public void ConditionalShutdown(NPCBlackboard blackboard)
    {
        _tactics.StopPositioning(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

/// <summary>
/// Waits while an NPC without a usable gun backs away.
/// </summary>
public sealed partial class RetreatOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private NpcTacticsSystem _tactics = default!;

    [DataField]
    public string TargetKey = "Target";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _tactics = sysManager.GetEntitySystem<NpcTacticsSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return blackboard.TryGetValue<EntityUid>(TargetKey, out _, _entManager) &&
               _tactics.UpdateRetreat(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner))
            ? HTNOperatorStatus.Continuing
            : HTNOperatorStatus.Finished;
    }
}

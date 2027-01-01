using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._Citadel.NPC;

public sealed partial class MechSeesEnemyPrecondition : HTNPrecondition
{
    private NpcMechSystem _mechs = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _mechs = sysManager.GetEntitySystem<NpcMechSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _mechs.SeesEnemy(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

/// <summary>
/// Fights the nearest visible enemy with whatever the mech carries.
/// </summary>
public sealed partial class MechFightOperator : HTNOperator
{
    private NpcMechSystem _mechs = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _mechs = sysManager.GetEntitySystem<NpcMechSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_mechs.SeesEnemy(owner))
            return HTNOperatorStatus.Finished;

        _mechs.UpdateFight(owner);
        return HTNOperatorStatus.Continuing;
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        _mechs.StopFight(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

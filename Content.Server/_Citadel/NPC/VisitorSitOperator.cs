using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Buckles a visitor to the chair written on the HTN blackboard.
/// </summary>
public sealed partial class VisitorSitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private SharedBuckleSystem _buckle = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _buckle = sysManager.GetEntitySystem<SharedBuckleSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!blackboard.TryGetValue<EntityUid>("VisitorChair", out var chair, _entManager)
            || !_entManager.EntityExists(chair)
            || !_entManager.HasComponent<StrapComponent>(chair))
            return HTNOperatorStatus.Failed;

        if (_buckle.IsBuckled(owner))
            return HTNOperatorStatus.Finished;

        return _buckle.TryBuckle(owner, owner, chair, popup: false)
            ? HTNOperatorStatus.Finished
            : HTNOperatorStatus.Failed;
    }
}

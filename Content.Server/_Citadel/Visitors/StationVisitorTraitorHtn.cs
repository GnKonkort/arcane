using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The visitor has dropped its mask and fights openly.
/// </summary>
public sealed partial class TraitorFightingPrecondition : HTNPrecondition
{
    private StationVisitorTraitorSystem _traitors = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _traitors = sysManager.GetEntitySystem<StationVisitorTraitorSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _traitors.IsFighting(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

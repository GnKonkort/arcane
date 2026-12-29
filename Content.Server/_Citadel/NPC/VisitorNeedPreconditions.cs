using Content.Server._Citadel.Visitors;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Robust.Shared.GameObjects;

namespace Content.Server._Citadel.NPC;

public sealed partial class VisitorWantsClothesPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _needs.WantsClothesBranch(uid);
    }
}

public sealed partial class VisitorWantsMealPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _needs.WantsMealBranch(uid);
    }
}

public sealed partial class VisitorWantsRestPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _needs.WantsRestBranch(uid);
    }
}

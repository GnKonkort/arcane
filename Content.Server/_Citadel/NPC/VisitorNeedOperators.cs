using Content.Server._Citadel.Visitors;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;

namespace Content.Server._Citadel.NPC;

public sealed partial class VisitorFindClothesOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var uid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return _needs.HtnFindClothes(uid) ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;
    }
}

public sealed partial class VisitorWearClothesOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var uid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_needs.HtnWearClothes(uid))
            return HTNOperatorStatus.Finished;

        if (_needs.ClothesNeedWalk(uid))
            return HTNOperatorStatus.Finished;

        return _entManager.HasComponent<TransformComponent>(uid) ? HTNOperatorStatus.Continuing : HTNOperatorStatus.Failed;
    }
}

public sealed partial class VisitorFindMealOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var uid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return _needs.HtnFindMeal(uid) ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;
    }
}

public sealed partial class VisitorVendMealOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var uid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_needs.HtnVendMeal(uid))
            return HTNOperatorStatus.Failed;

        if (_needs.MealReady(uid) || _needs.MealNeedWalk(uid))
            return HTNOperatorStatus.Finished;

        return HTNOperatorStatus.Continuing;
    }
}

public sealed partial class VisitorEatOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var uid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_needs.HtnEat(uid) && !_needs.WantsMealBranch(uid))
            return HTNOperatorStatus.Finished;

        return _needs.HtnEat(uid) ? HTNOperatorStatus.Continuing : HTNOperatorStatus.Failed;
    }
}

public sealed partial class VisitorFindChairOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var uid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        return _needs.HtnFindChair(uid) ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;
    }
}

public sealed partial class VisitorRestWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;
    private SharedBuckleSystem _buckle = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>();
        _buckle = sysManager.GetEntitySystem<SharedBuckleSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var uid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_buckle.IsBuckled(uid))
            return HTNOperatorStatus.Failed;

        return _needs.HtnRestDone(uid) ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
    }
}

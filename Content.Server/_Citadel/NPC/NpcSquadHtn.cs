using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Systems;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// The NPC's squad has this order, and the NPC is not yet at the place it names.
/// </summary>
public sealed partial class SquadOrderPrecondition : HTNPrecondition
{
    private NpcSquadSystem _squads = default!;

    [DataField(required: true)]
    public NpcSquadOrder Order;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _squads = sysManager.GetEntitySystem<NpcSquadSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return _squads.ShouldMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), Order);
    }
}

/// <summary>
/// Walks to the place named by the squad's order. Follows it when it moves and stops when the order changes.
/// </summary>
public sealed partial class SquadMoveOperator : HTNOperator, IHtnConditionalShutdown
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private NpcSquadSystem _squads = default!;
    private NPCSteeringSystem _steering = default!;

    [DataField(required: true)]
    public NpcSquadOrder Order;

    [DataField]
    public HTNPlanState ShutdownState { get; private set; } = HTNPlanState.TaskFinished;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _squads = sysManager.GetEntitySystem<NpcSquadSystem>();
        _steering = sysManager.GetEntitySystem<NPCSteeringSystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_squads.TryGetDestination(owner, Order, out var spot, out var range))
            return;

        var steering = _steering.Register(owner, spot);
        steering.Range = range;
        steering.ArriveOnLineOfSight = false;
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_squads.TryGetDestination(owner, Order, out var spot, out _))
            return HTNOperatorStatus.Finished;

        if (!_entManager.TryGetComponent<NPCSteeringComponent>(owner, out var steering))
            return HTNOperatorStatus.Failed;

        switch (steering.Status)
        {
            case SteeringStatus.InRange:
                return HTNOperatorStatus.Finished;
            case SteeringStatus.NoPath:
                _squads.PauseMoving(owner);
                return HTNOperatorStatus.Failed;
            default:
                // Steering finds a new path by itself once the place has moved far enough.
                steering.Coordinates = spot;
                return HTNOperatorStatus.Continuing;
        }
    }

    public void ConditionalShutdown(NPCBlackboard blackboard)
    {
        _steering.Unregister(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Base for conditions answered by <see cref="NpcFirstAidSystem"/>.
/// </summary>
public abstract partial class NpcFirstAidPrecondition : HTNPrecondition
{
    protected NpcFirstAidSystem Aid = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Aid = sysManager.GetEntitySystem<NpcFirstAidSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return Check(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }

    protected abstract bool Check(EntityUid owner);
}

public sealed partial class CanTreatSelfPrecondition : NpcFirstAidPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Aid.CanTreat(owner);
    }
}

public sealed partial class CanAidAllyPrecondition : NpcFirstAidPrecondition
{
    /// <summary>
    /// Only the dead and those in critical condition count. A medic with no fight around helps everyone at once.
    /// </summary>
    [DataField]
    public bool Urgent;

    protected override bool Check(EntityUid owner)
    {
        return Aid.CanAid(owner, Urgent);
    }
}

/// <summary>
/// An ally is treating the NPC.
/// </summary>
public sealed partial class HeldForTreatmentPrecondition : NpcFirstAidPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Aid.IsHeld(owner);
    }
}

/// <summary>
/// Stands still and uses the best carried medicine on itself. Stops when an enemy comes into view.
/// </summary>
public sealed partial class TreatSelfOperator : HTNOperator
{
    private NpcFirstAidSystem _aid = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _aid = sysManager.GetEntitySystem<NpcFirstAidSystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        _aid.StartTreatment(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return _aid.UpdateTreatment(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        _aid.StopTreatment(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

/// <summary>
/// Picks the nearest visible medicine as the place to walk to.
/// </summary>
public sealed partial class FindMedicineOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private NpcFirstAidSystem _aid = default!;

    [DataField]
    public string TargetCoordinatesKey = "TargetCoordinates";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _aid = sysManager.GetEntitySystem<NpcFirstAidSystem>();
    }

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var range = blackboard.GetValueOrDefault<float>(blackboard.GetVisionRadiusKey(_entManager), _entManager);
        if (!_aid.TryFindLooseMedicine(owner, range, out var item))
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { TargetCoordinatesKey, _entManager.GetComponent<TransformComponent>(item).Coordinates },
        });
    }
}

public sealed partial class TakeMedicineOperator : HTNOperator
{
    private NpcFirstAidSystem _aid = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _aid = sysManager.GetEntitySystem<NpcFirstAidSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return _aid.TryTakeMedicine(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner))
            ? HTNOperatorStatus.Finished
            : HTNOperatorStatus.Failed;
    }
}

/// <summary>
/// Walks to a hurt ally and helps until nothing more can be done.
/// </summary>
public sealed partial class AidAllyOperator : HTNOperator
{
    private NpcFirstAidSystem _aid = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _aid = sysManager.GetEntitySystem<NpcFirstAidSystem>();
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);
        _aid.StartAid(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return _aid.UpdateAid(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        _aid.StopAid(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }
}

/// <summary>
/// Stands still while an ally treats the NPC.
/// </summary>
public sealed partial class HoldStillOperator : HTNOperator
{
    private NpcFirstAidSystem _aid = default!;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _aid = sysManager.GetEntitySystem<NpcFirstAidSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return _aid.IsHeld(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner))
            ? HTNOperatorStatus.Continuing
            : HTNOperatorStatus.Finished;
    }
}

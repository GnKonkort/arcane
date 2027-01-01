using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Picks the nearest gun, body, or portal that gives the NPC something to shoot, as the place to walk to.
/// </summary>
public sealed partial class FindSupplyOperator : HTNOperator
{
    public const string SourceKey = "SupplySource";

    [Dependency] private readonly IEntityManager _entManager = default!;
    private NpcCombatGunSystem _guns = default!;

    [DataField(required: true)]
    public NpcSupplyKind Kind;

    [DataField]
    public string TargetCoordinatesKey = "TargetCoordinates";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _guns = sysManager.GetEntitySystem<NpcCombatGunSystem>();
    }

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        var range = blackboard.GetValueOrDefault<float>(blackboard.GetVisionRadiusKey(_entManager), _entManager);
        if (!_guns.TryFindSupply(owner, Kind, range, out var source))
            return (false, null);

        return (true, new Dictionary<string, object>
        {
            { SourceKey, source },
            { TargetCoordinatesKey, _entManager.GetComponent<TransformComponent>(source).Coordinates },
        });
    }
}

public sealed partial class TakeSupplyOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private NpcCombatGunSystem _guns = default!;

    [DataField(required: true)]
    public NpcSupplyKind Kind;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _guns = sysManager.GetEntitySystem<NpcCombatGunSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        return blackboard.TryGetValue<EntityUid>(FindSupplyOperator.SourceKey, out var source, _entManager) &&
               _guns.TryTakeSupply(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), Kind, source)
            ? HTNOperatorStatus.Finished
            : HTNOperatorStatus.Failed;
    }
}

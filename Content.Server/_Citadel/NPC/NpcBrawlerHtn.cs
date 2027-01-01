using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Base for conditions answered by <see cref="NpcBrawlerSystem"/>.
/// </summary>
public abstract partial class NpcBrawlerConditionBase : HTNPrecondition
{
    protected NpcBrawlerSystem Brawlers = default!;

    [DataField]
    public bool Invert;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Brawlers = sysManager.GetEntitySystem<NpcBrawlerSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return Check(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) ^ Invert;
    }

    protected abstract bool Check(EntityUid owner);
}

public sealed partial class BrawlerPrecondition : NpcBrawlerConditionBase
{
    protected override bool Check(EntityUid owner)
    {
        return Brawlers.IsBrawler(owner);
    }
}

public sealed partial class BrawlerNeedsReadyPrecondition : NpcBrawlerConditionBase
{
    protected override bool Check(EntityUid owner)
    {
        return Brawlers.NeedsReady(owner);
    }
}

public sealed partial class BrawlerArmedPrecondition : NpcBrawlerConditionBase
{
    protected override bool Check(EntityUid owner)
    {
        return Brawlers.IsArmed(owner);
    }
}

/// <summary>
/// Readies the weapons of a brawler, or puts them away.
/// </summary>
public sealed partial class BrawlerGearOperator : HTNOperator
{
    private NpcBrawlerSystem _brawlers = default!;

    [DataField]
    public bool Sheathe;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _brawlers = sysManager.GetEntitySystem<NpcBrawlerSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (Sheathe)
            _brawlers.Sheathe(owner);
        else
            _brawlers.GetReady(owner);

        return HTNOperatorStatus.Finished;
    }
}

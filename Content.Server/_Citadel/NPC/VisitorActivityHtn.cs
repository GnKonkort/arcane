using Content.Server._Citadel.Visitors;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._Citadel.NPC;

public sealed partial class VisitorDisembarkPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _visitors.WantsDisembark(uid);
}

public sealed partial class VisitorWheelchairPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _visitors.WantsWheelchair(uid);
}

public sealed partial class VisitorSecurityStepPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _mind.WantsSecurityStep(uid);
}

public sealed partial class VisitorDisembarkFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_visitors.FindDisembark(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorWheelchairFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_visitors.FindWheelchair(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorSecurityStepFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_mind.FindSecurityStep(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorThreatPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _mind.WantsThreat(uid);
}

public sealed partial class VisitorDangerPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _mind.WantsDanger(uid);
}

public sealed partial class VisitorSexWalkPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _visitors.WantsSexWalk(uid);
}

public sealed partial class VisitorHoldPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSocialSystem _social = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _social = sysManager.GetEntitySystem<StationVisitorSocialSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _social.IsHeld(uid);
}

public sealed partial class VisitorWatchLeavePrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _visitors.WantsWatchLeave(uid);
}

public sealed partial class VisitorLodgerPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private LodgerMonitorSystem _lodgers = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _lodgers = sysManager.GetEntitySystem<LodgerMonitorSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _lodgers.IsResidentOrGuest(uid);
}

public sealed partial class VisitorBeaconPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorBeaconSystem _beacons = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _beacons = sysManager.GetEntitySystem<StationVisitorBeaconSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _beacons.WantsBeaconBranch(uid);
}

public sealed partial class VisitorTalkPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _needs.WantsTalk(uid);
}

public sealed partial class VisitorArrivalPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _mind.WantsArrival(uid);
}

public sealed partial class VisitorDressPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _mind.WantsDress(uid);
}

public sealed partial class VisitorPlasmaPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _mind.WantsPlasma(uid);
}

public sealed partial class VisitorInjuryPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _mind.WantsInjury(uid);
}

public sealed partial class VisitorOrderPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _mind.WantsOrder(uid);
}

public sealed partial class VisitorEscortPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _mind.WantsEscort(uid);
}

public sealed partial class VisitorReadingPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _mind.WantsReading(uid);
}

public sealed partial class VisitorFleePrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _personality.WantsFlee(uid);
}

public sealed partial class VisitorAlcoholPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _personality.WantsAlcohol(uid);
}

public sealed partial class VisitorCollectPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _personality.WantsCollect(uid);
}

public sealed partial class VisitorMasturbatePrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _personality.WantsMasturbate(uid);
}

public sealed partial class VisitorGraffitiPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _personality.WantsGraffiti(uid);
}

public sealed partial class VisitorLeisureSitPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _visitors.WantsLeisureSit(uid);
}

public sealed partial class VisitorListenPrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override bool IsMet(NPCBlackboard blackboard) => blackboard.TryGetValue<EntityUid>(NPCBlackboard.Owner, out var uid, _entManager) && _visitors.WantsListen(uid);
}

internal static class VisitorHtnCall
{
    public static HTNOperatorStatus Step(bool ok) => ok ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;
    public static HTNOperatorStatus Wait(bool done) => done ? HTNOperatorStatus.Finished : HTNOperatorStatus.Continuing;
}

public sealed partial class VisitorThreatFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_mind.FindThreatMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorThreatWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_mind.ThreatDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorDangerFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_mind.FindDangerMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorDangerWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_mind.DangerDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorSexWalkFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_visitors.FindSexWalk(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorHoldOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSocialSystem _social = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _social = sysManager.GetEntitySystem<StationVisitorSocialSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => _social.IsHeld(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) ? HTNOperatorStatus.Continuing : HTNOperatorStatus.Finished;
}

public sealed partial class VisitorWatchLeaveFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_visitors.FindWatchLeave(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorLodgerFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private LodgerMonitorSystem _lodgers = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _lodgers = sysManager.GetEntitySystem<LodgerMonitorSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_lodgers.FindLodgerMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorLodgerActOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private LodgerMonitorSystem _lodgers = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _lodgers = sysManager.GetEntitySystem<LodgerMonitorSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => _lodgers.LodgerAct(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;
}

public sealed partial class VisitorBeaconFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorBeaconSystem _beacons = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _beacons = sysManager.GetEntitySystem<StationVisitorBeaconSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_beacons.FindBeaconMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorBeaconHelpOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorBeaconSystem _beacons = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _beacons = sysManager.GetEntitySystem<StationVisitorBeaconSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var uid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_beacons.BeaconArrived(uid))
            return HTNOperatorStatus.Failed;
        if (_beacons.BeaconHelp(uid))
            return HTNOperatorStatus.Finished;
        _beacons.FindBeaconMove(uid);
        return HTNOperatorStatus.Finished;
    }
}

public sealed partial class VisitorBeaconWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorBeaconSystem _beacons = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _beacons = sysManager.GetEntitySystem<StationVisitorBeaconSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_beacons.BeaconWaitDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorTalkFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_needs.FindTalkMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorTalkActOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_needs.TalkAct(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorTalkWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorNeedsSystem _needs = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _needs = sysManager.GetEntitySystem<StationVisitorNeedsSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_needs.TalkDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorArrivalWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_mind.ArrivalDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorDressFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_mind.FindDressMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorDressWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var uid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (_mind.DressDone(uid) || _mind.DressNeedWalk(uid))
            return HTNOperatorStatus.Finished;
        return HTNOperatorStatus.Continuing;
    }
}

public sealed partial class VisitorPlasmaFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_mind.FindPlasmaMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorPlasmaWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_mind.PlasmaDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorInjuryFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_mind.FindInjuryMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorInjuryWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_mind.InjuryDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorOrderFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_mind.FindOrderMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorOrderActOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_mind.OrderAct(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorOrderWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_mind.OrderDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorEscortFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_mind.FindEscortMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorEscortWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_mind.EscortDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorReadFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_mind.FindBookMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorReadActOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_mind.ReadAct(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorReadWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorMindSystem _mind = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _mind = sysManager.GetEntitySystem<StationVisitorMindSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_mind.ReadDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorFleeFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_personality.FindFleeMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorFleeWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_personality.FleeDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorAlcoholFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_personality.FindAlcoholMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorAlcoholActOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_personality.AlcoholAct(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorCollectFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_personality.FindCollectMove(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorCollectActOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_personality.CollectAct(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorMasturbateOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_personality.DoMasturbate(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorGraffitiOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorPersonalitySystem _personality = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _personality = sysManager.GetEntitySystem<StationVisitorPersonalitySystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_personality.DoGraffiti(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorLeisureFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_visitors.FindLeisureChair(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorLeisureSitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_visitors.LeisureSit(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorLeisureWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_visitors.LeisureSitDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorListenFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_visitors.FindJukebox(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorListenWaitOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Wait(_visitors.ListenDone(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

public sealed partial class VisitorWanderFindOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private StationVisitorSystem _visitors = default!;
    public override void Initialize(IEntitySystemManager sysManager) { base.Initialize(sysManager); _visitors = sysManager.GetEntitySystem<StationVisitorSystem>(); }
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime) => VisitorHtnCall.Step(_visitors.FindWander(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)));
}

using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Base for conditions answered by <see cref="NpcCombatGunSystem"/>.
/// </summary>
public abstract partial class NpcGunPrecondition : HTNPrecondition
{
    protected NpcCombatGunSystem Guns = default!;

    [DataField]
    public bool Invert;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Guns = sysManager.GetEntitySystem<NpcCombatGunSystem>();
    }

    public override bool IsMet(NPCBlackboard blackboard)
    {
        return Check(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner)) ^ Invert;
    }

    protected abstract bool Check(EntityUid owner);
}

public sealed partial class GunNeedsCyclePrecondition : NpcGunPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Guns.TryGetHeldGun(owner, out var gun) && Guns.NeedsCycle(gun);
    }
}

public sealed partial class GunNeedsReloadPrecondition : NpcGunPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Guns.TryGetHeldGun(owner, out var gun) && Guns.NeedsReload(gun);
    }
}

public sealed partial class OffHandOccupiedPrecondition : NpcGunPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Guns.TryGetHeldGun(owner, out var gun) && Guns.OffHandOccupied(owner, gun);
    }
}

public sealed partial class HeldGunUsablePrecondition : NpcGunPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Guns.TryGetHeldGun(owner, out var gun) && Guns.HasUsableAmmo(gun);
    }
}

/// <summary>
/// Fitting ammo is carried or within reach. Without this check the planner keeps choosing a reload that cannot succeed.
/// </summary>
public sealed partial class CanReloadHeldGunPrecondition : NpcGunPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Guns.CanReloadHeldGun(owner);
    }
}

/// <summary>
/// A loaded gun is in either hand, a pocket, the belt, or a bag.
/// </summary>
public sealed partial class CarriesUsableGunPrecondition : NpcGunPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Guns.CarriesUsableGun(owner);
    }
}

/// <summary>
/// A living enemy is within sight range, or was a few seconds ago.
/// </summary>
public sealed partial class GunAlertPrecondition : NpcGunPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var range = blackboard.GetValueOrDefault<float>(blackboard.GetVisionRadiusKey(_entManager), _entManager);
        return Guns.IsAlert(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner), range) ^ Invert;
    }

    protected override bool Check(EntityUid owner)
    {
        return false;
    }
}

public sealed partial class CanHolsterGunPrecondition : NpcGunPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Guns.CanHolsterGun(owner);
    }
}

/// <summary>
/// A carried magazine or gun has room, and carried loose rounds or a box can fill it.
/// </summary>
public sealed partial class CanLoadRoundsPrecondition : NpcGunPrecondition
{
    protected override bool Check(EntityUid owner)
    {
        return Guns.CanLoadRounds(owner);
    }
}

/// <summary>
/// Base for one-step actions run by <see cref="NpcCombatGunSystem"/>.
/// </summary>
public abstract partial class NpcGunOperator : HTNOperator
{
    protected NpcCombatGunSystem Guns = default!;

    protected abstract string LogName { get; }

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        Guns = sysManager.GetEntitySystem<NpcCombatGunSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        Guns.LogHtn(owner, LogName);
        return Act(owner) ? HTNOperatorStatus.Finished : HTNOperatorStatus.Failed;
    }

    protected abstract bool Act(EntityUid owner);
}

/// <summary>
/// Cycles the held gun until it can fire.
/// </summary>
public sealed partial class UseHeldGunOperator : NpcGunOperator
{
    protected override string LogName => "htn-cycle";

    protected override bool Act(EntityUid owner)
    {
        return Guns.TryCycleHeldGun(owner);
    }
}

public sealed partial class FreeOffHandOperator : NpcGunOperator
{
    protected override string LogName => "htn-free-offhand";

    protected override bool Act(EntityUid owner)
    {
        return Guns.TryPrepareWield(owner);
    }
}

public sealed partial class ReloadHeldGunOperator : NpcGunOperator
{
    protected override string LogName => "htn-reload";

    protected override bool Act(EntityUid owner)
    {
        return Guns.TryReloadHeldGun(owner);
    }
}

public sealed partial class DrawCarriedGunOperator : NpcGunOperator
{
    protected override string LogName => "htn-draw";

    protected override bool Act(EntityUid owner)
    {
        return Guns.TryDrawCarriedGun(owner);
    }
}

public sealed partial class StowHeldGunOperator : NpcGunOperator
{
    protected override string LogName => "htn-stow";

    protected override bool Act(EntityUid owner)
    {
        return Guns.TryStowHeldGun(owner);
    }
}

public sealed partial class HolsterGunOperator : NpcGunOperator
{
    protected override string LogName => "htn-holster";

    protected override bool Act(EntityUid owner)
    {
        return Guns.TryHolsterGuns(owner);
    }
}

public sealed partial class LoadRoundsOperator : NpcGunOperator
{
    protected override string LogName => "htn-load-rounds";

    protected override bool Act(EntityUid owner)
    {
        return Guns.TryLoadRounds(owner);
    }
}

public sealed partial class TakeAmmoOperator : NpcGunOperator
{
    protected override string LogName => "htn-take-ammo";

    protected override bool Act(EntityUid owner)
    {
        return Guns.TryTakeAmmo(owner);
    }
}

/// <summary>
/// Picks the nearest visible ammo as the place to walk to.
/// </summary>
public sealed partial class FindReloadItemOperator : HTNOperator
{
    /// <summary>
    /// Look for spare ammo for any carried gun instead of ammo for the held one.
    /// </summary>
    [DataField]
    public bool Spare;

    [Dependency] private readonly IEntityManager _entManager = default!;
    private NpcCombatGunSystem _guns = default!;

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
        EntityUid item;
        if (Spare)
        {
            if (!_guns.TryFindAmmoToTake(owner, range, out item))
                return (false, null);
        }
        else if (!_guns.TryGetHeldGun(owner, out var gun) || !_guns.TryFindLooseReloadItem(owner, gun, range, out item))
        {
            return (false, null);
        }

        return (true, new Dictionary<string, object>
        {
            { TargetCoordinatesKey, _entManager.GetComponent<TransformComponent>(item).Coordinates },
        });
    }
}

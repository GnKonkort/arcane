// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Citadel.NPC;
using Content.Server.NPC;
using Content.Server.NPC.HTN.Preconditions;
using Content.Server.Weapons.Ranged.Systems;

namespace Content.Server._Goobstation.Wizard.NPC;

/// <summary>
/// Whether gun either has no ammo (other precondition handles that case) and it's not bolted/has no spent cartridges
/// </summary>
public sealed partial class GunCanFirePrecondition : HTNPrecondition
{
    [Dependency] private readonly IEntityManager _entManager = default!;

    [DataField]
    public bool Invert;

    public override bool IsMet(NPCBlackboard blackboard)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entManager.System<GunSystem>().TryGetGun(owner, out var gun))
            return false;

        // модифицированно Citadel: one readiness check for the planner and for the actions.
        return _entManager.System<NpcCombatGunSystem>().CanFire(gun) ^ Invert;
    }
}

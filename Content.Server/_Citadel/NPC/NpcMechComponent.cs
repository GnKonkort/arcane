using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// A mech that an NPC pilot drives. The plan runs on the mech itself, because its body walks and its weapons shoot.
/// Without the pilot it is an ordinary empty mech.
/// </summary>
[RegisterComponent]
public sealed partial class NpcMechComponent : Component
{
    [DataField(required: true)]
    public EntProtoId PilotPrototype;

    /// <summary>
    /// Sets of weapons. One of them is installed.
    /// </summary>
    [DataField]
    public List<NpcMechKit> Kits = new();

    /// <summary>
    /// Weapons that hurt everyone around the target.
    /// </summary>
    [DataField]
    public HashSet<EntProtoId> Splash = new();

    /// <summary>
    /// Energy that comes back every second, because an NPC cannot change the cell.
    /// </summary>
    [DataField]
    public float Recharge = 15f;

    [DataField]
    public float SightRange = 12f;

    [ViewVariables]
    public EntityUid? Pilot;

    /// <summary>
    /// The pilot is inside and drives.
    /// </summary>
    [ViewVariables]
    public bool Manned;

    [ViewVariables]
    public EntityUid? Target;

    [ViewVariables]
    public TimeSpan NextLook;

    [ViewVariables]
    public TimeSpan NextWeapon;
}

[DataDefinition]
public sealed partial class NpcMechKit
{
    [DataField(required: true)]
    public List<EntProtoId> Equipment = new();
}

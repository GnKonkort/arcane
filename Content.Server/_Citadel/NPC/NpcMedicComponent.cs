using Robust.Shared.Audio;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// The medic of a squad. Operates on allies without tools and goes to the wounded even during an attack.
/// </summary>
[RegisterComponent]
public sealed partial class NpcMedicComponent : Component
{
    /// <summary>
    /// Time of one step. A step repairs one body part or tends wounds.
    /// </summary>
    [DataField]
    public TimeSpan StepTime = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Damage removed by one step of tending wounds.
    /// </summary>
    [DataField]
    public float TendAmount = 25f;

    /// <summary>
    /// Blood given by the same step to a patient who has lost too much.
    /// </summary>
    [DataField]
    public float BloodAmount = 50f;

    /// <summary>
    /// How far away the medic notices the wounded. Walls do not matter, squad mates call for help.
    /// </summary>
    [DataField]
    public float SearchRange = 20f;

    [DataField]
    public SoundSpecifier Sound = new SoundCollectionSpecifier("NpcSurgery");
}

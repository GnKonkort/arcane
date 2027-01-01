namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// A screen that watches one cell or one permanent brig and keeps the money paid for the people in it.
/// </summary>
[RegisterComponent]
public sealed partial class PrisonMonitorComponent : Component
{
    [DataField]
    public EntityUid? Beacon;

    /// <summary>
    /// Earned and not yet taken out.
    /// </summary>
    [DataField]
    public float Money;
}

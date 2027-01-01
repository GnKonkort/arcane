namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The visitor was made from a saved look.
/// </summary>
[RegisterComponent]
public sealed partial class VisitorPresetComponent : Component
{
    [ViewVariables]
    public string Look = string.Empty;
}

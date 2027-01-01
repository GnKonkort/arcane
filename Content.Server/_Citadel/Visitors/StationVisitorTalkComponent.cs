using Content.Shared._Citadel.Visitors;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// An open conversation window between a visitor and a player.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorTalkComponent : Component
{
    [ViewVariables]
    public EntityUid User;

    [ViewVariables]
    public string Menu = string.Empty;

    [ViewVariables]
    public string Line = string.Empty;

    public List<StationVisitorDialogOption> Options = new();

    /// <summary>
    /// The chosen option. The visitor reacts to it at <see cref="ActAt"/>.
    /// </summary>
    [ViewVariables]
    public string? Action;

    [ViewVariables]
    public TimeSpan ActAt;

    /// <summary>
    /// Topics about the visitor's life that it has already told.
    /// </summary>
    [ViewVariables]
    public HashSet<string> Told = new();

    public (int Count, string Text) Heard;
}

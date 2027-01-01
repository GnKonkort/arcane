namespace Content.Server._Citadel.Visitors;

/// <summary>
/// What a visitor plays with now.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorLeisureComponent : Component
{
    [ViewVariables]
    public EntityUid? Toy;

    [ViewVariables]
    public string Kind = string.Empty;

    [ViewVariables]
    public TimeSpan? Until;

    [ViewVariables]
    public TimeSpan NextMove;

    [ViewVariables]
    public TimeSpan NextPlay;

    /// <summary>
    /// The other player at a board.
    /// </summary>
    [ViewVariables]
    public EntityUid? Rival;

    /// <summary>
    /// Toys this visitor could not get to or has just had enough of.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> Bored = new();
}

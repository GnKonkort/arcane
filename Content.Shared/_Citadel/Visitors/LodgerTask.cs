namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// One request of a lodger. It comes from the state of the lodger or of the room and goes away together with it.
/// </summary>
public sealed class LodgerTask
{
    /// <summary>
    /// The kind of the request. A lodger never has two of the same kind.
    /// </summary>
    public string Key = string.Empty;

    public StationVisitorNeed Kind;
    public StationVisitorTask Task;
    public StationVisitorFindKind FindKind;
    public string? WantedPrototype;
    public string WantedName = string.Empty;
    public string Text = string.Empty;
}

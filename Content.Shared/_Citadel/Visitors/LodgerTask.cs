namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// One lodger request. The first task is the one a hand-in can finish.
/// </summary>
public sealed class LodgerTask
{
    public StationVisitorNeed Kind;
    public StationVisitorTask Task;
    public string? WantedPrototype;
    public string WantedName = string.Empty;
    public string Text = string.Empty;
}

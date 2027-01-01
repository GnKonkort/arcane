using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

[Serializable, NetSerializable]
public enum StationVisitorUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class StationVisitorBuiState(
    string visitorName,
    string subtitle,
    string line,
    List<StationVisitorDialogOption> options,
    bool waiting) : BoundUserInterfaceState
{
    public string VisitorName { get; } = visitorName;
    public string Subtitle { get; } = subtitle;

    /// <summary>
    /// What the visitor said last.
    /// </summary>
    public string Line { get; } = line;

    public List<StationVisitorDialogOption> Options { get; } = options;

    /// <summary>
    /// The player has just said something, and the answer is on its way.
    /// </summary>
    public bool Waiting { get; } = waiting;
}

/// <summary>
/// A line the player can say.
/// </summary>
[Serializable, NetSerializable]
public sealed class StationVisitorDialogOption(string id, string text)
{
    public string Id { get; } = id;
    public string Text { get; } = text;
}

[Serializable, NetSerializable]
public sealed class StationVisitorChoiceMessage(string id) : BoundUserInterfaceMessage
{
    public string Id { get; } = id;
}

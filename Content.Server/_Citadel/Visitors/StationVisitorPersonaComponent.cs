namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The life a visitor came from, what it feels now, and why.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorPersonaComponent : Component
{
    /// <summary>
    /// Locale keys of the facts about the visitor by topic. They are picked once, so the stories never contradict each other.
    /// </summary>
    [ViewVariables]
    public Dictionary<string, string> Facts = new();

    [ViewVariables]
    public VisitorHobby Hobby;

    [ViewVariables]
    public List<VisitorFeeling> Feelings = new();

    /// <summary>
    /// Topics this visitor has already discussed with another one.
    /// </summary>
    [ViewVariables]
    public HashSet<(EntityUid Partner, string Topic)> Discussed = new();

    [ViewVariables]
    public TimeSpan NextGesture;

    [ViewVariables]
    public TimeSpan NextSound;

    /// <summary>
    /// When the mood became bad. Null while it is not.
    /// </summary>
    [ViewVariables]
    public TimeSpan? GloomySince;
}

/// <summary>
/// One reason for the mood. It wears off.
/// </summary>
public sealed class VisitorFeeling
{
    [ViewVariables]
    public string Reason = string.Empty;

    [ViewVariables]
    public int Change;

    [ViewVariables]
    public TimeSpan Until;
}

public enum VisitorHobby : byte
{
    Games,
    Books,
    Sport,
    Music,
    Food,
    Talk,
    Walks,
}

public enum VisitorMood : byte
{
    Bad,
    Calm,
    Good,
}

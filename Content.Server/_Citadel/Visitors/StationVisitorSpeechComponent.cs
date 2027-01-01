namespace Content.Server._Citadel.Visitors;

/// <summary>
/// What a visitor said lately, whom it has met, and the intimate scene it takes part in.
/// </summary>
[RegisterComponent, Access(typeof(StationVisitorSpeechSystem))]
public sealed partial class StationVisitorSpeechComponent : Component
{
    [ViewVariables]
    public TimeSpan NextRemark;

    [ViewVariables]
    public TimeSpan LastSaid;

    /// <summary>
    /// The latest line as it was heard, and how many there have been.
    /// </summary>
    [ViewVariables]
    public string LastText = string.Empty;

    [ViewVariables]
    public int Said;

    /// <summary>
    /// The latest lines, oldest first. None of them is said again while another one fits.
    /// </summary>
    [ViewVariables]
    public List<string> Recent = new();

    /// <summary>
    /// A subject the visitor has just brought up waits, so the next fitting one gets its turn.
    /// </summary>
    [ViewVariables]
    public Dictionary<string, TimeSpan> Cooldowns = new();

    /// <summary>
    /// How many conversations the visitor had with each other visitor.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, int> Met = new();

    [ViewVariables]
    public VisitorPendingLine? Pending;

    [ViewVariables]
    public EntityUid? IntimatePartner;

    /// <summary>
    /// How long a scene with a player lasts without another action. Two visitors have a phase of their own for that.
    /// </summary>
    [ViewVariables]
    public TimeSpan IntimateUntil;

    [ViewVariables]
    public TimeSpan NextIntimate;

    [ViewVariables]
    public TimeSpan ClimaxAt;

    [ViewVariables]
    public TimeSpan AfterUntil;

    [ViewVariables]
    public int AfterLines;

    /// <summary>
    /// How the visitor is about to ask its partner to come along.
    /// </summary>
    [ViewVariables]
    public string? Invitation;

    [ViewVariables]
    public bool WalkSaid;

    [ViewVariables]
    public bool StartSaid;
}

/// <summary>
/// A line that comes a moment later, either from a subject or as finished text.
/// </summary>
public sealed record VisitorPendingLine(TimeSpan At, string? Context, string? Text, EntityUid? Listener, bool Urgent);

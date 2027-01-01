namespace Content.Server._Citadel.Visitors;

/// <summary>
/// What a visitor will remember about its stay. Unlike the mood, this does not wear off.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorReviewComponent : Component
{
    /// <summary>
    /// The strongest feeling for each reason.
    /// </summary>
    [ViewVariables]
    public Dictionary<string, int> Impressions = new();

    /// <summary>
    /// What the death of the visitor has cost the station. It is given back when somebody revives the visitor.
    /// </summary>
    [ViewVariables]
    public int DeathLoss;
}

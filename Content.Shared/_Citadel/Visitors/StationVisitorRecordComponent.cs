namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Per-station visitor traffic, popularity, and console settings.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorRecordComponent : Component
{
    [DataField]
    public int TotalVisitors;

    [DataField]
    public int SuccessfulServices;

    [DataField]
    public int TotalPaid;

    [DataField]
    public int Popularity = StationVisitorEconomy.StartingPopularity;

    /// <summary>
    /// The latest reviews, the newest first.
    /// </summary>
    [ViewVariables]
    public List<StationVisitorReview> Reviews = new();

    [DataField]
    public int ReviewCount;

    [DataField]
    public int StarSum;

    [DataField]
    public bool ArrivalsBlocked;

    /// <summary>
    /// The most visitors at a time, set on the console. Null leaves it to the popularity of the station.
    /// </summary>
    [DataField]
    public int? Limit;

    [DataField]
    public StationVisitorSpawnMode SpawnMode = StationVisitorSpawnMode.Both;

    /// <summary>
    /// Strangers, characters saved by administrators, or both.
    /// </summary>
    [DataField]
    public StationVisitorLookMode LookMode = StationVisitorLookMode.Random;

    [DataField]
    public TimeSpan NextForcedCall;
}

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

    [DataField]
    public bool ArrivalsBlocked;

    [DataField]
    public StationVisitorSpawnMode SpawnMode = StationVisitorSpawnMode.Both;

    [DataField]
    public TimeSpan NextForcedCall;
}

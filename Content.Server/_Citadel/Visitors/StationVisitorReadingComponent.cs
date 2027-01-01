namespace Content.Server._Citadel.Visitors;

/// <summary>
/// A book taken from a shelf to read it on a chair nearby.
/// </summary>
[RegisterComponent, Access(typeof(StationVisitorReadingSystem))]
public sealed partial class StationVisitorReadingComponent : Component
{
    public ReadingStage Stage;
    public TimeSpan NextRead;
    public PantryItem? Source;
    public EntityUid? Book;
    public EntityUid? Seat;
    public EntityUid? Shelf;
    public TimeSpan? Until;
    public TimeSpan NextPage;
}

public enum ReadingStage : byte
{
    None,

    /// <summary>
    /// On the way to the library, for those who like to read.
    /// </summary>
    Travel,
    Take,
    Sit,
    Return,
}

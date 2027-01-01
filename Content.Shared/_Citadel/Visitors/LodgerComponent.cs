namespace Content.Shared._Citadel.Visitors;

[RegisterComponent]
public sealed partial class LodgerComponent : Component
{
    public EntityUid Monitor;
    public List<LodgerTask> Tasks = new();
    public TimeSpan MovedIn;
    public TimeSpan NextStore;
    public TimeSpan NextInvite;

    /// <summary>
    /// When a request of each kind may come up again.
    /// </summary>
    public Dictionary<string, TimeSpan> TaskReady = new();

    /// <summary>
    /// The stay ends here when nothing spoils it earlier.
    /// </summary>
    public TimeSpan StayUntil;

    /// <summary>
    /// The lodger has already decided whether it wants a trip to the trade station.
    /// </summary>
    public bool TripDecided;

    public TimeSpan NextRent;
    public TimeSpan NextComfort;

    /// <summary>
    /// What this lodger values most in a room.
    /// </summary>
    public string Taste = string.Empty;

    public TimeSpan NextNap;
    public TimeSpan NextTidy;
    public TimeSpan? NapUntil;

    /// <summary>
    /// The bed or the rubbish the lodger is busy with.
    /// </summary>
    public EntityUid? Chore;

    /// <summary>
    /// The lodger is out for a walk and does not go home before this.
    /// </summary>
    public TimeSpan AwayUntil;
}

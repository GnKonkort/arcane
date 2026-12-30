namespace Content.Shared._Citadel.Visitors;

[RegisterComponent]
public sealed partial class LodgerComponent : Component
{
    public EntityUid Monitor;
    public List<LodgerTask> Tasks = new();
    public TimeSpan MovedIn;
    public TimeSpan NextTask;
    public TimeSpan NextStore;
    public TimeSpan NextInvite;

    /// <summary>
    /// The lodger is out for a walk and does not go home before this.
    /// </summary>
    public TimeSpan AwayUntil;
}

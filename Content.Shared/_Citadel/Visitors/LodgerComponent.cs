namespace Content.Shared._Citadel.Visitors;

[RegisterComponent]
public sealed partial class LodgerComponent : Component
{
    public EntityUid Monitor;
    public List<string> Tasks = new();
    public TimeSpan NextTask;
    public TimeSpan NextIdle;
    public TimeSpan NextInvite;
}

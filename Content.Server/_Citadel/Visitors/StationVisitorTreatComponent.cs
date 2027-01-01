namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The visitor was given a box of pizza with a drink, or a present, and is busy with it.
/// </summary>
[RegisterComponent, Access(typeof(StationVisitorTreatSystem))]
public sealed partial class StationVisitorTreatComponent : Component
{
    public TreatStage Stage;
    public EntityUid? Box;
    public EntityUid? Pizza;
    public EntityUid? Knife;
    public EntityUid? Drink;
    public EntityUid? Present;
    public string? Slice;
    public int Eaten;
    public TimeSpan? Until;
}

public enum TreatStage : byte
{
    Unwrap,
    Open,
    Cut,
    Eat,
    Drink,
    Tidy,
}

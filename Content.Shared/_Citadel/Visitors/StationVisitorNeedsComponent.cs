namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Hunger, thirst, rest, company, and the short trip a visitor is on.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorNeedsComponent : Component
{
    [DataField]
    public int Credits;

    [DataField]
    public bool WantDrink;

    [DataField]
    public bool Vended;

    [DataField]
    public EntityUid? Machine;

    [DataField]
    public EntityUid? BoughtItem;

    [DataField]
    public EntityUid? Chair;

    [DataField]
    public EntityUid? TalkPartner;

    [DataField]
    public bool TalkLead;

    [DataField]
    public string? WantedItem;

    [DataField]
    public TimeSpan WaitUntil;

    [DataField]
    public TimeSpan StandingSince;

    [DataField]
    public TimeSpan LastCompany;

    [DataField]
    public TimeSpan RestUntil;

    [DataField]
    public bool Talked;

    [DataField]
    public TimeSpan AlertUntil;

    [DataField]
    public TimeSpan ErpSeenUntil;

    [DataField]
    public TimeSpan NextArousalCheck;

    public Dictionary<EntityUid, TimeSpan> FailedMachines = new();

    /// <summary>
    /// Carried food and drinks this visitor already failed to consume.
    /// </summary>
    public HashSet<EntityUid> RefusedItems = new();

    public float MealVolume = -1f;

    public TimeSpan NextMeal;

    public TimeSpan UndressedSince;

    public bool ClothesPassive;

    public EntityUid? ClothesItem;

    /// <summary>
    /// The order monitor the visitor walks to.
    /// </summary>
    public EntityUid? OrderMonitor;

    /// <summary>
    /// Food in sight the visitor walks to.
    /// </summary>
    public EntityUid? MealItem;

    /// <summary>
    /// A crate, a fridge, or a bag the food lies in.
    /// </summary>
    public EntityUid? MealHolder;

    /// <summary>
    /// An empty vessel to fill with water, where it lies, and the sink for it.
    /// </summary>
    public EntityUid? Cup;
    public EntityUid? CupHolder;
    public EntityUid? Sink;
    public TimeSpan? SinkUntil;
}

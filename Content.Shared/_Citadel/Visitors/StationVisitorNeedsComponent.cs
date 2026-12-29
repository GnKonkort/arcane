using Robust.Shared.Map;

namespace Content.Shared._Citadel.Visitors;

public enum StationVisitorChoice : byte
{
    None,
    Food,
    Drink,
    Rest,
    Social,
    Clothes,
}

/// <summary>
/// Hunger, thirst, rest, company, and the short trip a visitor is on.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorNeedsComponent : Component
{
    [DataField]
    public int Credits;

    [DataField]
    public bool Seeking;

    [DataField]
    public bool WantDrink;

    [DataField]
    public bool Vended;

    [DataField]
    public StationVisitorChoice Choice;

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
    public TimeSpan NextSearch;

    [DataField]
    public TimeSpan NextChoice;

    [DataField]
    public TimeSpan WaitUntil;

    [DataField]
    public TimeSpan StandingSince;

    [DataField]
    public TimeSpan LastCompany;

    [DataField]
    public TimeSpan RestUntil;

    [DataField]
    public TimeSpan TalkUntil;

    [DataField]
    public TimeSpan NextRestTry;

    [DataField]
    public TimeSpan AlertUntil;

    [DataField]
    public TimeSpan ErpSeenUntil;

    [DataField]
    public TimeSpan NextArousalCheck;

    [DataField]
    public bool SpokeNoSeat;

    public Dictionary<EntityUid, TimeSpan> FailedMachines = new();

    /// <summary>
    /// Carried food and drinks this visitor already failed to consume.
    /// </summary>
    public HashSet<EntityUid> RefusedItems = new();

    public float MealVolume = -1f;

    public TimeSpan NextMeal;

    public EntityCoordinates? ThreatPlace;

    public TimeSpan UndressedSince;

    public TimeSpan NextClothesSearch;

    public bool ClothesPassive;

    public EntityUid? ClothesItem;

    public TimeSpan ClothesTripUntil;
}

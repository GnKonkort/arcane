using Robust.Shared.Map;

namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// A visitor who noticed dirt on the body or on worn clothes, and the wash they are in the middle of.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorHygieneComponent : Component
{
    /// <summary>
    /// When the visitor starts looking for a wash. Zero means the dirt has not been noticed yet.
    /// </summary>
    [ViewVariables]
    public TimeSpan ReactAt;

    [ViewVariables]
    public EntityUid? Shower;

    [ViewVariables]
    public EntityUid? Machine;

    [ViewVariables]
    public EntityUid? Soap;

    /// <summary>
    /// Soap picked up from the floor, put back after scrubbing.
    /// </summary>
    [ViewVariables]
    public bool SoapBorrowed;

    [ViewVariables]
    public EntityCoordinates SoapHome;

    [ViewVariables]
    public bool ShowerStarted;

    /// <summary>
    /// The shower visit of this wash is finished, so the next walk is back to the machine.
    /// </summary>
    [ViewVariables]
    public bool Showered;

    [ViewVariables]
    public TimeSpan WashUntil;

    [ViewVariables]
    public TimeSpan NextTurn;

    [ViewVariables]
    public TimeSpan PrivacyUntil;

    /// <summary>
    /// When the wait for a free shower gives up. Zero means the visitor is not waiting.
    /// </summary>
    [ViewVariables]
    public TimeSpan QueueUntil;

    [ViewVariables]
    public EntityUid? QueueBeacon;

    /// <summary>
    /// Clothes taken off for the wash, and the slot each one came from.
    /// </summary>
    [ViewVariables]
    public List<EntityUid> HeldClothes = new();

    [ViewVariables]
    public Dictionary<EntityUid, string> HeldSlots = new();

    /// <summary>
    /// Own clothes left in <see cref="Machine"/> until the wash ends.
    /// </summary>
    [ViewVariables]
    public List<EntityUid> InMachine = new();
}

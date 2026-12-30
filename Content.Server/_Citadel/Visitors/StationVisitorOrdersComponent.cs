using Robust.Shared.Map;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Everything a visitor has ordered and where it waits for it.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorOrdersComponent : Component
{
    [ViewVariables]
    public List<VisitorOrder> Open = new();

    /// <summary>
    /// Delivered food and drinks the visitor has not started on yet.
    /// </summary>
    [ViewVariables]
    public List<EntityUid> Served = new();

    /// <summary>
    /// True from the first order until the visitor has finished with all of them.
    /// </summary>
    [ViewVariables]
    public bool Dining;

    [ViewVariables]
    public EntityUid? Monitor;

    /// <summary>
    /// The bar or cafeteria beacon the visitor waits at, or the monitor when there is none.
    /// </summary>
    [ViewVariables]
    public EntityUid? Place;

    [ViewVariables]
    public EntityUid? Seat;

    /// <summary>
    /// A spot nearby where the visitor stretches its legs before it returns to its seat.
    /// </summary>
    [ViewVariables]
    public EntityCoordinates? Stroll;

    [ViewVariables]
    public TimeSpan StrollUntil;

    [ViewVariables]
    public TimeSpan NextStroll;

    /// <summary>
    /// The visitor is at its place now, so it may chat.
    /// </summary>
    [ViewVariables]
    public bool Settled;

    [ViewVariables]
    public TimeSpan NextOrder;

    /// <summary>
    /// At least one item arrived since the visitor began to wait.
    /// </summary>
    [ViewVariables]
    public bool Delivered;

    /// <summary>
    /// Orders made without a long pause between them.
    /// </summary>
    [ViewVariables]
    public int Rounds;

    /// <summary>
    /// Glasses and plates that are left at the table instead of being carried away.
    /// </summary>
    public HashSet<EntityUid> Glasses = new();

    public HashSet<string> Plates = new();
}

public sealed class VisitorOrder
{
    public int Id;
    public bool Drink;

    /// <summary>
    /// A reagent for a drink, an entity prototype for a dish.
    /// </summary>
    public string Item = string.Empty;

    public string Name = string.Empty;
    public EntityUid Station;
    public TimeSpan Expires;

    /// <summary>
    /// This is the reason for the visit, so the delivery finishes it.
    /// </summary>
    public bool ForVisit;
}

namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// A monitor where visitors order food and drinks. Players do not order here.
/// </summary>
[RegisterComponent]
public sealed partial class VisitorOrderMonitorComponent : Component;

/// <summary>
/// A monitor for the crew that lists all open orders of the station, either dishes or drinks.
/// </summary>
[RegisterComponent]
public sealed partial class VisitorOrderListComponent : Component
{
    /// <summary>
    /// True for the bartender, false for the cook.
    /// </summary>
    [DataField]
    public bool Drinks;

    public TimeSpan NextPrint;

    /// <summary>
    /// Sum of the prices in the last sent state. Prices follow the popularity of the station.
    /// </summary>
    public int ShownPrice;
}

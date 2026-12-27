using Content.Server.StationEvents.Events;

namespace Content.Server._Citadel.Visitors;

[RegisterComponent, Access(typeof(StationVisitorArrivalRule))]
public sealed partial class StationVisitorArrivalRuleComponent : Component
{
}

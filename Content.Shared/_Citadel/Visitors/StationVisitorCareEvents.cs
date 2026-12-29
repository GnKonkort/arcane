namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Raised after a successful injector use so visitors can react to medicine.
/// </summary>
public readonly record struct StationVisitorInjectedEvent(EntityUid User, EntityUid Target);

/// <summary>
/// Raised after an item is stripped from someone so visitors can protest.
/// </summary>
public readonly record struct StationVisitorStrippedEvent(EntityUid User, EntityUid Target);

namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Raised after a successful injection so visitors can react to it. <paramref name="Reagents"/> are the substances that were in the injector.
/// </summary>
public readonly record struct StationVisitorInjectedEvent(EntityUid User, EntityUid Target, List<string> Reagents);

/// <summary>
/// Raised after an item is stripped from someone so visitors can protest.
/// </summary>
public readonly record struct StationVisitorStrippedEvent(EntityUid User, EntityUid Target);

namespace Content.Shared._Citadel.ERP;

/// <summary>
/// Broadcast after a panel interaction so nearby visitors can react.
/// </summary>
public readonly record struct ErpInteractionWitnessEvent(EntityUid User, EntityUid Target, string InteractionId);

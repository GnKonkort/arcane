namespace Content.Shared._Citadel.ERP;

/// <summary>
/// Raised on a body each time an aphrodisiac acts on it, even when it cannot raise the arousal any more.
/// </summary>
[ByRefEvent]
public readonly record struct ArousalReagentEvent;

using Content.Shared._Arcane.Body.Part;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// How long the visitor has been aroused, what it bares, and whom it is about to touch.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorLustComponent : Component
{
    [ViewVariables]
    public TimeSpan NextUpdate;

    [ViewVariables]
    public TimeSpan AphrodisiacUntil;

    [ViewVariables]
    public TimeSpan? HighSince;

    /// <summary>
    /// The visitor shows something on purpose until this time.
    /// </summary>
    [ViewVariables]
    public TimeSpan ExposedUntil;

    /// <summary>
    /// What is still being bared.
    /// </summary>
    [ViewVariables]
    public ErpBodyPartType? Baring;

    [ViewVariables]
    public TimeSpan NextFlash;

    [ViewVariables]
    public EntityUid? GropeTarget;

    [ViewVariables]
    public TimeSpan NextGrope;

    [ViewVariables]
    public bool Relieving;

    [ViewVariables]
    public TimeSpan NextRelief;

    /// <summary>
    /// When a horny visitor may use a moment alone without much arousal.
    /// </summary>
    [ViewVariables]
    public TimeSpan NextAlone;

    [ViewVariables]
    public TimeSpan NextTouch;

    [ViewVariables]
    public int Misses;
}

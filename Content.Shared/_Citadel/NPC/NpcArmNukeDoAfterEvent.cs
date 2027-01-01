using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.NPC;

/// <summary>
/// Raised on a soldier when it has armed the nuclear bomb.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class NpcArmNukeDoAfterEvent : SimpleDoAfterEvent;

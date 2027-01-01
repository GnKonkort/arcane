using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.NPC;

/// <summary>
/// Raised on a saboteur when it has sent its message from the communications console.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class NpcSabotageDoAfterEvent : SimpleDoAfterEvent;

using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.NPC;

/// <summary>
/// Raised on an NPC medic when it finishes one step of an operation.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class NpcSurgeryDoAfterEvent : SimpleDoAfterEvent;

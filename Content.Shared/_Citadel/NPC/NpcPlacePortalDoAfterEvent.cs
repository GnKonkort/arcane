using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.NPC;

/// <summary>
/// Raised on a visitor traitor when it has finished setting up its portal.
/// </summary>
[Serializable, NetSerializable]
public sealed partial class NpcPlacePortalDoAfterEvent : SimpleDoAfterEvent;

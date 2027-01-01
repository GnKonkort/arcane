using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Calls;

/// <summary>
/// The part of the communications console that hires help. Consoles that belong to no station do not have it.
/// </summary>
[Serializable, NetSerializable]
public sealed class StationCallsState(Dictionary<string, int> accounts, List<StationCallInfo> active)
{
    public readonly Dictionary<string, int> Accounts = accounts;

    /// <summary>
    /// Teams that are on the station now, the oldest first. There can be several of a kind.
    /// </summary>
    public readonly List<StationCallInfo> Active = active;
}

[Serializable, NetSerializable]
public sealed class StationCallInfo(string call, TimeSpan until, int able, int total, int arriving)
{
    public readonly string Call = call;
    public readonly TimeSpan Until = until;

    /// <summary>
    /// Members who are alive and still at work.
    /// </summary>
    public readonly int Able = able;
    public readonly int Total = total;

    /// <summary>
    /// Members who have not stepped out of the teleport yet.
    /// </summary>
    public readonly int Arriving = arriving;
}

[Serializable, NetSerializable]
public sealed class StationCallMessage(string call, string account) : BoundUserInterfaceMessage
{
    public readonly string Call = call;
    public readonly string Account = account;
}

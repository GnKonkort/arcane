using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

[Serializable, NetSerializable]
public sealed class StationVisitorReputationEntry
{
    public int Id { get; }
    public string Name { get; }
    public string Job { get; }
    public int Reputation { get; }
    public bool Present { get; }

    /// <summary>
    /// The level of acquaintance in words.
    /// </summary>
    public string Rank { get; }

    /// <summary>
    /// What the opinion comes from, the latest first. Empty for a stranger.
    /// </summary>
    public string Reasons { get; }
    public bool CanRecall { get; }

    public StationVisitorReputationEntry(int id, string name, string job, int reputation, bool present, bool canRecall, string rank, string reasons)
    {
        Id = id;
        Name = name;
        Job = job;
        Reputation = reputation;
        Present = present;
        CanRecall = canRecall;
        Rank = rank;
        Reasons = reasons;
    }
}

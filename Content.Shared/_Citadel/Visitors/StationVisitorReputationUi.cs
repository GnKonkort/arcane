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
    public bool CanRecall { get; }

    public StationVisitorReputationEntry(int id, string name, string job, int reputation, bool present, bool canRecall)
    {
        Id = id;
        Name = name;
        Job = job;
        Reputation = reputation;
        Present = present;
        CanRecall = canRecall;
    }
}

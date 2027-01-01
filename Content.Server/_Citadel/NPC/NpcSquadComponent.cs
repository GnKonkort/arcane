using Robust.Shared.Map;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Lets an NPC join a squad with friendly NPCs that have this component too.
/// </summary>
[RegisterComponent]
public sealed partial class NpcSquadMemberComponent : Component
{
    /// <summary>
    /// How close another member must be, in plain sight, to team up.
    /// </summary>
    [DataField]
    public float JoinRange = 8f;

    /// <summary>
    /// The NPC leaves the squad when its leader is farther than this. Does not apply during an attack.
    /// </summary>
    [DataField]
    public float LeaveRange = 25f;

    /// <summary>
    /// The NPC catches up with the leader when farther than this.
    /// </summary>
    [DataField]
    public float FollowRange = 5f;

    [ViewVariables]
    public NpcSquad? Squad;

    /// <summary>
    /// After a failed path the NPC does not try to walk to the squad's goal until this time.
    /// </summary>
    [ViewVariables]
    public TimeSpan NextMove;
}

/// <summary>
/// NPCs that share one task. The first member leads.
/// </summary>
public sealed class NpcSquad
{
    [ViewVariables]
    public readonly List<EntityUid> Members = new();

    [ViewVariables]
    public NpcSquadOrder Order = NpcSquadOrder.Follow;

    /// <summary>
    /// The enemy of the current attack.
    /// </summary>
    [ViewVariables]
    public EntityUid? Target;

    /// <summary>
    /// Where a member last saw the enemy.
    /// </summary>
    [ViewVariables]
    public EntityCoordinates TargetSpot;

    [ViewVariables]
    public TimeSpan TargetSeen;

    [ViewVariables]
    public EntityUid Leader => Members[0];

    /// <summary>
    /// The squad roams the station looking for enemies instead of staying where it is.
    /// </summary>
    [ViewVariables]
    public bool Raid;

    /// <summary>
    /// Where the leader of a raid goes now.
    /// </summary>
    [ViewVariables]
    public EntityCoordinates? RaidSpot;

    [ViewVariables]
    public TimeSpan RaidSpotUntil;

    [ViewVariables]
    public TimeSpan NextRaidMove;

    /// <summary>
    /// How close the leader has to come to <see cref="RaidSpot"/>.
    /// </summary>
    [ViewVariables]
    public float RaidRange = 3f;

    /// <summary>
    /// A raid with a goal goes there and guards it instead of roaming.
    /// </summary>
    [ViewVariables]
    public EntityUid? Goal;

    /// <summary>
    /// The rest of the way to the goal, and the leader it was found for.
    /// </summary>
    [ViewVariables]
    public Queue<EntityCoordinates> Route = new();

    [ViewVariables]
    public EntityUid? RouteLeader;

    /// <summary>
    /// The next search for a way. It covers the whole station.
    /// </summary>
    [ViewVariables]
    public TimeSpan NextRoute;

    /// <summary>
    /// The leader waits for the others until this time at the longest.
    /// </summary>
    [ViewVariables]
    public TimeSpan? WaitUntil;

    /// <summary>
    /// How far the leader may stray from the goal once it is there.
    /// </summary>
    [ViewVariables]
    public float GuardRange;

    /// <summary>
    /// Walks in a row that did not reach their place.
    /// </summary>
    [ViewVariables]
    public int FailedWalks;

    /// <summary>
    /// No way to the goal was open, so the squad forces doors and breaks through.
    /// </summary>
    [ViewVariables]
    public bool Breaching;

    /// <summary>
    /// Beacons of the last visited places, oldest first.
    /// </summary>
    [ViewVariables]
    public Queue<EntityUid> Visited = new();
}

public enum NpcSquadOrder : byte
{
    /// <summary>
    /// Stay near the leader.
    /// </summary>
    Follow,

    /// <summary>
    /// Go where the enemy was last seen.
    /// </summary>
    Attack,
}

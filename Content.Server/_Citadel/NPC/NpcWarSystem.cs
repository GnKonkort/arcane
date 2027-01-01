using System.Linq;
using Content.Goobstation.Shared.SpecialAnimation;
using Content.Server.Access.Systems;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Chat.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Server.Nuke;
using Content.Server.RoundEnd;
using Content.Server.Shuttles.Components;
using Content.Shared._Citadel.NPC;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nuke;
using Content.Shared.Physics;
using Content.Shared.Pinpointer;
using Content.Shared.Station;
using Content.Shared.Tag;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// The war that a saboteur declares: the announcement, the drop pods, and the bomb. It does not use the nuclear
/// operatives game rule. The squads walk by themselves, this system only gives them the bomb as their goal.
/// </summary>
public sealed class NpcWarSystem : EntitySystem
{
    private const int InfantryPerPod = 3;
    private const int ZoneRadius = 9;
    private const float PodDistance = 3f;
    private const float BreathablePressure = 50f;
    private const float ArmRange = 3f;

    private const string DepartureBeacon = "station-beacon-evac";
    private const float GuardRange = 6f;

    private static readonly string[] Zones = ["station-beacon-arrivals", DepartureBeacon];
    private static readonly ProtoId<TagPrototype> DepartureDock = "DockEmergency";
    private static readonly EntProtoId PodMarker = "NpcSyndicatePodMarker";
    private static readonly EntProtoId Mech = "MechGygaxNpc";
    private static readonly EntProtoId Disk = "NpcNukeDisk";
    private static readonly EntProtoId[] Gunners = ["MobGorlexNpcDrozd", "MobGorlexNpcBulldog", "MobGorlexNpcC20r"];
    private static readonly EntProtoId[] Brawlers = ["MobGorlexNpcBrawlerShield", "MobGorlexNpcBrawlerDouble"];
    private static readonly EntProtoId Medic = "MobGorlexNpcMedic";
    private static readonly ProtoId<AccessGroupPrototype> Access = "AllAccess";

    private static readonly SoundSpecifier WarSound = new SoundPathSpecifier("/Audio/Announcements/war.ogg");
    private static readonly SoundSpecifier KeypadSound = new SoundPathSpecifier("/Audio/Machines/Nuke/general_beep.ogg");

    /// <summary>
    /// How long the pod prototypes play until the last one of them, the open pod.
    /// </summary>
    private static readonly TimeSpan FallTime = TimeSpan.FromSeconds(9.55);
    private static readonly TimeSpan GatherTime = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan ArmTime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ArmRetry = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.5);
    public static readonly TimeSpan LandingDelay = TimeSpan.FromMinutes(5);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly AccessSystem _access = default!;
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcInternalsSystem _internals = default!;
    [Dependency] private readonly NpcMechSystem _mechs = default!;
    [Dependency] private readonly NpcSquadSystem _squads = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly NukeSystem _nukes = default!;
    [Dependency] private readonly RoundEndSystem _roundEnd = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedSpecialAnimationSystem _animations = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<NpcSquadMemberComponent, NpcArmNukeDoAfterEvent>(OnArmed);
        SubscribeLocalEvent<NukeExplodedEvent>(OnExploded);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _nextCheck)
            return;

        _nextCheck = now + CheckInterval;
        var wars = new List<Entity<NpcWarComponent>>();
        var query = EntityQueryEnumerator<NpcWarComponent>();
        while (query.MoveNext(out var uid, out var war))
        {
            wars.Add((uid, war));
        }

        foreach (var ent in wars)
        {
            if (!ent.Comp.Landed && now >= ent.Comp.LandAt)
                Land(ent);

            foreach (var pod in ent.Comp.Pods.Where(pod => now >= pod.OpensAt).ToArray())
            {
                ent.Comp.Pods.Remove(pod);
                OpenPod(ent, pod);
            }

            UpdateBomb(ent);
        }
    }

    public bool IsAtWar(EntityUid station)
    {
        return HasComp<NpcWarComponent>(station);
    }

    /// <summary>
    /// True once the first soldiers are on the station.
    /// </summary>
    public bool HasLanded(EntityUid station)
    {
        return TryComp<NpcWarComponent>(station, out var war) && war.Squads.Count > 0;
    }

    public EntityUid? GetBomb(EntityUid station)
    {
        return TryComp<NpcWarComponent>(station, out var war) && war.Nuke is { } nuke && !TerminatingOrDeleted(nuke) ? nuke : null;
    }

    /// <summary>
    /// The squad whose leader is the nearest.
    /// </summary>
    public NpcSquad? GetSquad(EntityUid station, EntityUid near)
    {
        if (!TryComp<NpcWarComponent>(station, out var war))
            return null;

        var origin = _transform.GetMapCoordinates(near);
        return war.Squads.Values
            .Where(squad => squad.Members.Count > 0 && !TerminatingOrDeleted(squad.Leader))
            .OrderBy(squad => (_transform.GetMapCoordinates(squad.Leader).Position - origin.Position).Length())
            .FirstOrDefault();
    }

    public bool Declare(EntityUid station)
    {
        if (HasComp<NpcWarComponent>(station))
            return false;

        var war = AddComp<NpcWarComponent>(station);
        war.LandAt = _timing.CurTime + LandingDelay;
        _chat.DispatchGlobalAnnouncement(
            Loc.GetString("npc-war-announcement-declared", ("minutes", (int) LandingDelay.TotalMinutes)),
            Loc.GetString("comms-console-announcement-title-nukie"),
            true,
            WarSound,
            Color.Red);
        _animations.PlayAnimationFiltered(new SpriteSpecifier.Rsi(new ResPath("/Textures/Objects/Tools/Decoys/commander_decoy.rsi"), "cballoon"), Filter.Broadcast(), "NukeOpsWarAnimation");
        Log.Info($"war declared on {ToPrettyString(station)}");
        return true;
    }

    /// <summary>
    /// Brings the landing forward.
    /// </summary>
    public bool LandNow(EntityUid station)
    {
        if (!TryComp<NpcWarComponent>(station, out var war) || war.Landed)
            return false;

        war.LandAt = _timing.CurTime;
        return true;
    }

    #region Landing

    private void Land(Entity<NpcWarComponent> ent)
    {
        ent.Comp.Landed = true;
        ent.Comp.Nuke = FindBomb(ent);
        for (var zone = 0; zone < Zones.Length; zone++)
        {
            if (FindZone(ent, Zones[zone]) is not { } beacon)
            {
                Log.Warning($"no place on {ToPrettyString(ent)} for landing zone {Zones[zone]}");
                continue;
            }

            var loads = GetLoads();
            var spots = FindSpots(beacon, loads.Count);
            for (var i = 0; i < loads.Count; i++)
            {
                var place = spots[i % spots.Count];
                SpawnAtPosition(PodMarker, place);
                ent.Comp.Pods.Add(new NpcWarPod { Place = place, OpensAt = _timing.CurTime + FallTime, Zone = zone, Units = loads[i] });
            }

            _debug.LogAction(beacon, "war-landing", ent.Comp.Nuke, $"zone={Zones[zone]} pods={loads.Count}");
        }

        _chat.DispatchStationAnnouncement(ent, Loc.GetString("npc-war-announcement-landing"), Loc.GetString("npc-invasion-announcement-sender"), colorOverride: Color.Red);
    }

    /// <summary>
    /// The same people as in the last wave of the portal, and a mech in a pod of its own.
    /// </summary>
    private List<List<EntProtoId>> GetLoads()
    {
        var people = new List<EntProtoId> { Medic };
        for (var i = 0; i < 5; i++)
        {
            people.Add(_random.Pick(Gunners));
        }

        for (var i = 0; i < 3; i++)
        {
            people.Add(_random.Pick(Brawlers));
        }

        _random.Shuffle(people);
        var loads = people.Chunk(InfantryPerPod).Select(chunk => chunk.ToList()).ToList();
        loads.Add([Mech]);
        return loads;
    }

    private void OpenPod(Entity<NpcWarComponent> ent, NpcWarPod pod)
    {
        foreach (var unit in pod.Units)
        {
            if (!pod.Place.IsValid(EntityManager))
                return;

            var soldier = SpawnAtPosition(unit, pod.Place);
            GiveCodes(soldier);

            // The mech opens doors with the codes of its pilot.
            if (_mechs.Crew(soldier) is { } pilot)
                GiveCodes(pilot);

            if (ent.Comp.Squads.TryGetValue(pod.Zone, out var squad))
            {
                _squads.AddMember(squad, soldier);
            }
            else
            {
                squad = _squads.CreateRaid(soldier);
                squad.Goal = ent.Comp.Nuke;
                ent.Comp.Squads[pod.Zone] = squad;
            }

            squad.NextRaidMove = _timing.CurTime + GatherTime;
            _debug.LogAction(soldier, "war-arrival", ent.Comp.Nuke, $"zone={pod.Zone}");
        }
    }

    private void GiveCodes(EntityUid soldier)
    {
        EnsureComp<AccessComponent>(soldier);
        _access.TryAddGroups(soldier, [Access]);
        _npc.SetBlackboard(soldier, NPCBlackboard.NavInteract, true);
        _internals.GiveTank(soldier);
    }

    private EntityUid? FindBomb(EntityUid station)
    {
        var query = EntityQueryEnumerator<NukeComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (_stations.GetOwningStation(uid) == station)
                return uid;
        }

        return null;
    }

    /// <summary>
    /// The middle of the zone. A station without one gets its squad at a random other beacon.
    /// </summary>
    private EntityUid? FindZone(EntityUid station, string zone)
    {
        var right = new List<EntityUid>();
        var other = new List<EntityUid>();
        var query = EntityQueryEnumerator<NavMapBeaconComponent>();
        while (query.MoveNext(out var uid, out var beacon))
        {
            if (_stations.GetOwningStation(uid) == station && beacon.DefaultText is { } text)
                (text.Id == zone ? right : other).Add(uid);
        }

        // Not every map has the beacon, but the emergency shuttle docks somewhere on all of them.
        if (right.Count == 0 && zone == DepartureBeacon)
        {
            var docks = EntityQueryEnumerator<PriorityDockComponent>();
            while (docks.MoveNext(out var uid, out var dock))
            {
                if (dock.Tag == DepartureDock && _stations.GetOwningStation(uid) == station)
                    right.Add(uid);
            }
        }

        return right.Count > 0 ? _random.Pick(right) : other.Count > 0 ? _random.Pick(other) : null;
    }

    private List<EntityCoordinates> FindSpots(EntityUid beacon, int count)
    {
        var xform = Transform(beacon);
        var spots = new List<EntityCoordinates>();
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return [xform.Coordinates];

        var center = _maps.LocalToTile(gridUid, grid, xform.Coordinates);
        var free = new List<EntityCoordinates>();
        for (var x = -ZoneRadius; x <= ZoneRadius; x++)
        {
            for (var y = -ZoneRadius; y <= ZoneRadius; y++)
            {
                var tile = center + new Vector2i(x, y);
                if (!_maps.TryGetTileRef(gridUid, grid, tile, out var tileRef) ||
                    tileRef.Tile.IsEmpty ||
                    _turf.IsTileBlocked(tileRef, CollisionGroup.MobMask) ||
                    _atmosphere.GetTileMixture(gridUid, null, tile) is not { Pressure: > BreathablePressure })
                    continue;

                var place = _maps.GridTileToLocal(gridUid, grid, tile);
                if (_examine.InRangeUnOccluded(beacon, place, ZoneRadius * 1.5f))
                    free.Add(place);
            }
        }

        _random.Shuffle(free);
        foreach (var place in free)
        {
            if (spots.Count < count && spots.All(spot => !_transform.InRange(spot, place, PodDistance)))
                spots.Add(place);
        }

        return spots.Count > 0 ? spots : [xform.Coordinates];
    }

    #endregion

    #region Bomb

    private void UpdateBomb(Entity<NpcWarComponent> ent)
    {
        var war = ent.Comp;
        var now = _timing.CurTime;
        if (war.Nuke is not { } nuke || TerminatingOrDeleted(nuke) || !TryComp<NukeComponent>(nuke, out var bomb))
            return;

        // An armed bomb only needs guards around it, otherwise somebody has to stand right next to it.
        foreach (var squad in war.Squads.Values)
        {
            squad.GuardRange = bomb.Status == NukeStatus.ARMED ? GuardRange : 0f;
        }

        if (war.Arming is { Cancelled: false, Completed: false })
        {
            if (now >= war.NextBeep)
            {
                war.NextBeep = now + TimeSpan.FromSeconds(_random.NextFloat(0.5f, 1.2f));
                _audio.PlayPvs(KeypadSound, nuke);
            }

            return;
        }

        war.Arming = null;
        if (now < war.NextArming || bomb.Status is NukeStatus.ARMED or NukeStatus.COOLDOWN)
            return;

        war.NextArming = now + ArmRetry;
        foreach (var squad in war.Squads.Values)
        {
            if (squad.Order != NpcSquadOrder.Follow)
                continue;

            foreach (var member in squad.Members)
            {
                if (HasComp<NpcMechComponent>(member) || !_mobState.IsAlive(member) || !_interaction.InRangeUnobstructed(member, nuke, ArmRange))
                    continue;

                var ev = new NpcArmNukeDoAfterEvent();
                if (!_doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, member, ArmTime, ev, member, nuke) { DistanceThreshold = ArmRange + 1f }))
                    continue;

                war.Arming = CompOrNull<DoAfterComponent>(member)?.DoAfters.Values
                    .FirstOrDefault(action => action.Args.Event is NpcArmNukeDoAfterEvent && !action.Cancelled && !action.Completed);
                _debug.LogAction(member, "nuke-arming", nuke);
                return;
            }
        }
    }

    private void OnArmed(Entity<NpcSquadMemberComponent> ent, ref NpcArmNukeDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } nuke || !TryComp<NukeComponent>(nuke, out var bomb))
            return;

        args.Handled = true;

        // Their own disk stays in the bomb, so the crew can press the button and disarm it the usual way.
        if (!bomb.DiskSlot.HasItem)
        {
            var disk = SpawnNextToOrDrop(Disk, nuke);
            if (!_slots.TryInsert(nuke, SharedNukeComponent.NukeDiskSlotId, disk, null))
                QueueDel(disk);
        }

        _nukes.ArmBomb(nuke);
        _debug.LogAction(ent, "nuke-armed", nuke, $"time={bomb.RemainingTime:0}");
    }

    private void OnExploded(NukeExplodedEvent args)
    {
        var query = EntityQueryEnumerator<NpcWarComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (args.OwningStation is not { } grid || _stations.GetOwningStation(grid) != uid)
                continue;

            _roundEnd.EndRound();
            return;
        }
    }

    #endregion
}

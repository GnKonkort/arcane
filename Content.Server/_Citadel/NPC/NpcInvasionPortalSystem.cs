using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server.Access.Systems;
using Content.Server.Chat.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Maps;
using Content.Shared.NPC.Systems;
using Content.Shared.Physics;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Runs the waves of invasion portals: announces them, lets the soldiers out one by one, and forms their squad.
/// </summary>
public sealed class NpcInvasionPortalSystem : EntitySystem
{
    private const string SyndicateFaction = "Syndicate";

    private static readonly EntProtoId PortalPrototype = "NpcSyndicatePortal";
    private static readonly SoundSpecifier ArrivalSound = new SoundPathSpecifier("/Audio/Effects/teleport_arrival.ogg");
    private static readonly TimeSpan ArrivalPause = TimeSpan.FromSeconds(0.7);

    /// <summary>
    /// The squad waits this long after the last arrival, so everyone can take ammo.
    /// </summary>
    private static readonly TimeSpan GatherTime = TimeSpan.FromSeconds(12);

    [Dependency] private readonly IComponentFactory _factory = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly AccessSystem _access = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcInternalsSystem _internals = default!;
    [Dependency] private readonly NpcSquadSystem _squads = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<NpcInvasionPortalComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<NpcInvasionPortalComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextWave = _timing.CurTime + (ent.Comp.Waves.FirstOrDefault()?.Delay ?? TimeSpan.Zero);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var due = new List<Entity<NpcInvasionPortalComponent>>();
        var query = EntityQueryEnumerator<NpcInvasionPortalComponent>();
        while (query.MoveNext(out var uid, out var portal))
        {
            if (portal.Arriving.Count > 0 ? now >= portal.NextArrival : portal.Wave < portal.Waves.Count && now >= portal.NextWave)
                due.Add((uid, portal));
        }

        foreach (var ent in due)
        {
            if (ent.Comp.Arriving.Count > 0)
                LetNextOut(ent);
            else
                StartWave(ent, ent.Comp.Wave);
        }
    }

    public EntityUid Open(EntityCoordinates place, EntityUid? owner)
    {
        var uid = SpawnAtPosition(PortalPrototype, place);
        if (TryComp<NpcInvasionPortalComponent>(uid, out var portal))
            portal.OpenedBy = owner;

        return uid;
    }

    /// <summary>
    /// Starts a wave at once. The following waves are counted from it.
    /// </summary>
    public bool StartWave(Entity<NpcInvasionPortalComponent> ent, int index)
    {
        if (index < 0 || index >= ent.Comp.Waves.Count)
            return false;

        var wave = ent.Comp.Waves[index];
        ent.Comp.Wave = index + 1;
        if (ent.Comp.Wave < ent.Comp.Waves.Count)
            ent.Comp.NextWave = _timing.CurTime + ent.Comp.Waves[ent.Comp.Wave].Delay;

        ent.Comp.Squad = null;
        ent.Comp.Arriving.Clear();
        ent.Comp.NextArrival = _timing.CurTime;
        foreach (var unit in wave.Units)
        {
            for (var i = 0; i < unit.Amount && unit.Prototypes.Count > 0; i++)
            {
                ent.Comp.Arriving.Enqueue(_random.Pick(unit.Prototypes));
            }
        }

        _chat.DispatchStationAnnouncement(ent, Loc.GetString(wave.Announcement), Loc.GetString("npc-invasion-announcement-sender"), colorOverride: Color.Red);
        Log.Info($"{ToPrettyString(ent)} starts wave {index + 1}");
        return true;
    }

    private void LetNextOut(Entity<NpcInvasionPortalComponent> ent)
    {
        ent.Comp.NextArrival = _timing.CurTime + ArrivalPause;
        var soldier = SpawnAtPosition(ent.Comp.Arriving.Dequeue(), PickArrivalSpot(ent));
        _audio.PlayPvs(ArrivalSound, ent);
        GiveCodes(soldier, ent.Comp);
        _internals.GiveTank(soldier);

        if (ent.Comp.Squad == null)
        {
            ent.Comp.Squad = _squads.CreateRaid(soldier);
            if (ent.Comp.OpenedBy is { } owner && !TerminatingOrDeleted(owner))
            {
                GiveCodes(owner, ent.Comp);
                _squads.AddMember(ent.Comp.Squad, owner);
            }
        }
        else
        {
            _squads.AddMember(ent.Comp.Squad, soldier);
        }

        ent.Comp.Squad.NextRaidMove = _timing.CurTime + GatherTime;
        _debug.LogAction(soldier, "invasion-arrival", ent, $"wave={ent.Comp.Wave} left={ent.Comp.Arriving.Count}");
    }

    private void GiveCodes(EntityUid soldier, NpcInvasionPortalComponent portal)
    {
        EnsureComp<AccessComponent>(soldier);
        _access.TrySetTags(soldier, portal.Access);
        _npc.SetBlackboard(soldier, NPCBlackboard.NavInteract, true);
    }

    private EntityCoordinates PickArrivalSpot(EntityUid portal)
    {
        var xform = Transform(portal);
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return xform.Coordinates;

        var center = _maps.LocalToTile(gridUid, grid, xform.Coordinates);
        var free = new List<Vector2i>();
        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                var tile = center + new Vector2i(x, y);
                if (_maps.TryGetTileRef(gridUid, grid, tile, out var tileRef) &&
                    !tileRef.Tile.IsEmpty &&
                    !_turf.IsTileBlocked(tileRef, CollisionGroup.Impassable | CollisionGroup.HighImpassable | CollisionGroup.MidImpassable))
                    free.Add(tile);
            }
        }

        return free.Count > 0 ? _maps.GridTileToLocal(gridUid, grid, _random.Pick(free)) : xform.Coordinates;
    }

    /// <summary>
    /// The nearest portal of the NPC's side.
    /// </summary>
    public bool TryFindPortal(EntityUid npc, float range, [NotNullWhen(true)] out Entity<NpcInvasionPortalComponent>? found)
    {
        found = null;
        if (!_factions.IsMember(npc, SyndicateFaction))
            return false;

        var origin = _transform.GetMapCoordinates(npc);
        var query = EntityQueryEnumerator<NpcInvasionPortalComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var portal, out var xform))
        {
            var place = _transform.GetMapCoordinates(uid, xform);
            var distance = (place.Position - origin.Position).Length();
            if (place.MapId != origin.MapId || distance > range)
                continue;

            range = distance;
            found = (uid, portal);
        }

        return found != null;
    }

    /// <summary>
    /// The box that holds rounds with one of these tags.
    /// </summary>
    public EntProtoId? GetAmmoBox(NpcInvasionPortalComponent portal, IReadOnlySet<string> rounds)
    {
        foreach (var box in portal.AmmoBoxes)
        {
            if (_proto.TryIndex(box, out var proto) &&
                proto.TryGetComponent<BallisticAmmoProviderComponent>(out var ammo, _factory) &&
                ammo.Whitelist?.Tags is { } tags &&
                tags.Any(tag => rounds.Contains(tag)))
                return box;
        }

        return null;
    }
}

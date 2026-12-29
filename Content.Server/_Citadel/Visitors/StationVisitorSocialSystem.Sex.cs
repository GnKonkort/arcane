using System.Threading;
using System.Threading.Tasks;
using Content.Goobstation.Shared.Vehicles;
using Content.Server._Arcane.NpcSleep;
using Content.Server._Citadel.NPC;
using Content.Server.Atmos.EntitySystems;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Pathfinding;
using Content.Shared._Arcane.ERP;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Atmos;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Humanoid;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

public sealed partial class StationVisitorSocialSystem
{
    private const float SexArriveRange = 1.1f;
    private const float SexMoveRange = 0.7f;
    private const float SexUsualMoveRange = 1.2f;
    private const int SexSearchTries = 10;
    private static readonly TimeSpan SexWalkTimeout = TimeSpan.FromSeconds(45);

    [Dependency] private readonly NpcInventorySystem _npcInventory = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly PathfindingSystem _pathfinding = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;

    private readonly Dictionary<EntityUid, SpotSearch> _spotSearches = new();

    private bool ErpAllowed(EntityUid uid)
    {
        return !TryComp<ErpStatusComponent>(uid, out var status) || status.Preference != ErpPreference.No;
    }

    public bool CanTakePartInSex(EntityUid uid)
    {
        return TryComp<HumanoidAppearanceComponent>(uid, out var humanoid)
            && humanoid.Age >= 21
            && ErpAllowed(uid);
    }

    /// <summary>
    /// Starts the existing visitor pairing and sends both to a room tile when that tile is private.
    /// </summary>
    public bool TryBeginRoomSex(EntityUid uid, EntityUid partner, EntityCoordinates spot)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<StationVisitorComponent>(partner, out var other)
            || !TryComp<StationVisitorSocialComponent>(partner, out var partnerSocial))
            return false;

        if (visitor.Leaving || other.Leaving || social.Busy || partnerSocial.Busy || social.Hostile || partnerSocial.Hostile)
            return false;

        if (!CanTakePartInSex(uid) || !CanTakePartInSex(partner))
            return false;

        if (IsHeld(uid) || IsHeld(partner))
            return false;

        var chance = social.Horny || partnerSocial.Horny ? 0.75f : 0.45f;
        if (!_random.Prob(chance))
            return false;

        if (!_personality.IsPrivate(uid, _transform.ToMapCoordinates(spot), partner))
            return false;

        BeginSex(uid, visitor, social, partner, partnerSocial);
        if (social.SexPhase == StationVisitorSexPhase.None)
            return false;

        _spotSearches.Remove(uid);
        _spotSearches.Remove(partner);
        BeginWalk(uid, visitor, social, spot);
        BeginWalk(partner, other, partnerSocial, spot);
        return true;
    }

    public bool AcceptsPlayerInvite(EntityUid visitor, EntityUid player)
    {
        if (!CanTakePartInSex(visitor) || !CanTakePartInSex(player))
            return false;

        if (!TryComp<StationVisitorSocialComponent>(visitor, out var social) || social.Hostile || social.Busy)
            return false;

        return social.Horny || GetReputation(social, player) > StationVisitorReputation.AcceptErp;
    }

    /// <summary>
    /// True while a visitor walks to the shared sex spot and nothing else holds them.
    /// </summary>
    public bool TryGetSexWalk(EntityUid uid, out EntityCoordinates? spot)
    {
        spot = null;
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (social.SexPhase != StationVisitorSexPhase.Walking || social.SexArrived || social.SexSpot is not { } target)
            return false;

        if (HeldByOther(uid, social))
            return false;

        spot = target;
        return true;
    }

    private bool HeldByOther(EntityUid uid, StationVisitorSocialComponent social)
    {
        return social.TalkUser != null || social.ErpPartner != null || social.WatchTarget != null || HasOpenErpPanel(uid);
    }

    private void StartSexWalk(
        EntityUid uid,
        StationVisitorComponent visitor,
        StationVisitorSocialComponent social,
        EntityUid partner,
        StationVisitorComponent other,
        StationVisitorSocialComponent partnerSocial)
    {
        var deadline = _timing.CurTime + SexWalkTimeout;
        PrepareWalker(uid, visitor, social, partner, deadline);
        PrepareWalker(partner, other, partnerSocial, uid, deadline);

        var search = new SpotSearch();
        FindSexSpot(uid, search);
    }

    private void FindSexSpot(EntityUid uid, SpotSearch search)
    {
        var xform = Transform(uid);
        var beds = new List<EntityCoordinates>();
        foreach (var bed in _lookup.GetEntitiesInRange<StrapComponent>(xform.Coordinates, 16f))
        {
            var id = MetaData(bed).EntityPrototype?.ID ?? string.Empty;
            if (!id.Contains("Bed", StringComparison.OrdinalIgnoreCase) || bed.Comp.BuckledEntities.Count > 0)
                continue;

            var bedXform = Transform(bed);
            if (bedXform.GridUid != xform.GridUid || !xform.Coordinates.TryDistance(EntityManager, bedXform.Coordinates, out var dist) || dist < 3f)
                continue;

            if (TryNeighbor(bedXform.Coordinates, out var beside))
                beds.Add(beside);
        }

        _random.Shuffle(beds);
        search.Candidates.AddRange(beds.GetRange(0, Math.Min(2, beds.Count)));
        _spotSearches[uid] = search;
        NextSpotCandidate(uid, search);
    }

    private void PrepareWalker(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, EntityUid partner, TimeSpan deadline)
    {
        _needs.AbandonTrip(uid);
        _mind.ReleaseForSex(uid);
        social.PersonalityTarget = null;
        social.FleeUntil = TimeSpan.Zero;
        social.WatchTarget = null;

        if (TryComp<BuckleComponent>(uid, out var buckle) && buckle.BuckledTo is { } strap && !HasComp<VehicleComponent>(strap))
            _buckle.TryUnbuckle(uid, uid, popup: false);

        visitor.SitUntil = TimeSpan.Zero;
        visitor.ListenUntil = TimeSpan.Zero;
        visitor.FollowTarget = null;
        visitor.TravelTarget = null;

        social.Busy = true;
        social.Partner = partner;
        social.Lines.Clear();
        social.Topic = "Sex";
        social.SexPhase = StationVisitorSexPhase.Searching;
        social.SexSpot = null;
        social.SexArrived = false;
        social.SexSyncAt = TimeSpan.Zero;
        social.BusyUntil = deadline;
        HaltWalker(uid);
        _visitors.SyncVisitor(uid);
    }

    private void UpdateSex(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (visitor.Leaving
            || visitor.FollowTarget != null
            || social.Partner is not { } partner
            || TerminatingOrDeleted(partner)
            || !_mobState.IsAlive(partner)
            || !TryComp<StationVisitorSocialComponent>(partner, out var partnerSocial)
            || !TryComp<StationVisitorComponent>(partner, out var other)
            || partnerSocial.Partner != uid
            || partnerSocial.SexPhase == StationVisitorSexPhase.None
            || other.Leaving
            || other.FollowTarget != null)
        {
            AbortSex(uid, social);
            return;
        }

        switch (social.SexPhase)
        {
            case StationVisitorSexPhase.Searching:
                if (_timing.CurTime >= social.BusyUntil)
                {
                    AbortSex(uid, social);
                    return;
                }

                if (_spotSearches.TryGetValue(uid, out var search))
                    UpdateSpotSearch(uid, visitor, social, partner, other, partnerSocial, search);
                else if (!_spotSearches.ContainsKey(partner))
                    AbortSex(uid, social);
                return;

            case StationVisitorSexPhase.Walking:
                if (UpdateWalker(uid, visitor, social, xform) && partnerSocial.SexArrived)
                {
                    if (_interaction.InRangeUnobstructed(uid, partner, 1.8f))
                    {
                        if (_personality.IsPrivate(uid, _transform.ToMapCoordinates(xform.Coordinates), partner))
                        {
                            StartTogether(uid, social, partner, partnerSocial);
                            return;
                        }

                        // Somebody came into view while the pair was walking, so they look for another place.
                        foreach (var (walker, state) in new[] { (uid, social), (partner, partnerSocial) })
                        {
                            state.SexPhase = StationVisitorSexPhase.Searching;
                            state.SexSpot = null;
                            state.SexArrived = false;
                            HaltWalker(walker);
                        }

                        visitor.TravelTarget = null;
                        other.TravelTarget = null;
                        FindSexSpot(uid, new SpotSearch());
                        return;
                    }

                    social.SexArrived = false;
                    partnerSocial.SexArrived = false;
                }

                if (_timing.CurTime >= social.BusyUntil)
                {
                    Speak((uid, visitor), Loc.GetString("station-visitor-sex-give-up"));
                    AbortSex(uid, social);
                }

                return;

            case StationVisitorSexPhase.Together:
                if (_timing.CurTime >= social.BusyUntil)
                {
                    AbortSex(uid, social);
                    return;
                }

                if (HeldByOther(uid, social))
                    return;

                HaltWalker(uid);
                if (_timing.CurTime < social.NextLine)
                    return;

                social.NextLine = _timing.CurTime + TimeSpan.FromSeconds(4);
                _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(partner));
                TrySexAction(uid, partner);
                return;
        }
    }

    private bool UpdateWalker(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (social.SexSpot is not { } spot)
            return false;

        if (HeldByOther(uid, social))
            return false;

        var near = xform.Coordinates.TryDistance(EntityManager, spot, out var dist)
            && (dist <= SexArriveRange || (social.SexArrived && dist <= SexArriveRange + 0.6f));
        if (near)
        {
            if (!social.SexArrived || visitor.TravelTarget != null || (TryComp<HTNComponent>(uid, out var awake) && awake.Enabled))
            {
                social.SexArrived = true;
                visitor.TravelTarget = null;
                HaltWalker(uid);
                _visitors.SyncVisitor(uid);
            }

            return true;
        }

        if (!TryComp<HTNComponent>(uid, out var htn) || HasComp<NpcSleepingComponent>(uid))
            return false;

        var lost = social.SexArrived
            || !Nullable.Equals(visitor.TravelTarget, spot)
            || !htn.Enabled
            || !htn.Blackboard.TryGetValue<EntityCoordinates>("VisitorMoveTarget", out var published, EntityManager)
            || !published.Equals(spot);

        if (!lost || _timing.CurTime < social.SexSyncAt)
            return false;

        // MoveToOperator drops the key when its move ends, and an unchanged target is not republished.
        social.SexSyncAt = _timing.CurTime + TimeSpan.FromSeconds(0.5);
        DriveWalker(uid, visitor, social, htn, spot);
        return false;
    }

    private void DriveWalker(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, HTNComponent htn, EntityCoordinates spot)
    {
        social.SexArrived = false;
        visitor.TravelTarget = spot;
        visitor.RouteChecked = spot;
        visitor.RouteReady = true;
        htn.Enabled = true;
        htn.Blackboard.SetValue("MovementRange", SexMoveRange);
        htn.Blackboard.SetValue("VisitorMoveTarget", spot);
        visitor.BlackboardReady = false;
        _visitors.SyncVisitor(uid);
    }

    private void HaltWalker(EntityUid uid)
    {
        if (TryComp<HTNComponent>(uid, out var htn))
            htn.Enabled = true;
    }

    private void StartTogether(EntityUid uid, StationVisitorSocialComponent social, EntityUid partner, StationVisitorSocialComponent partnerSocial)
    {
        var until = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(40f, 60f));
        foreach (var state in new[] { social, partnerSocial })
        {
            state.SexPhase = StationVisitorSexPhase.Together;
            state.BusyUntil = until;
        }

        social.NextLine = _timing.CurTime + TimeSpan.FromSeconds(2);
        partnerSocial.NextLine = _timing.CurTime + TimeSpan.FromSeconds(4);
        PrepareClothes(uid, social);
        PrepareClothes(partner, partnerSocial);
    }

    private void AbortSex(EntityUid uid, StationVisitorSocialComponent social)
    {
        var partner = social.Partner;
        EndBusyKeepingLeave(uid, social);
        if (partner is { } other && TryComp<StationVisitorSocialComponent>(other, out var partnerSocial) && partnerSocial.Partner == uid)
            EndBusyKeepingLeave(other, partnerSocial);
    }

    private void EndBusyKeepingLeave(EntityUid uid, StationVisitorSocialComponent social)
    {
        EndBusy(uid, social);
        if (HeldByOther(uid, social) && TryComp<StationVisitorComponent>(uid, out var visitor))
            StopMoving((uid, visitor), social);
    }

    private void ClearSex(EntityUid uid, StationVisitorSocialComponent social)
    {
        _spotSearches.Remove(uid);
        if (social.SexPhase == StationVisitorSexPhase.None)
            return;

        social.SexPhase = StationVisitorSexPhase.None;
        social.SexSpot = null;
        social.SexArrived = false;
        social.SexSyncAt = TimeSpan.Zero;
        if (TryComp<HTNComponent>(uid, out var htn))
        {
            htn.Blackboard.SetValue("MovementRange", SexUsualMoveRange);
            htn.Enabled = true;
        }

        if (TryComp<StationVisitorComponent>(uid, out var visitor))
        {
            visitor.TravelTarget = null;
            visitor.BlackboardReady = false;
            visitor.NextDestination = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(5f, 15f));
        }
    }

    private void UpdateSpotSearch(
        EntityUid uid,
        StationVisitorComponent visitor,
        StationVisitorSocialComponent social,
        EntityUid partner,
        StationVisitorComponent other,
        StationVisitorSocialComponent partnerSocial,
        SpotSearch search)
    {
        if (search.Task == null || !search.Task.IsCompleted)
            return;

#pragma warning disable RA0004
        var path = search.Task.IsFaulted || search.Task.IsCanceled ? null : search.Task.Result;
#pragma warning restore RA0004
        var origin = Transform(uid).Coordinates;

        if (path is { Result: PathResult.Path, Path.Count: > 0 })
        {
            if (search.Stage == SpotStage.Random)
            {
                if (TryPickAlong(origin, path, out var picked) && _personality.IsPrivate(uid, _transform.ToMapCoordinates(picked), partner))
                {
                    search.Spot = picked;
                    CheckSpot(uid, search);
                    return;
                }
            }
            else if (search.Stage == SpotStage.Self && PathLength(path) <= 24f && _personality.IsPrivate(uid, _transform.ToMapCoordinates(search.Spot), partner))
            {
                search.Stage = SpotStage.Partner;
                search.Task = _pathfinding.GetPath(partner, Transform(partner).Coordinates, search.Spot, SexMoveRange, CancellationToken.None, _pathfinding.GetFlags(partner));
                return;
            }
            else if (search.Stage == SpotStage.Partner && PathLength(path) <= 28f && _personality.IsPrivate(uid, _transform.ToMapCoordinates(search.Spot), partner))
            {
                _spotSearches.Remove(uid);
                BeginWalk(uid, visitor, social, search.Spot);
                BeginWalk(partner, other, partnerSocial, search.Spot);
                return;
            }
        }
        else if (search.Stage == SpotStage.Partner && path is { Result: PathResult.Path }
            && _transform.InRange(Transform(partner).Coordinates, search.Spot, SexArriveRange)
            && _personality.IsPrivate(uid, _transform.ToMapCoordinates(search.Spot), partner))
        {
            _spotSearches.Remove(uid);
            BeginWalk(uid, visitor, social, search.Spot);
            BeginWalk(partner, other, partnerSocial, search.Spot);
            return;
        }

        search.Tries++;
        if (search.Tries >= SexSearchTries)
        {
            AbortSex(uid, social);
            return;
        }

        NextSpotCandidate(uid, search);
    }

    private void BeginWalk(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, EntityCoordinates spot)
    {
        social.SexSpot = spot;
        social.SexPhase = StationVisitorSexPhase.Walking;
        social.SexArrived = false;
        social.SexSyncAt = _timing.CurTime + TimeSpan.FromSeconds(0.5);
        if (HeldByOther(uid, social) || !TryComp<HTNComponent>(uid, out var htn) || HasComp<NpcSleepingComponent>(uid))
            return;

        DriveWalker(uid, visitor, social, htn, spot);
    }

    private void NextSpotCandidate(EntityUid uid, SpotSearch search)
    {
        if (search.Candidates.Count > 0)
        {
            search.Spot = search.Candidates[0];
            search.Candidates.RemoveAt(0);
            CheckSpot(uid, search);
            return;
        }

        search.Stage = SpotStage.Random;
        search.Task = _pathfinding.GetRandomPath(uid, 12f, CancellationToken.None, flags: _pathfinding.GetFlags(uid));
    }

    private void CheckSpot(EntityUid uid, SpotSearch search)
    {
        search.Stage = SpotStage.Self;
        search.Task = _pathfinding.GetPath(uid, Transform(uid).Coordinates, search.Spot, SexMoveRange, CancellationToken.None, _pathfinding.GetFlags(uid));
    }

    private bool TryPickAlong(EntityCoordinates origin, PathResultEvent path, out EntityCoordinates spot)
    {
        spot = default;
        var options = new List<EntityCoordinates>();
        var travelled = 0f;
        for (var i = 1; i < path.Path.Count; i++)
        {
            var previous = path.Path[i - 1].Coordinates;
            var current = path.Path[i].Coordinates;
            if (!Exists(current.EntityId) || !previous.TryDistance(EntityManager, current, out var step))
                break;

            travelled += step;
            if (travelled > 14f)
                break;

            if (travelled < 4f || !origin.TryDistance(EntityManager, current, out var away) || away < 3.5f)
                continue;

            if (TryOpenTile(current, out var tile))
                options.Add(tile);
        }

        if (options.Count == 0)
            return false;

        spot = options[_random.Next(options.Count / 2, options.Count)];
        return true;
    }

    private float PathLength(PathResultEvent path)
    {
        var length = 0f;
        for (var i = 1; i < path.Path.Count; i++)
        {
            if (path.Path[i - 1].Coordinates.TryDistance(EntityManager, path.Path[i].Coordinates, out var step))
                length += step;
        }

        return length;
    }

    private bool TryNeighbor(EntityCoordinates coords, out EntityCoordinates tile)
    {
        tile = default;
        if (_transform.GetGrid(coords) is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var origin = _maps.LocalToTile(gridUid, grid, coords);
        foreach (var offset in new[] { Vector2i.Zero, new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) })
        {
            if (TryOpenTile(_maps.GridTileToLocal(gridUid, grid, origin + offset), out tile))
                return true;
        }

        return false;
    }

    private bool TryOpenTile(EntityCoordinates coords, out EntityCoordinates tile)
    {
        tile = default;
        if (_transform.GetGrid(coords) is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var index = _maps.LocalToTile(gridUid, grid, coords);
        if (!_maps.TryGetTileRef(gridUid, grid, index, out var tileRef) || tileRef.Tile.IsEmpty)
            return false;

        if (_turf.IsTileBlocked(gridUid, index, CollisionGroup.Impassable, grid))
            return false;

        foreach (var anchored in _maps.GetAnchoredEntities((gridUid, grid), index))
        {
            if (HasComp<DoorComponent>(anchored))
                return false;
        }

        var air = _atmosphere.GetTileMixture(gridUid, Transform(gridUid).MapUid, index, false);
        if (air == null || air.Pressure < Atmospherics.HazardLowPressure)
            return false;

        tile = _maps.GridTileToLocal(gridUid, grid, index);
        return true;
    }

    private enum SpotStage : byte
    {
        Random,
        Self,
        Partner,
    }

    private sealed class SpotSearch
    {
        public List<EntityCoordinates> Candidates = new();
        public SpotStage Stage;
        public EntityCoordinates Spot;
        public Task<PathResultEvent>? Task;
        public int Tries;
    }
}

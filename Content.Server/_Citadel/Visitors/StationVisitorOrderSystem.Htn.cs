using Content.Goobstation.Shared.Vehicles;
using Content.Shared._Citadel.Visitors;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared.Audio.Jukebox;
using Content.Shared.Bed.Components;
using Content.Shared.Buckle.Components;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Waiting for orders by the bar or in the cafeteria: a seat, a short stroll, some music, and company.
/// </summary>
public sealed partial class StationVisitorOrderSystem
{
    private const float WaitRange = 8f;
    private const float StandRange = 4f;
    private const float SeatReach = 2f;
    private const float SeatSpread = 3f;
    private const float MusicChance = 0.6f;

    public bool WantsWait(EntityUid uid)
    {
        return HasOpen(uid);
    }

    /// <summary>
    /// The visitor sits or stands at its place, so others may talk to it.
    /// </summary>
    public bool IsSettled(EntityUid uid)
    {
        return TryComp<StationVisitorOrdersComponent>(uid, out var orders) && orders.Settled && orders.Open.Count > 0;
    }

    public bool FindWait(EntityUid uid)
    {
        if (!TryComp<StationVisitorOrdersComponent>(uid, out var orders) || orders.Open.Count == 0)
            return false;

        orders.Settled = false;
        if (orders.Stroll is { } stroll)
        {
            _visitors.SetMoveTarget(uid, stroll);
            return true;
        }

        var place = WaitPlace(uid, orders);
        if (_visitors.IsInWheelchair(uid))
        {
            orders.Seat = null;
            StandNear(uid, place);
            return true;
        }

        if (TryComp<BuckleComponent>(uid, out var buckle) && buckle.BuckledTo is { } strap && IsNear(strap, place, WaitRange))
        {
            orders.Seat = strap;
            return true;
        }

        if (TryFindSeat(uid, orders, place, out var seat))
        {
            orders.Seat = seat;
            _visitors.SetMoveTarget(uid, seat);
            return true;
        }

        orders.Seat = null;
        StandNear(uid, place);
        return true;
    }

    public VisitorStep WaitStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorOrdersComponent>(uid, out var orders)
            || !TryComp<StationVisitorComponent>(uid, out var visitor)
            || orders.Open.Count == 0)
            return VisitorStep.Done;

        if (orders.Stroll != null)
        {
            if (orders.StrollUntil == TimeSpan.Zero)
                orders.StrollUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(12f, 24f));

            orders.Settled = true;
            if (_timing.CurTime < orders.StrollUntil)
                return VisitorStep.Running;

            EndStroll(orders);
            return VisitorStep.Done;
        }

        if (orders.Seat is { } seat && !_buckle.IsBuckled(uid) && !TrySit(uid, seat))
        {
            _needs.NoteFailed(uid, seat);
            orders.Seat = null;
            return VisitorStep.Done;
        }

        // A seat without an end time looks like a strap somebody else put the visitor in.
        if (orders.Seat != null)
        {
            foreach (var order in orders.Open)
            {
                if (order.Expires > visitor.SitUntil)
                    visitor.SitUntil = order.Expires;
            }
        }

        orders.Settled = true;
        if (_timing.CurTime < orders.NextStroll)
            return VisitorStep.Running;

        // Without a seat it looks around more often, because one may have become free.
        orders.NextStroll = _timing.CurTime + TimeSpan.FromSeconds(orders.Seat != null ? _random.NextFloat(70f, 150f) : _random.NextFloat(20f, 40f));
        if (!_visitors.IsInWheelchair(uid) && TryPickStroll(uid, WaitPlace(uid, orders), out var spot))
            orders.Stroll = spot;
        return VisitorStep.Done;
    }

    public void StopWait(EntityUid uid, bool failed)
    {
        if (!TryComp<StationVisitorOrdersComponent>(uid, out var orders))
            return;

        orders.Settled = false;
        if (orders.Stroll != null)
        {
            EndStroll(orders);
            return;
        }

        if (!failed)
            return;

        if (orders.Seat is { } seat)
        {
            _needs.NoteFailed(uid, seat);
            orders.Seat = null;
        }
        else if (orders.Place is { } place)
        {
            _beacons.Avoid(uid, place);
            orders.Place = null;
        }
    }

    private static void EndStroll(StationVisitorOrdersComponent orders)
    {
        orders.Stroll = null;
        orders.StrollUntil = TimeSpan.Zero;
    }

    /// <summary>
    /// The beacon of the first order, then of the other kind, then the monitor, then right here.
    /// </summary>
    private EntityCoordinates WaitPlace(EntityUid uid, StationVisitorOrdersComponent orders)
    {
        if (orders.Place is not { } place || TerminatingOrDeleted(place))
        {
            var drink = orders.Open[0].Drink;
            if (_beacons.TryFindPlace(uid, Purpose(drink), out place) || _beacons.TryFindPlace(uid, Purpose(!drink), out place))
                orders.Place = place;
            else
                orders.Place = null;
        }

        if (orders.Place is { } beacon)
            return Transform(beacon).Coordinates;

        return orders.Monitor is { } monitor && !TerminatingOrDeleted(monitor) && !_needs.IsFailed(uid, monitor)
            ? Front(monitor)
            : Transform(uid).Coordinates;
    }

    private bool IsNear(EntityUid uid, EntityCoordinates place, float range)
    {
        return Transform(uid).Coordinates.TryDistance(EntityManager, place, out var distance)
            && distance <= range
            && _examine.InRangeUnOccluded(uid, place, range);
    }

    private void StandNear(EntityUid uid, EntityCoordinates place)
    {
        if (IsNear(uid, place, StandRange))
            return;

        _visitors.SetMoveTarget(uid, TryFindTile(place, StandRange - 1f, out var spot) ? spot : place);
    }

    private bool TrySit(EntityUid uid, EntityUid seat)
    {
        return !TerminatingOrDeleted(seat)
            && _transform.InRange(uid, seat, SeatReach)
            && _buckle.TryBuckle(uid, uid, seat, popup: false);
    }

    private bool TryFindSeat(EntityUid uid, StationVisitorOrdersComponent orders, EntityCoordinates place, out EntityUid seat)
    {
        seat = default;
        var taken = new HashSet<EntityUid>();
        var customers = EntityQueryEnumerator<StationVisitorOrdersComponent>();
        while (customers.MoveNext(out var other, out var theirs))
        {
            if (other != uid && theirs.Dining && theirs.Seat is { } kept)
                taken.Add(kept);
        }

        var best = float.MaxValue;
        foreach (var strap in _lookup.GetEntitiesInRange<StrapComponent>(place, WaitRange))
        {
            var candidate = strap.Owner;
            if (strap.Comp.BuckledEntities.Count > 0
                || taken.Contains(candidate)
                || HasComp<VehicleComponent>(candidate)
                || HasComp<OperatingTableComponent>(candidate)
                || HasComp<HealOnBuckleComponent>(candidate)
                || _needs.IsFailed(uid, candidate)
                || !Transform(candidate).Coordinates.TryDistance(EntityManager, place, out var distance)
                || !_examine.InRangeUnOccluded(candidate, place, WaitRange))
                continue;

            // Not everybody wants the same chair, but one's own chair comes first.
            var score = candidate == orders.Seat ? -1f : distance + _random.NextFloat(0f, SeatSpread);
            if (score >= best)
                continue;

            best = score;
            seat = candidate;
        }

        return seat.IsValid();
    }

    private bool TryPickStroll(EntityUid uid, EntityCoordinates place, out EntityCoordinates spot)
    {
        spot = default;
        if (_random.Prob(MusicChance))
        {
            foreach (var jukebox in _lookup.GetEntitiesInRange<JukeboxComponent>(place, WaitRange))
            {
                if (!jukebox.Comp.Active || !jukebox.Comp.Playing || !_examine.InRangeUnOccluded(uid, jukebox.Owner, WaitRange * 2f))
                    continue;

                spot = Transform(jukebox).Coordinates;
                return true;
            }
        }

        return TryFindTile(place, StandRange, out spot);
    }

    private bool TryFindTile(EntityCoordinates place, float range, out EntityCoordinates spot)
    {
        spot = default;
        if (_transform.GetGrid(place) is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var origin = _maps.TileIndicesFor(gridUid, grid, place);
        var radius = (int) range;
        var options = new List<EntityCoordinates>();
        for (var x = -radius; x <= radius; x++)
        {
            for (var y = -radius; y <= radius; y++)
            {
                if (!_maps.TryGetTileRef(gridUid, grid, origin + new Vector2i(x, y), out var tile)
                    || tile.Tile.IsEmpty
                    || _turf.IsTileBlocked(tile, CollisionGroup.MobMask))
                    continue;

                options.Add(_maps.GridTileToLocal(gridUid, grid, tile.GridIndices));
            }
        }

        _random.Shuffle(options);
        foreach (var option in options)
        {
            if (!_examine.InRangeUnOccluded(_transform.ToMapCoordinates(place), _transform.ToMapCoordinates(option), range * 2f, null))
                continue;

            spot = option;
            return true;
        }

        return false;
    }
}

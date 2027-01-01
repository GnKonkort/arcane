using Content.Server._Citadel.NPC;
using Content.Server.NPC.Pathfinding;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Storage;
using Content.Shared.Tag;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Reading: takes a book from a shelf nearby, sits down with it, turns the pages, and puts it on one of the shelves around.
/// </summary>
public sealed class StationVisitorReadingSystem : EntitySystem
{
    private const float ShelfRange = 12f;
    private const float SeatRange = 9f;
    private const float ReturnRange = 9f;
    private const float ReachLimit = 30f;
    private const float FeelingChance = 0.04f;
    private static readonly SoundSpecifier PageSound = new SoundPathSpecifier("/Audio/_Goobstation/Items/handling/paper_pickup.ogg");
    private static readonly ProtoId<TagPrototype> BookTag = "Book";

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly PathfindingSystem _paths = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorBeaconSystem _beacons = default!;
    [Dependency] private readonly StationVisitorPantrySystem _pantry = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly TagSystem _tags = default!;

    public void InitializeVisitor(EntityUid uid)
    {
        EnsureComp<StationVisitorReadingComponent>(uid).NextRead = _timing.CurTime + TimeSpan.FromMinutes(_random.NextFloat(1f, 8f));
    }

    public bool WantsReading(EntityUid uid)
    {
        return TryComp<StationVisitorReadingComponent>(uid, out var reading)
            && (reading.Stage != ReadingStage.None || _timing.CurTime >= reading.NextRead);
    }

    public bool FindReading(EntityUid uid)
    {
        if (!TryComp<StationVisitorReadingComponent>(uid, out var reading) || _paths.GetReach(uid, ReachLimit) is not { } reach)
            return false;

        switch (reading.Stage)
        {
            case ReadingStage.Sit:
                // No free seat nearby is no reason not to read.
                reading.Seat = FindSeat(uid, reach);
                if (reading.Seat is { } seat)
                    _visitors.SetMoveTarget(uid, seat);
                return true;
            case ReadingStage.Return:
                reading.Shelf = FindShelf(uid, reach, reading.Book);
                if (reading.Shelf is { } shelf)
                    _visitors.SetMoveTarget(uid, shelf);
                return true;
        }

        if (reading.Stage == ReadingStage.None || reading.Source is not { } source || !_pantry.Exists(uid, source))
        {
            // Any book from the nearest shelf, or one that lies around. Lockers and its own bag are not a library.
            var books = _pantry.Look(uid, reach, ShelfRange, IsBook).FindAll(book => book.Holder is not { } holder || IsShelf(holder));
            if (books.Find(book => book.Holder != null) is { Holder: { } nearest })
                books.RemoveAll(book => book.Holder != nearest);
            if (books.Count == 0)
                return TravelToLibrary(uid, reading);

            reading.Source = _random.Pick(books);
        }

        reading.Stage = ReadingStage.Take;
        if (_pantry.Place(uid, reading.Source.Value) is { } place)
            _visitors.SetMoveTarget(uid, place);
        return true;
    }

    public VisitorStep ReadingStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorReadingComponent>(uid, out var reading))
            return VisitorStep.Failed;

        switch (reading.Stage)
        {
            case ReadingStage.Travel:
                // The next plan looks for a shelf here.
                _beacons.ClearTrip(uid, false);
                if (reading.Source != null)
                    return VisitorStep.Failed;

                reading.Stage = ReadingStage.Take;
                return VisitorStep.Done;
            case ReadingStage.Take:
                if (reading.Source is not { } source || !_pantry.TryTake(uid, source))
                    return VisitorStep.Failed;

                reading.Book = source.Item;
                reading.Stage = ReadingStage.Sit;
                return VisitorStep.Done;
            case ReadingStage.Sit:
                return Read(uid, reading);
            case ReadingStage.Return:
                return PutBack(uid, reading);
            default:
                return VisitorStep.Failed;
        }
    }

    public void StopReading(EntityUid uid, bool failed)
    {
        _beacons.ClearTrip(uid, failed);
        if (!TryComp<StationVisitorReadingComponent>(uid, out var reading))
            return;

        // Whatever came up is more important, and the book stays where the visitor was.
        if (reading.Book is { } book && !TerminatingOrDeleted(book) && _inventory.IsWornOrCarried(uid, book))
            LayDown(uid, book);

        if (reading.Until != null && TryComp<StationVisitorComponent>(uid, out var visitor))
            _visitors.StandUp((uid, visitor));
        Finish(uid, reading, failed ? _random.NextFloat(2f, 4f) : Pause(uid));
    }

    private VisitorStep Read(EntityUid uid, StationVisitorReadingComponent reading)
    {
        if (reading.Book is not { } book || TerminatingOrDeleted(book) || !_inventory.IsHolding(uid, book))
            return VisitorStep.Failed;

        if (reading.Until is not { } until)
        {
            if (reading.Seat is { } seat && !_buckle.IsBuckled(uid) && !TerminatingOrDeleted(seat))
                _visitors.TryTakeSeat(uid, seat);

            reading.Until = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(60f, 130f));
            reading.NextPage = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(3f, 6f));
            if (TryComp<StationVisitorComponent>(uid, out var visitor))
                visitor.SitUntil = reading.Until.Value;
            if (TryComp<StationVisitorMindComponent>(uid, out var mind))
            {
                mind.Activity = StationVisitorActivity.Reading;
                mind.ActivityUntil = reading.Until.Value;
            }

            _persona.Gesture(uid, "read-open");
            return VisitorStep.Running;
        }

        if (_timing.CurTime >= reading.NextPage)
        {
            reading.NextPage = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(5f, 6f));
            _audio.PlayPvs(PageSound, uid, AudioParams.Default.WithVolume(-5f).WithVariation(0.15f));
            if (_random.Prob(FeelingChance))
                _persona.Sound(uid, _random.Prob(0.5f) ? "Sigh" : "Laugh");
        }

        if (_timing.CurTime < until)
            return VisitorStep.Running;

        _persona.Feel(uid, "read", 12, 12f);
        _debug.LogAction(uid, "visitor-read", book);
        if (TryComp<StationVisitorComponent>(uid, out var sitting))
            _visitors.StandUp((uid, sitting));
        reading.Until = null;
        reading.Stage = ReadingStage.Return;
        return VisitorStep.Done;
    }

    private VisitorStep PutBack(EntityUid uid, StationVisitorReadingComponent reading)
    {
        if (reading.Book is { } book && !TerminatingOrDeleted(book) && _inventory.IsWornOrCarried(uid, book))
        {
            if (reading.Shelf is not { } shelf || !_pantry.TryPut(uid, book, shelf))
                LayDown(uid, book);
        }

        Finish(uid, reading, Pause(uid));
        return VisitorStep.Done;
    }

    private void Finish(EntityUid uid, StationVisitorReadingComponent reading, float minutes)
    {
        reading.Stage = ReadingStage.None;
        reading.Source = null;
        reading.Book = null;
        reading.Seat = null;
        reading.Shelf = null;
        reading.Until = null;

        // The end of reading stops the drive once more, and that must not shorten the pause.
        var next = _timing.CurTime + TimeSpan.FromMinutes(minutes);
        if (next > reading.NextRead)
            reading.NextRead = next;
        if (TryComp<StationVisitorMindComponent>(uid, out var mind) && mind.Activity == StationVisitorActivity.Reading)
            mind.Activity = StationVisitorActivity.None;
    }

    private bool TravelToLibrary(EntityUid uid, StationVisitorReadingComponent reading)
    {
        if (reading.Stage != ReadingStage.None || !LikesBooks(uid) || !_beacons.FindTrip(uid, StationVisitorBeaconPurpose.Library))
        {
            reading.NextRead = _timing.CurTime + TimeSpan.FromMinutes(_random.NextFloat(2f, 5f));
            return false;
        }

        reading.Stage = ReadingStage.Travel;
        return true;
    }

    private bool LikesBooks(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social)
            && (StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Bookworm) || social.Character == StationVisitorCharacter.Shy);
    }

    private float Pause(EntityUid uid)
    {
        return LikesBooks(uid) ? _random.NextFloat(3f, 7f) : _random.NextFloat(10f, 20f);
    }

    private bool IsBook(EntityUid item)
    {
        return _tags.HasTag(item, BookTag);
    }

    private bool IsShelf(EntityUid uid)
    {
        return MetaData(uid).EntityPrototype?.ID.Contains("Bookshelf", StringComparison.Ordinal) == true;
    }

    private EntityUid? FindSeat(EntityUid uid, PathReach reach)
    {
        var place = Transform(uid).Coordinates;
        EntityUid? best = null;
        var near = float.MaxValue;
        foreach (var seat in _lookup.GetEntitiesInRange<StrapComponent>(place, SeatRange))
        {
            // A chair and not an operating table or a bed of somebody else.
            if (!seat.Comp.Enabled
                || seat.Comp.Position != StrapPosition.Stand
                || seat.Comp.BuckledEntities.Count > 0
                || !place.TryDistance(EntityManager, Transform(seat).Coordinates, out var distance)
                || distance >= near
                || !_pantry.IsReachable(uid, reach, seat))
                continue;

            near = distance;
            best = seat;
        }

        return best;
    }

    private EntityUid? FindShelf(EntityUid uid, PathReach reach, EntityUid? book)
    {
        var shelves = new List<EntityUid>();
        foreach (var shelf in _lookup.GetEntitiesInRange<StorageComponent>(Transform(uid).Coordinates, ReturnRange))
        {
            if (Transform(shelf).Anchored
                && IsShelf(shelf)
                && shelf.Owner != book
                && _pantry.IsReachable(uid, reach, shelf))
                shelves.Add(shelf);
        }

        return shelves.Count == 0 ? null : _random.Pick(shelves);
    }

    private void LayDown(EntityUid uid, EntityUid book)
    {
        if (_inventory.TryPutDown(uid, book))
            return;

        _inventory.Free(book);
        _transform.SetCoordinates(book, Transform(uid).Coordinates);
    }
}

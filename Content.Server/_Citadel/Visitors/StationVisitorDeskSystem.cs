using System.Linq;
using System.Numerics;
using Content.Server._Citadel.NPC;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Access;
using Content.Shared.Access.Systems;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Maps;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Paper;
using Content.Shared.Physics;
using Content.Shared.Placeable;
using Content.Shared.Pointing;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Content.Shared.Station;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Visitors at the desks of the Head of Personnel, science and cargo. They form a queue, call for staff, and bring papers.
/// The primary beacon is the place at the desk, and a secondary one nearby shows where the queue goes.
/// </summary>
public sealed class StationVisitorDeskSystem : EntitySystem
{
    private const float QueueBeaconRange = 8f;
    private const int QueueLength = 12;
    private const float DeskRange = 16f;

    // Everybody stands in the middle of a tile of its own.
    public const float ArriveRange = 0.2f;
    private const float SlotRange = 0.45f;
    private const float BellRange = 6f;
    private const float AsideRange = 4f;
    private const float ClerkRange = 5f;
    private const float TableRange = 2.6f;
    private const float PaperworkChance = 0.35f;
    private const float RewriteChance = 0.65f;
    private const int MaxRefusals = 3;
    private const string HopJob = "HeadOfPersonnel";

    private static readonly TimeSpan CallTime = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan QueueTime = TimeSpan.FromMinutes(12);
    private static readonly TimeSpan WaitTime = TimeSpan.FromMinutes(6);
    private static readonly TimeSpan QueueMemory = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DeskMemory = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan AsideTime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan AwayTime = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan SlotsTime = TimeSpan.FromSeconds(5);

    private static readonly StationVisitorBeaconPurpose[] Desks =
    [
        StationVisitorBeaconPurpose.HopDesk,
        StationVisitorBeaconPurpose.RndDesk,
        StationVisitorBeaconPurpose.CargoDesk,
    ];

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly RotateToFaceSystem _rotate = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedJobSystem _jobs = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorBeaconSystem _beacons = default!;
    [Dependency] private readonly StationVisitorMindSystem _mind = default!;
    [Dependency] private readonly StationVisitorPaperSystem _papers = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly StationVisitorSocialSystem _social = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    private readonly Dictionary<EntityUid, (TimeSpan Until, List<EntityCoordinates> Slots)> _slots = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<StationVisitorDeskComponent, AfterGotPointedAtEvent>(OnPointedAt);
        SubscribeLocalEvent<StationVisitorBellComponent, ActivateInWorldEvent>((uid, _, args) => OnBell(uid, args.User));
        SubscribeLocalEvent<StationVisitorBellComponent, UseInHandEvent>((uid, _, args) => OnBell(uid, args.User));
    }

    public static string DeskKey(StationVisitorBeaconPurpose desk)
    {
        return desk switch
        {
            StationVisitorBeaconPurpose.RndDesk => "rnd",
            StationVisitorBeaconPurpose.CargoDesk => "cargo",
            _ => "hop",
        };
    }

    /// <summary>
    /// Some guests come for paperwork when the station has a desk for it.
    /// </summary>
    public bool TryPickPaperwork(EntityUid uid, EntityUid? station)
    {
        if (station == null || !_random.Prob(PaperworkChance))
            return false;

        var found = new HashSet<StationVisitorBeaconPurpose>();
        var query = EntityQueryEnumerator<StationVisitorBeaconComponent, TransformComponent>();
        while (query.MoveNext(out var beacon, out var comp, out var xform))
        {
            if (!comp.Secondary && Desks.Contains(comp.Purpose) && _stations.GetOwningStation(beacon, xform) == station)
                found.Add(comp.Purpose);
        }

        if (found.Count == 0)
            return false;

        EnsureComp<StationVisitorDeskComponent>(uid).Purpose = _random.Pick(found.ToList());
        return true;
    }

    /// <summary>
    /// The errand in words, for the question about the purpose of the visit.
    /// </summary>
    public string NeedText(EntityUid uid)
    {
        var desk = EnsureComp<StationVisitorDeskComponent>(uid);
        return Loc.GetString($"visitor-paper-need-{DeskKey(desk.Purpose)}", ("title", _papers.Title(EnsurePaper(uid, desk))));
    }

    private VisitorPaper EnsurePaper(EntityUid uid, StationVisitorDeskComponent desk)
    {
        if (_papers.TryGet(desk.Number, out var paper))
            return paper;

        paper = _papers.Write(uid, desk.Purpose);
        desk.Number = paper.Number;
        return paper;
    }

    #region Staff

    /// <summary>
    /// How well a person fits the desk: 2 for the job, 1 for the access alone, 0 for a stranger.
    /// </summary>
    public int ClerkRank(EntityUid uid, StationVisitorBeaconPurpose desk)
    {
        if (TryComp<MindContainerComponent>(uid, out var mind) && _jobs.MindTryGetJobId(mind.Mind, out var job) && job is { } id && IsClerkJob(id, desk))
            return 2;

        ProtoId<AccessLevelPrototype> level = desk switch
        {
            StationVisitorBeaconPurpose.RndDesk => "Research",
            StationVisitorBeaconPurpose.CargoDesk => "Cargo",
            _ => "HeadOfPersonnel",
        };
        return _access.FindAccessTags(uid).Contains(level) ? 1 : 0;
    }

    private bool IsClerkJob(ProtoId<JobPrototype> job, StationVisitorBeaconPurpose desk)
    {
        if (desk == StationVisitorBeaconPurpose.HopDesk)
            return job == HopJob;

        var department = desk == StationVisitorBeaconPurpose.RndDesk ? "Science" : "Cargo";
        return _proto.TryIndex<DepartmentPrototype>(department, out var proto) && proto.Roles.Contains(job);
    }

    /// <summary>
    /// The best person in sight. Glass does not hide anybody. The job always wins over the access.
    /// </summary>
    private EntityUid? FindClerk(EntityUid uid, StationVisitorBeaconPurpose desk)
    {
        EntityUid? best = null;
        var bestScore = 0f;
        var here = Transform(uid).Coordinates;
        var query = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (query.MoveNext(out var person, out _, out var xform))
        {
            if (!here.TryDistance(EntityManager, xform.Coordinates, out var distance)
                || distance > ClerkRange
                || !_mobs.IsAlive(person)
                || ClerkRank(person, desk) is not (> 0 and var rank)
                || !_examine.InRangeUnOccluded(uid, person, ClerkRange + 1f))
                continue;

            var score = rank * 100f - distance;
            if (score <= bestScore)
                continue;

            bestScore = score;
            best = person;
        }

        return best;
    }

    /// <summary>
    /// A closed window of the desk stops hands, but not a talk.
    /// </summary>
    public bool CanTalkAcross(EntityUid uid, EntityUid user)
    {
        return TryComp<StationVisitorDeskComponent>(uid, out var desk)
            && desk.Stage is VisitorDeskStage.Queue or VisitorDeskStage.Show or VisitorDeskStage.Wait
            && desk.FrontSince != null
            && _transform.InRange(uid, user, ClerkRange - 1f)
            && _examine.InRangeUnOccluded(uid, user, ClerkRange);
    }

    #endregion

    #region Questions

    /// <summary>
    /// True when this person may ask about the paper the visitor has brought.
    /// </summary>
    public bool CanAsk(EntityUid uid, EntityUid user)
    {
        return TryComp<StationVisitorDeskComponent>(uid, out var desk)
            && desk.Paper != null
            && _papers.TryGet(desk.Number, out var paper)
            && !paper.Sent
            && ClerkRank(user, paper.Desk) > 0;
    }

    public void AnswerQuestion(EntityUid uid, EntityUid user, string topic)
    {
        if (!TryComp<StationVisitorDeskComponent>(uid, out var desk) || !_papers.TryGet(desk.Number, out var paper))
            return;

        _speech.AnswerText(uid, _papers.Answer(paper, topic), user);

        // A talk is not idle waiting.
        desk.LastHere = _timing.CurTime;
        if (desk.Stage == VisitorDeskStage.Wait && desk.StageUntil < _timing.CurTime + TimeSpan.FromMinutes(3))
            desk.StageUntil = _timing.CurTime + TimeSpan.FromMinutes(3);

        // Nobody likes to hear a question about the very thing that went wrong.
        if (paper.Mistakes.Any(mistake => mistake.Topic == topic) && _random.Prob(0.4f))
            _persona.Gesture(uid, "desk-nervous");
    }

    #endregion

    #region Queue

    public bool WantsDesk(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor))
            return false;

        if (TryComp<StationVisitorDeskComponent>(uid, out var old))
        {
            if (visitor.Completed && old.Stage is VisitorDeskStage.Show or VisitorDeskStage.Wait)
                StepAway(uid, old);
            if (old.Stage == VisitorDeskStage.Away)
                return true;
        }

        if (visitor.Completed
            || visitor.Task == StationVisitorTask.Produce && HasComp<LodgerComponent>(uid)
            || visitor.Task is not (StationVisitorTask.Write or StationVisitorTask.Paperwork or StationVisitorTask.Produce))
            return false;

        var desk = EnsureComp<StationVisitorDeskComponent>(uid);
        if (desk.Stage == VisitorDeskStage.Rewrite)
            return true;

        if (visitor.Task == StationVisitorTask.Produce)
            desk.Purpose = StationVisitorBeaconPurpose.RndDesk;
        else if (!Desks.Contains(desk.Purpose))
            desk.Purpose = StationVisitorBeaconPurpose.HopDesk;
        return _timing.CurTime >= desk.NextTry && (IsDesk(desk.Beacon, desk.Purpose) || _beacons.TryFindPlace(uid, desk.Purpose, out _));
    }

    public bool FindDesk(EntityUid uid)
    {
        if (!TryComp<StationVisitorDeskComponent>(uid, out var desk) || !TryComp<StationVisitorComponent>(uid, out var visitor))
            return false;

        if (desk.Stage == VisitorDeskStage.Rewrite)
        {
            if (TryGetLibrary(uid, desk, out var library))
                _visitors.SetMoveTarget(uid, library);
            return true;
        }

        if (desk.Stage == VisitorDeskStage.Away || desk.Aside != null)
        {
            if (desk.Aside is { } spot && !_transform.InRange(Transform(uid).Coordinates, spot, SlotRange))
                _visitors.SetMoveTarget(uid, spot);
            return true;
        }

        if (!IsDesk(desk.Beacon, desk.Purpose))
        {
            if (!_beacons.TryFindPlace(uid, desk.Purpose, out var found))
                return false;

            desk.Beacon = found;
            Reset(desk);
        }

        // A request for a note becomes real paperwork as soon as there is a desk for it.
        if (visitor.Task == StationVisitorTask.Write)
            visitor.Task = StationVisitorTask.Paperwork;

        var place = PlaceInQueue(uid, desk, desk.Beacon!.Value);
        if (!_transform.InRange(Transform(uid).Coordinates, place, SlotRange))
            _visitors.SetMoveTarget(uid, place);
        return true;
    }

    /// <summary>
    /// The library to walk to before the paper is written again. Without one any place will do.
    /// </summary>
    private bool TryGetLibrary(EntityUid uid, StationVisitorDeskComponent desk, out EntityUid library)
    {
        library = default;
        return desk.StageUntil == TimeSpan.Zero
            && _beacons.TryFindPlace(uid, StationVisitorBeaconPurpose.Library, out library)
            && !_transform.InRange(uid, library, 3f);
    }

    private bool IsDesk(EntityUid? beacon, StationVisitorBeaconPurpose purpose)
    {
        return beacon is { } uid
            && !TerminatingOrDeleted(uid)
            && TryComp<StationVisitorBeaconComponent>(uid, out var comp)
            && !comp.Secondary
            && comp.Purpose == purpose;
    }

    private static void Reset(StationVisitorDeskComponent desk)
    {
        desk.Stage = VisitorDeskStage.None;
        desk.FrontSince = null;
        desk.Clerk = null;
        desk.NextCall = TimeSpan.Zero;
        desk.StageUntil = TimeSpan.Zero;
        desk.Praised = false;
        desk.Called = false;
        desk.Aside = null;
    }

    private EntityCoordinates PlaceInQueue(EntityUid uid, StationVisitorDeskComponent desk, EntityUid beacon)
    {
        var slots = Slots(beacon);
        return slots[Math.Min(QueueIndex(uid, desk, beacon), slots.Count - 1)];
    }

    /// <summary>
    /// How many stand before this visitor. Whoever is being served stays first, the rest go by the time they came.
    /// </summary>
    private int QueueIndex(EntityUid uid, StationVisitorDeskComponent desk, EntityUid beacon)
    {
        var ahead = 0;
        var query = EntityQueryEnumerator<StationVisitorDeskComponent>();
        while (query.MoveNext(out var other, out var comp))
        {
            if (other == uid || comp.Beacon != beacon || !IsStanding(other, comp))
                continue;

            if (!IsStanding(uid, desk) || Order(comp, other).CompareTo(Order(desk, uid)) < 0)
                ahead++;
        }

        return ahead;
    }

    private bool IsStanding(EntityUid uid, StationVisitorDeskComponent desk)
    {
        return desk.Stage is VisitorDeskStage.Queue or VisitorDeskStage.Show or VisitorDeskStage.Wait
            && desk.Aside == null
            && TryComp<StationVisitorComponent>(uid, out var visitor)
            && visitor is { Completed: false, Leaving: false }
            && (HasComp<StationVisitorTalkComponent>(uid) || _timing.CurTime - desk.LastHere <= (desk.FrontSince != null ? DeskMemory : QueueMemory));
    }

    private static (int, TimeSpan, int) Order(StationVisitorDeskComponent desk, EntityUid uid)
    {
        return (desk.Stage != VisitorDeskStage.Queue ? 0 : desk.Called ? 1 : 2, desk.Joined, uid.Id);
    }

    /// <summary>
    /// The places of the queue. The first is the desk, and the rest go through the secondary beacon and on in the same direction.
    /// Without one the queue gathers on free tiles around.
    /// </summary>
    private List<EntityCoordinates> Slots(EntityUid beacon)
    {
        if (_slots.TryGetValue(beacon, out var cached) && cached.Until > _timing.CurTime)
            return cached.Slots;

        var slots = new List<EntityCoordinates>();
        var xform = Transform(beacon);
        if (xform.GridUid is { } grid && TryComp<MapGridComponent>(grid, out var gridComp))
        {
            var start = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
            slots.Add(_map.GridTileToLocal(grid, gridComp, start));
            var tiles = FindQueueBeacon(beacon, xform) is { } end
                ? Line(grid, gridComp, start, _map.TileIndicesFor(grid, gridComp, Transform(end).Coordinates))
                : Crowd(grid, gridComp, start);
            slots.AddRange(tiles.Select(tile => _map.GridTileToLocal(grid, gridComp, tile)));
        }
        else
            slots.Add(xform.Coordinates);

        _slots[beacon] = (_timing.CurTime + SlotsTime, slots);
        return slots;
    }

    private EntityUid? FindQueueBeacon(EntityUid beacon, TransformComponent xform)
    {
        var purpose = Comp<StationVisitorBeaconComponent>(beacon).Purpose;
        EntityUid? best = null;
        var bestDistance = QueueBeaconRange + 0.5f;
        var query = EntityQueryEnumerator<StationVisitorBeaconComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var other))
        {
            if (!comp.Secondary
                || other.GridUid != xform.GridUid
                || comp.Purpose != purpose && Desks.Contains(comp.Purpose)
                || !xform.Coordinates.TryDistance(EntityManager, other.Coordinates, out var distance)
                || distance >= bestDistance
                || comp.Purpose != purpose && !IsNearestDesk(beacon, other, distance))
                continue;

            bestDistance = distance;
            best = uid;
        }

        return best;
    }

    /// <summary>
    /// A secondary beacon without a desk in its purpose belongs to the closest desk only.
    /// </summary>
    private bool IsNearestDesk(EntityUid beacon, TransformComponent secondary, float distance)
    {
        var query = EntityQueryEnumerator<StationVisitorBeaconComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (uid != beacon
                && !comp.Secondary
                && Desks.Contains(comp.Purpose)
                && secondary.Coordinates.TryDistance(EntityManager, xform.Coordinates, out var other)
                && other < distance)
                return false;
        }

        return true;
    }

    /// <summary>
    /// A straight row of tiles. A beacon a little to the side does not bend it, and one far to the side makes a single corner.
    /// </summary>
    private List<Vector2i> Line(EntityUid grid, MapGridComponent comp, Vector2i start, Vector2i end)
    {
        var delta = end - start;
        if (delta == Vector2i.Zero)
            return Crowd(grid, comp, start);

        var along = Math.Abs(delta.X) >= Math.Abs(delta.Y);
        var first = along ? new Vector2i(Math.Sign(delta.X), 0) : new Vector2i(0, Math.Sign(delta.Y));
        var second = along ? new Vector2i(0, Math.Sign(delta.Y)) : new Vector2i(Math.Sign(delta.X), 0);
        var major = Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y));
        var minor = Math.Min(Math.Abs(delta.X), Math.Abs(delta.Y));
        var corner = minor * 3 > major ? major : int.MaxValue;

        var tiles = new List<Vector2i>();
        var tile = start;
        for (var i = 1; i <= QueueLength; i++)
        {
            tile += i <= corner ? first : second;

            // A table or a wall ends the row, unless it is still on the way to the beacon.
            if (IsFree(grid, comp, tile))
                tiles.Add(tile);
            else if (i >= major)
                break;
        }

        return tiles.Count > 0 ? tiles : Crowd(grid, comp, start);
    }

    private List<Vector2i> Crowd(EntityUid grid, MapGridComponent comp, Vector2i start, int limit = QueueLength)
    {
        var tiles = new List<Vector2i>();
        var seen = new HashSet<Vector2i> { start };
        var open = new Queue<Vector2i>();
        open.Enqueue(start);
        while (open.TryDequeue(out var tile) && tiles.Count < limit)
        {
            foreach (var side in new[] { Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right })
            {
                var next = tile + side;
                if (!seen.Add(next) || (next - start).LengthSquared > QueueBeaconRange * QueueBeaconRange || !IsFree(grid, comp, next))
                    continue;

                open.Enqueue(next);

                // Room is left between the desk and those who wait.
                if ((next - start).LengthSquared >= 4)
                    tiles.Add(next);
            }
        }

        return tiles;
    }

    private bool IsFree(EntityUid grid, MapGridComponent comp, Vector2i tile)
    {
        return _map.TryGetTileRef(grid, comp, tile, out var tileRef)
            && !tileRef.Tile.IsEmpty
            && !_turf.IsTileBlocked(tileRef, CollisionGroup.Impassable | CollisionGroup.MidImpassable);
    }

    #endregion

    #region Calls

    private void OnPointedAt(Entity<StationVisitorDeskComponent> ent, ref AfterGotPointedAtEvent args)
    {
        if (ent.Comp.Beacon is { } beacon && IsDesk(beacon, ent.Comp.Purpose) && ClerkRank(args.Pointer, ent.Comp.Purpose) > 0)
            CallNext(beacon, args.Pointer, ent);
    }

    private void OnBell(EntityUid bell, EntityUid user)
    {
        EntityUid? best = null;
        var bestDistance = BellRange;
        var here = Transform(bell).Coordinates;
        var query = EntityQueryEnumerator<StationVisitorBeaconComponent, TransformComponent>();
        while (query.MoveNext(out var beacon, out var comp, out var xform))
        {
            if (comp.Secondary
                || !Desks.Contains(comp.Purpose)
                || !here.TryDistance(EntityManager, xform.Coordinates, out var distance)
                || distance >= bestDistance
                || ClerkRank(user, comp.Purpose) == 0)
                continue;

            bestDistance = distance;
            best = beacon;
        }

        if (best is { } desk)
            CallNext(desk, user, null);
    }

    /// <summary>
    /// Brings the next visitor, or the chosen one, to the desk. Whoever waits there for its paper makes room and goes on waiting nearby.
    /// </summary>
    private void CallNext(EntityUid beacon, EntityUid clerk, EntityUid? chosen)
    {
        var queue = new List<Entity<StationVisitorDeskComponent>>();
        var query = EntityQueryEnumerator<StationVisitorDeskComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Beacon == beacon && IsStanding(uid, comp))
                queue.Add((uid, comp));
        }

        queue.Sort((a, b) => Order(a.Comp, a).CompareTo(Order(b.Comp, b)));
        Entity<StationVisitorDeskComponent>? front = queue.Count > 0 ? queue[0] : null;
        if (front is { Comp.Stage: VisitorDeskStage.Show })
            return;

        if (chosen == null)
        {
            if (front is { Comp.Stage: VisitorDeskStage.Queue })
                chosen = front.Value.Owner;
            else if (queue.Count > 1)
                chosen = queue[1].Owner;
        }

        if (chosen is not { } next || !TryComp<StationVisitorDeskComponent>(next, out var desk))
            return;

        if (front is { } first && first.Owner != next && first.Comp.Stage == VisitorDeskStage.Wait)
        {
            first.Comp.Aside = FindAside(beacon);
            first.Comp.StageUntil = _timing.CurTime + AsideTime;
            _speech.Answer(first, "desk-aside", clerk);
        }

        desk.Aside = null;
        desk.Called = true;
        desk.NextLook = TimeSpan.Zero;
        _mind.LookAt(next, clerk);
        if (front?.Owner != next)
            _speech.Answer(next, "desk-coming", clerk);
        _debug.LogAction(next, "desk-next", extra: $"desk={DeskKey(desk.Purpose)} clerk={Name(clerk)} queue={queue.Count}");
    }

    /// <summary>
    /// A free tile near the desk that is neither a place of the queue nor taken by another one who waits aside.
    /// </summary>
    private EntityCoordinates FindAside(EntityUid beacon)
    {
        var slots = Slots(beacon);
        var xform = Transform(beacon);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var comp))
            return xform.Coordinates;

        var taken = new HashSet<Vector2i>(slots.Select(slot => _map.TileIndicesFor(grid, comp, slot)));
        var query = EntityQueryEnumerator<StationVisitorDeskComponent>();
        while (query.MoveNext(out _, out var other))
        {
            if (other.Aside is { } spot && spot.IsValid(EntityManager))
                taken.Add(_map.TileIndicesFor(grid, comp, spot));
        }

        foreach (var tile in Crowd(grid, comp, _map.TileIndicesFor(grid, comp, xform.Coordinates), 40))
        {
            if (!taken.Contains(tile))
                return _map.GridTileToLocal(grid, comp, tile);
        }

        return slots[^1];
    }

    /// <summary>
    /// The business is over one way or another, so the desk is left for the next one.
    /// </summary>
    private void StepAway(EntityUid uid, StationVisitorDeskComponent desk)
    {
        var spot = desk.Beacon is { } beacon && !TerminatingOrDeleted(beacon) ? desk.Aside ?? FindAside(beacon) : (EntityCoordinates?) null;
        Reset(desk);
        desk.Beacon = null;
        if (spot == null)
            return;

        desk.Aside = spot;
        desk.Stage = VisitorDeskStage.Away;
        desk.StageUntil = _timing.CurTime + AwayTime;
    }

    #endregion

    #region Desk

    public VisitorStep DeskStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorDeskComponent>(uid, out var desk) || !TryComp<StationVisitorComponent>(uid, out var visitor))
            return VisitorStep.Failed;

        if (desk.Stage == VisitorDeskStage.Rewrite)
            return TryGetLibrary(uid, desk, out _) ? VisitorStep.Done : RewriteStep(uid, desk);

        // The paper was sent a moment ago, and there is nothing more to do here.
        if (visitor.Completed && desk.Stage != VisitorDeskStage.Away)
        {
            StepAway(uid, desk);
            return VisitorStep.Done;
        }

        if (desk.Aside is { } spot && (desk.Stage != VisitorDeskStage.Away || _timing.CurTime < desk.StageUntil) && !_transform.InRange(Transform(uid).Coordinates, spot, SlotRange))
            return VisitorStep.Done;

        if (desk.Stage == VisitorDeskStage.Away)
        {
            Reset(desk);
            return VisitorStep.Done;
        }

        if (desk.Aside != null)
            return WaitStep(uid, visitor, desk);

        if (!IsDesk(desk.Beacon, desk.Purpose) || desk.Beacon is not { } beacon || !_transform.InRange(uid, beacon, DeskRange))
        {
            desk.Beacon = null;
            return VisitorStep.Failed;
        }

        // A break for a meal ends the old wait, and the queue is joined again.
        if (desk.Stage == VisitorDeskStage.None || !IsStanding(uid, desk))
        {
            var known = desk.Stage == VisitorDeskStage.Wait;
            Reset(desk);
            desk.Joined = known ? desk.Joined : _timing.CurTime;
            desk.Stage = VisitorDeskStage.Queue;
        }

        desk.LastHere = _timing.CurTime;
        var index = QueueIndex(uid, desk, beacon);
        var slots = Slots(beacon);
        if (!_transform.InRange(Transform(uid).Coordinates, slots[Math.Min(index, slots.Count - 1)], SlotRange))
            return VisitorStep.Done;

        if (index > 0)
            return QueueStep(uid, desk, slots[Math.Min(index, slots.Count - 1) - (slots.Count > 1 ? 1 : 0)]);

        desk.FrontSince ??= _timing.CurTime;
        return desk.Stage switch
        {
            VisitorDeskStage.Queue => CallStep(uid, visitor, desk),
            VisitorDeskStage.Show => ShowStep(uid, desk),
            _ => WaitStep(uid, visitor, desk),
        };
    }

    public void StopDesk(EntityUid uid, bool failed)
    {
        if (!failed || !TryComp<StationVisitorDeskComponent>(uid, out var desk))
            return;

        // The way there is closed, so the visitor makes do with where it stands.
        if (desk.Stage == VisitorDeskStage.Rewrite && desk.StageUntil == TimeSpan.Zero)
            desk.StageUntil = _timing.CurTime + TimeSpan.FromSeconds(40);
        else if (desk.Stage == VisitorDeskStage.Away)
            Reset(desk);
        else if (desk.Aside != null)
            desk.Aside = Transform(uid).Coordinates;
    }

    private VisitorStep QueueStep(EntityUid uid, StationVisitorDeskComponent desk, EntityCoordinates next)
    {
        desk.FrontSince = null;
        _rotate.TryFaceCoordinates(uid, _transform.ToMapCoordinates(next).Position);
        if (_timing.CurTime - desk.Joined > QueueTime)
        {
            _speech.Answer(uid, "desk-tired");
            return GiveUp(uid, desk);
        }

        if (_timing.CurTime < desk.NextCall)
            return VisitorStep.Running;

        if (desk.NextCall != TimeSpan.Zero)
            _speech.Answer(uid, "desk-queue");
        desk.NextCall = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(60f, 120f));
        return VisitorStep.Running;
    }

    /// <summary>
    /// Calls for staff until somebody comes into sight.
    /// </summary>
    private VisitorStep CallStep(EntityUid uid, StationVisitorComponent visitor, StationVisitorDeskComponent desk)
    {
        if (_timing.CurTime < desk.NextLook)
            return VisitorStep.Running;

        desk.NextLook = _timing.CurTime + TimeSpan.FromSeconds(0.7);
        var key = DeskKey(desk.Purpose);
        if (FindClerk(uid, desk.Purpose) is { } clerk)
        {
            desk.Clerk = clerk;
            _mind.LookAt(uid, clerk);
            _debug.LogAction(uid, "desk-greet", extra: $"desk={key} clerk={Name(clerk)} rank={ClerkRank(clerk, desk.Purpose)}");
            _visitors.RevealNeed(uid);
            if (visitor.Task == StationVisitorTask.Produce)
            {
                _speech.Answer(uid, "desk-greet", clerk, ("clerk", Name(clerk)));
                desk.Stage = VisitorDeskStage.Show;
                desk.StageUntil = _timing.CurTime + TimeSpan.FromSeconds(3);
                return VisitorStep.Running;
            }

            var paper = Renew(uid, desk);
            _speech.Answer(uid, $"desk-greet-{key}", clerk, ("clerk", Name(clerk)), ("title", _papers.Title(paper)));

            // It is still lying on the desk from the last time.
            if (desk.Paper is { } old && Exists(old) && !_papers.IsDenied(old) && _papers.TryRead(old, out var lying) && lying == paper && _transform.InRange(uid, old, TableRange + 1f))
            {
                desk.Stage = VisitorDeskStage.Wait;
                desk.StageUntil = _timing.CurTime + WaitTime;
                return VisitorStep.Running;
            }

            var sheet = _papers.Print(paper, Transform(uid).Coordinates);
            _hands.TryPickupAnyHand(uid, sheet, checkActionBlocker: false);
            _persona.Gesture(uid, "desk-paper");
            desk.Paper = sheet;
            desk.Stage = VisitorDeskStage.Show;
            desk.StageUntil = _timing.CurTime + TimeSpan.FromSeconds(3);
            return VisitorStep.Running;
        }

        if (_timing.CurTime - desk.FrontSince > CallTime)
        {
            _speech.Answer(uid, "desk-nobody");
            return GiveUp(uid, desk);
        }

        if (_timing.CurTime >= desk.NextCall)
        {
            desk.NextCall = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(14f, 24f));
            _speech.Answer(uid, $"desk-call-{key}");
        }

        return VisitorStep.Running;
    }

    private VisitorPaper Renew(EntityUid uid, StationVisitorDeskComponent desk)
    {
        var paper = EnsurePaper(uid, desk);
        if (!desk.NeedsRewrite)
            return paper;

        desk.NeedsRewrite = false;
        desk.Paper = null;
        paper = _papers.Write(uid, desk.Purpose, paper);
        desk.Number = paper.Number;
        return paper;
    }

    /// <summary>
    /// Puts the paper on the table towards the clerk. The glass above the table does not matter.
    /// </summary>
    private VisitorStep ShowStep(EntityUid uid, StationVisitorDeskComponent desk)
    {
        if (_timing.CurTime < desk.StageUntil)
            return VisitorStep.Running;

        desk.Stage = VisitorDeskStage.Wait;
        desk.StageUntil = _timing.CurTime + WaitTime;
        if (Comp<StationVisitorComponent>(uid) is { Task: StationVisitorTask.Produce } visitor)
        {
            _speech.AnswerText(uid, _visitors.NeedText((uid, visitor)), desk.Clerk);
            return VisitorStep.Running;
        }

        if (desk.Paper is not { } sheet || !Exists(sheet) || !_papers.TryGet(desk.Number, out var paper))
            return GiveUp(uid, desk);

        // The clerk may have moved, and the table is chosen by where they stand now.
        var place = FindTable(uid, desk.Clerk is { } clerk && Exists(clerk) ? clerk : null) ?? Transform(uid).Coordinates;
        if (_containers.TryGetContainingContainer((sheet, null, null), out var container))
            _containers.Remove(sheet, container, force: true);
        _transform.SetCoordinates(sheet, place);
        _transform.AttachToGridOrMap(sheet);
        paper.Table = place;
        paper.Pay = _visitors.OrderPrice(uid);
        _speech.Answer(uid, "desk-paper", desk.Clerk);
        _debug.LogAction(uid, "desk-paper", extra: $"number={paper.Number} mistakes={string.Join(',', paper.Mistakes.Select(mistake => mistake.Topic))}");
        return VisitorStep.Running;
    }

    private EntityCoordinates? FindTable(EntityUid uid, EntityUid? clerk)
    {
        var here = _transform.GetWorldPosition(uid);
        var side = clerk is { } person ? (_transform.GetWorldPosition(person) - here).Normalized() : Vector2.Zero;
        EntityCoordinates? best = null;
        var bestDistance = float.MaxValue;
        foreach (var table in _lookup.GetEntitiesInRange<PlaceableSurfaceComponent>(Transform(uid).Coordinates, TableRange))
        {
            var xform = Transform(table);
            if (!table.Comp.IsPlaceable || !xform.Anchored)
                continue;

            var delta = _transform.GetWorldPosition(xform) - here;
            var distance = delta.Length();
            if (distance >= bestDistance || side != Vector2.Zero && distance > 0.1f && Vector2.Dot(delta / distance, side) < 0.3f)
                continue;

            bestDistance = distance;
            best = xform.Coordinates;
        }

        return best;
    }

    private VisitorStep WaitStep(EntityUid uid, StationVisitorComponent visitor, StationVisitorDeskComponent desk)
    {
        if (desk.Clerk is { } clerk && Exists(clerk) && _transform.InRange(uid, clerk, ClerkRange))
            _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(clerk));

        if (visitor.Task == StationVisitorTask.Paperwork && _timing.CurTime >= desk.NextLook)
        {
            desk.NextLook = _timing.CurTime + TimeSpan.FromSeconds(1.5);
            if (FindOwnSheet(uid, desk) is { } sheet && _papers.TryGet(desk.Number, out var paper))
            {
                if (_papers.IsDenied(sheet))
                {
                    TakeBack(uid, desk, sheet, paper);
                    return VisitorStep.Done;
                }

                if (!desk.Praised && _papers.IsCertified(sheet, paper))
                {
                    desk.Praised = true;
                    desk.StageUntil = _timing.CurTime + WaitTime;
                    _speech.Answer(uid, "desk-certified", desk.Clerk);
                }
            }
        }

        if (_timing.CurTime < desk.StageUntil)
            return VisitorStep.Running;

        _speech.Answer(uid, "desk-tired");
        return GiveUp(uid, desk);
    }

    /// <summary>
    /// The own paper lying within reach. One in somebody's hands is not taken away.
    /// </summary>
    private EntityUid? FindOwnSheet(EntityUid uid, StationVisitorDeskComponent desk)
    {
        foreach (var sheet in _lookup.GetEntitiesInRange<PaperComponent>(Transform(uid).Coordinates, desk.Aside != null ? AsideRange : TableRange, LookupFlags.Uncontained))
        {
            if (_papers.TryRead(sheet, out var paper) && paper.Number == desk.Number)
                return sheet;
        }

        return null;
    }

    /// <summary>
    /// The clerk hands a paper over. Only a refused one is taken. False when it is not the paper of this visitor.
    /// </summary>
    public bool TryHandBack(EntityUid uid, EntityUid user, EntityUid used)
    {
        if (!TryComp<StationVisitorDeskComponent>(uid, out var desk)
            || !_papers.TryRead(used, out var paper)
            || paper.Number != desk.Number
            || paper.Sent)
            return false;

        if (!_papers.IsDenied(used))
        {
            _speech.Answer(uid, _papers.IsCertified(used, paper) ? "desk-certified" : "desk-unsigned", user);
            return true;
        }

        desk.Clerk = user;
        TakeBack(uid, desk, used, paper);
        return true;
    }

    private void TakeBack(EntityUid uid, StationVisitorDeskComponent desk, EntityUid sheet, VisitorPaper paper)
    {
        var fair = _papers.HasMistakes(sheet, paper);
        _speech.Answer(uid, fair ? "desk-denied" : "desk-denied-wrong", desk.Clerk);
        _persona.Sound(uid, "Sigh", urgent: true);
        _persona.Feel(uid, "refused", fair ? -5 : -15);
        if (!fair && desk.Clerk is { } clerk && TryComp<StationVisitorComponent>(uid, out var visitor))
            _social.Thank((uid, visitor), clerk, -6, "refusal");

        Del(sheet);
        desk.Paper = null;
        desk.NeedsRewrite = true;
        desk.Refusals++;

        var rewrite = desk.Refusals < MaxRefusals && _random.Prob(RewriteChance);
        if (rewrite)
        {
            Reset(desk);
            desk.Beacon = null;
            desk.Stage = VisitorDeskStage.Rewrite;
        }
        else
        {
            StepAway(uid, desk);
            desk.NextTry = _timing.CurTime + TimeSpan.FromMinutes(desk.Refusals < MaxRefusals ? _random.NextFloat(6f, 10f) : 25f);
        }

        _debug.LogAction(uid, "desk-denied", extra: $"number={paper.Number} fair={fair} rewrite={rewrite}");
    }

    private VisitorStep RewriteStep(EntityUid uid, StationVisitorDeskComponent desk)
    {
        _mind.TrySitNearby(uid);
        if (desk.StageUntil == TimeSpan.Zero)
        {
            desk.StageUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(40f, 70f));
            desk.NextCall = TimeSpan.Zero;
        }

        if (_timing.CurTime < desk.StageUntil)
        {
            if (_timing.CurTime >= desk.NextCall)
            {
                desk.NextCall = _timing.CurTime + TimeSpan.FromSeconds(18);
                _persona.Gesture(uid, "desk-write");
            }

            return VisitorStep.Running;
        }

        Renew(uid, desk);
        Reset(desk);
        return VisitorStep.Done;
    }

    private VisitorStep GiveUp(EntityUid uid, StationVisitorDeskComponent desk)
    {
        _persona.Feel(uid, "desk-waited", -12);
        if (desk.Beacon is { } beacon)
            _beacons.Avoid(uid, beacon);
        StepAway(uid, desk);
        desk.NextTry = _timing.CurTime + TimeSpan.FromMinutes(5);
        return VisitorStep.Done;
    }

    /// <summary>
    /// Central Command has the paper. The visitor pays whatever mistakes there were.
    /// </summary>
    public void PaperSent(VisitorPaper paper, EntityUid sender)
    {
        if (!TerminatingOrDeleted(paper.Visitor) && TryComp<StationVisitorComponent>(paper.Visitor, out var visitor) && _mobs.IsAlive(paper.Visitor))
        {
            _visitors.CompleteNeed((paper.Visitor, visitor), sender, paper.Table);
            return;
        }

        _papers.LeavePay(paper);
    }

    #endregion
}

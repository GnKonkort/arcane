using System.Linq;
using Content.Server.Arcade.BlockGame;
using Content.Server.Arcade.SpaceVillain;
using Content.Server.Tabletop.Components;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Examine;
using Content.Server.Instruments;
using Content.Shared.Interaction;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Random.Helpers;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Gives visitors something to do at places of leisure: machines, boards, punching bags, instruments, pictures.
/// Each game takes a while, is visible from outside, and ends with a feeling.
/// </summary>
public sealed class StationVisitorLeisureSystem : EntitySystem
{
    private const float SearchRange = 10f;
    private const float PlayReach = 2f;

    // A seat is taken from close by, or the buckle does not reach.
    private const float SeatReach = 1.2f;
    private const float ListenRange = 7f;
    private const int SlotBet = 20;
    private static readonly TimeSpan BoredTime = TimeSpan.FromMinutes(8);
    private static readonly TimeSpan RivalPatience = TimeSpan.FromSeconds(50);
    private static readonly TimeSpan ToyMemory = TimeSpan.FromMinutes(5);

    private static readonly SoundSpecifier HitSound = new SoundPathSpecifier("/Audio/Weapons/punch1.ogg");
    private static readonly SoundSpecifier StartSound = new SoundPathSpecifier("/Audio/Effects/Arcade/newgame.ogg");
    private static readonly SoundSpecifier WinSound = new SoundPathSpecifier("/Audio/Effects/Arcade/win.ogg");
    private static readonly SoundSpecifier LoseSound = new SoundPathSpecifier("/Audio/Effects/Arcade/gameover.ogg");

    private static readonly Dictionary<string, Game> Games = new()
    {
        ["arcade"] = new(VisitorHobby.Games, 35f, 80f, 9f, 0.45f),
        ["slots"] = new(VisitorHobby.Games, 20f, 45f, 9f, 0.25f),
        ["board"] = new(VisitorHobby.Games, 70f, 130f, 20f, 0.5f),
        ["bag"] = new(VisitorHobby.Sport, 20f, 40f, 1.6f, null),
        ["weights"] = new(VisitorHobby.Sport, 25f, 45f, 12f, null),
        ["instrument"] = new(VisitorHobby.Music, 40f, 90f, 16f, null),
        ["picture"] = new(VisitorHobby.Walks, 10f, 20f, 15f, null),
    };

    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly RotateToFaceSystem _rotate = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorDriveSystem _drives = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;

    private readonly List<(EntityUid Toy, string Kind)> _toys = new();
    private TimeSpan _toysUntil;

    public void InitializeVisitor(EntityUid uid)
    {
        EnsureComp<StationVisitorLeisureComponent>(uid).NextPlay = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(30f, 90f));
    }

    /// <summary>
    /// The visitor has come somewhere to have a good time, so it starts soon.
    /// </summary>
    public void GetReady(EntityUid uid)
    {
        if (TryComp<StationVisitorLeisureComponent>(uid, out var leisure))
            leisure.NextPlay = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(1f, 15f));
    }

    public bool WantsPlay(EntityUid uid)
    {
        return TryComp<StationVisitorLeisureComponent>(uid, out var leisure)
            && (leisure.Until != null || leisure.Toy != null || _timing.CurTime >= leisure.NextPlay);
    }

    public bool FindPlay(EntityUid uid)
    {
        if (!TryComp<StationVisitorLeisureComponent>(uid, out var leisure))
            return false;

        if (leisure.Toy is { } invited && IsPlayable(uid, leisure, invited, leisure.Kind))
        {
            Approach(uid, invited);
            return true;
        }

        leisure.Until = null;
        leisure.Rival = null;
        if (!TryPickToy(uid, leisure, out var toy, out var kind))
        {
            leisure.Toy = null;
            leisure.NextPlay = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(40f, 80f));
            return false;
        }

        leisure.Toy = toy;
        leisure.Kind = kind;
        if (kind == "board" && !TryInviteRival(uid, leisure, toy))
        {
            leisure.Bored[toy] = _timing.CurTime + TimeSpan.FromMinutes(1);
            leisure.Toy = null;
            leisure.NextPlay = _timing.CurTime + TimeSpan.FromSeconds(20);
            return false;
        }

        Approach(uid, toy);
        return true;
    }

    public VisitorStep PlayStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorLeisureComponent>(uid, out var leisure)
            || leisure.Toy is not { } toy
            || TerminatingOrDeleted(toy)
            || !_transform.InRange(uid, toy, PlayReach + 0.5f)
            || !Games.TryGetValue(leisure.Kind, out var game))
            return VisitorStep.Failed;

        // Nobody plays a board game alone.
        if (leisure.Kind == "board" && leisure.Until == null)
        {
            if (!IsRivalComing(uid, leisure) || _timing.CurTime >= leisure.NextMove)
                return VisitorStep.Failed;

            if (!_transform.InRange(leisure.Rival!.Value, toy, PlayReach + 0.5f))
                return VisitorStep.Running;
        }

        // A bench is used sitting on it, and everything else is faced.
        var seat = HasComp<StrapComponent>(toy);
        if (!seat)
            _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(toy));
        else if (leisure.Until != null && !IsOn(uid, toy))
            return VisitorStep.Failed;

        if (leisure.Until is not { } until)
        {
            if (seat && !IsOn(uid, toy) && !_visitors.TryTakeSeat(uid, toy))
                return VisitorStep.Failed;

            Start(uid, leisure, game, toy);
            if (seat && TryComp<StationVisitorComponent>(uid, out var visitor))
                visitor.SitUntil = leisure.Until ?? visitor.SitUntil;
            return VisitorStep.Running;
        }

        if (_timing.CurTime >= until)
        {
            Finish(uid, leisure, game, toy);
            return VisitorStep.Done;
        }

        if (_timing.CurTime < leisure.NextMove)
            return VisitorStep.Running;

        leisure.NextMove = _timing.CurTime + TimeSpan.FromSeconds(game.Pace * _random.NextFloat(0.8f, 1.3f));
        if (leisure.Kind == "bag")
        {
            _audio.PlayPvs(HitSound, toy, AudioParams.Default.WithVolume(-6f).WithVariation(0.2f));
            if (_random.Prob(0.12f))
                _persona.Gesture(uid, "play-bag");
            return VisitorStep.Running;
        }

        _persona.Gesture(uid, $"play-{leisure.Kind}");
        if (leisure.Kind == "instrument")
            Entertain(uid);
        return VisitorStep.Running;
    }

    public void StopPlay(EntityUid uid, bool failed)
    {
        if (!TryComp<StationVisitorLeisureComponent>(uid, out var leisure))
            return;

        if (leisure.Toy is { } toy)
        {
            leisure.Bored[toy] = _timing.CurTime + (failed ? TimeSpan.FromMinutes(3) : BoredTime);
            if (IsOn(uid, toy) && TryComp<StationVisitorComponent>(uid, out var visitor))
                _visitors.StandUp((uid, visitor));
        }

        if (failed && leisure.Rival is { } rival && TryComp<StationVisitorLeisureComponent>(rival, out var other) && other.Rival == uid)
            Reset(other);

        Reset(leisure);
    }

    /// <summary>
    /// A thing anywhere on the station that suits the hobby of the visitor, as a goal for a walk.
    /// </summary>
    public bool TryPickFarToy(EntityUid uid, Predicate<EntityUid> allowed, out EntityUid toy)
    {
        toy = default;
        if (!TryComp<StationVisitorLeisureComponent>(uid, out var leisure) || CompOrNull<StationVisitorPersonaComponent>(uid)?.Hobby is not { } hobby)
            return false;

        var options = new List<EntityUid>();
        var map = Transform(uid).MapID;
        foreach (var (found, kind) in AllToys())
        {
            if (Games[kind].Hobby == hobby
                && kind != "picture"
                && Transform(found).MapID == map
                && IsPlayable(uid, leisure, found, kind)
                && allowed(found))
                options.Add(found);
        }

        if (options.Count == 0)
            return false;

        toy = _random.Pick(options);
        return true;
    }

    private void Start(EntityUid uid, StationVisitorLeisureComponent leisure, Game game, EntityUid toy)
    {
        var length = TimeSpan.FromSeconds(_random.NextFloat(game.Shortest, game.Longest));
        leisure.Until = _timing.CurTime + length;
        leisure.NextMove = _timing.CurTime + TimeSpan.FromSeconds(1);
        if (leisure.Kind == "arcade")
            _audio.PlayPvs(StartSound, toy, AudioParams.Default.WithVolume(-6f));
        if (leisure.Kind == "slots" && TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            needs.Credits = Math.Max(0, needs.Credits - SlotBet);

        // Both players end the game at the same moment.
        if (leisure.Rival is { } rival && TryComp<StationVisitorLeisureComponent>(rival, out var other) && other.Until is { } shared)
            leisure.Until = shared;
    }

    private void Finish(EntityUid uid, StationVisitorLeisureComponent leisure, Game game, EntityUid toy)
    {
        _persona.Feel(uid, "played", 10, 10f);
        if (game.WinChance is not { } chance)
            return;

        // The first of two players to finish decides for both.
        var won = _random.Prob(chance);
        if (leisure.Rival is { } rival && TryComp<StationVisitorLeisureComponent>(rival, out var other) && other.Rival == uid)
        {
            other.Rival = null;
            other.Bored[toy] = _timing.CurTime + BoredTime;
            EndGame(rival, !won);
            Reset(other);
        }

        EndGame(uid, won);
        if (leisure.Kind == "arcade")
            _audio.PlayPvs(won ? WinSound : LoseSound, toy, AudioParams.Default.WithVolume(-6f));
        if (won && leisure.Kind == "slots" && TryComp<StationVisitorNeedsComponent>(uid, out var needs))
            needs.Credits += SlotBet * 5;
    }

    private void EndGame(EntityUid uid, bool won)
    {
        _persona.Feel(uid, won ? "won" : "lost", won ? 20 : -10, won ? 12f : 6f);
        if (_speech.Remark(uid, won ? "won" : "lost") && won)
            _persona.Sound(uid, "Laugh");
    }

    private void Reset(StationVisitorLeisureComponent leisure)
    {
        leisure.Toy = null;
        leisure.Until = null;
        leisure.Rival = null;
        leisure.Kind = string.Empty;
        leisure.NextPlay = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(60f, 150f));
    }

    /// <summary>
    /// People around a musician listen and sometimes clap.
    /// </summary>
    private void Entertain(EntityUid uid)
    {
        foreach (var listener in _lookup.GetEntitiesInRange<StationVisitorPersonaComponent>(Transform(uid).Coordinates, ListenRange))
        {
            if (listener.Owner == uid || !_examine.InRangeUnOccluded(listener.Owner, uid, ListenRange))
                continue;

            _persona.Feel(listener, "music", 8, 5f);
            if (_random.Prob(0.15f))
                _persona.Sound(listener, "Clap");
        }
    }

    private void Approach(EntityUid uid, EntityUid toy)
    {
        // Until the game starts, this is how long it waits for the other player.
        if (TryComp<StationVisitorLeisureComponent>(uid, out var leisure))
            leisure.NextMove = _timing.CurTime + RivalPatience;

        if (!_transform.InRange(uid, toy, HasComp<StrapComponent>(toy) ? SeatReach : PlayReach))
            _visitors.SetMoveTarget(uid, toy);
    }

    private bool IsOn(EntityUid uid, EntityUid toy)
    {
        return TryComp<BuckleComponent>(uid, out var buckle) && buckle.BuckledTo == toy;
    }

    private bool TryInviteRival(EntityUid uid, StationVisitorLeisureComponent leisure, EntityUid board)
    {
        foreach (var other in _lookup.GetEntitiesInRange<StationVisitorLeisureComponent>(Transform(uid).Coordinates, SearchRange))
        {
            if (other.Owner == uid || other.Comp.Toy != null || !_drives.IsFree(other) || !_examine.InRangeUnOccluded(uid, other.Owner, SearchRange))
                continue;

            other.Comp.Toy = board;
            other.Comp.Kind = "board";
            other.Comp.Rival = uid;
            other.Comp.Until = null;
            leisure.Rival = other;
            _drives.Unblock(other, VisitorDrive.Play);
            _speech.Remark(uid, "play-invite", other);
            return true;
        }

        return false;
    }

    private bool IsRivalComing(EntityUid uid, StationVisitorLeisureComponent leisure)
    {
        return leisure.Rival is { } rival
            && TryComp<StationVisitorLeisureComponent>(rival, out var other)
            && other.Rival == uid
            && other.Toy == leisure.Toy;
    }

    private bool TryPickToy(EntityUid uid, StationVisitorLeisureComponent leisure, out EntityUid toy, out string kind)
    {
        toy = default;
        kind = string.Empty;
        var hobby = CompOrNull<StationVisitorPersonaComponent>(uid)?.Hobby;
        var options = new Dictionary<(EntityUid Toy, string Kind), float>();
        foreach (var found in _lookup.GetEntitiesInRange(Transform(uid).Coordinates, SearchRange, LookupFlags.Uncontained))
        {
            if (KindOf(found) is not { } name || !IsPlayable(uid, leisure, found, name) || !_examine.InRangeUnOccluded(uid, found, SearchRange))
                continue;

            options[(found, name)] = Games[name].Hobby == hobby ? 4f : name == "picture" ? 0.4f : 1f;
        }

        if (options.Count == 0)
            return false;

        (toy, kind) = _random.Pick(options);
        return true;
    }

    private bool IsPlayable(EntityUid uid, StationVisitorLeisureComponent leisure, EntityUid toy, string kind)
    {
        if (TerminatingOrDeleted(toy)
            || _containers.IsEntityOrParentInContainer(toy)
            || !_prison.Allows(uid, toy)
            || leisure.Bored.TryGetValue(toy, out var until) && _timing.CurTime < until
            || kind is "arcade" or "slots" && !_power.IsPowered(toy))
            return false;

        if (TryComp<StrapComponent>(toy, out var strap) && (!strap.Enabled || strap.BuckledEntities.Count > 0 && !IsOn(uid, toy)))
            return false;

        if (kind == "slots" && (!TryComp<StationVisitorNeedsComponent>(uid, out var needs) || needs.Credits < SlotBet))
            return false;

        // One machine serves one guest, and a board serves its two players.
        var query = EntityQueryEnumerator<StationVisitorLeisureComponent>();
        while (query.MoveNext(out var other, out var busy))
        {
            if (other != uid && busy.Toy == toy && busy.Rival != uid && kind != "picture")
                return false;
        }

        return true;
    }

    private string? KindOf(EntityUid uid)
    {
        if (HasComp<SpaceVillainArcadeComponent>(uid) || HasComp<BlockGameArcadeComponent>(uid))
            return "arcade";
        if (HasComp<TabletopGameComponent>(uid))
            return "board";

        var xform = Transform(uid);
        if (HasComp<InstrumentComponent>(uid))
            return xform.Anchored ? "instrument" : null;
        if (MetaData(uid).EntityPrototype?.ID is not { } id)
            return null;
        if (id.StartsWith("SlotMachine", StringComparison.Ordinal))
            return "slots";
        if (id.StartsWith("FitnessPunchingBag", StringComparison.Ordinal))
            return "bag";
        if (id.StartsWith("FitnessWeight", StringComparison.Ordinal))
            return "weights";

        return xform.Anchored && id.StartsWith("Painting", StringComparison.Ordinal) ? "picture" : null;
    }

    private List<(EntityUid Toy, string Kind)> AllToys()
    {
        if (_timing.CurTime < _toysUntil)
        {
            _toys.RemoveAll(entry => TerminatingOrDeleted(entry.Toy));
            return _toys;
        }

        var query = AllEntityQuery<TransformComponent, MetaDataComponent>();
        _toysUntil = _timing.CurTime + ToyMemory;
        _toys.Clear();
        while (query.MoveNext(out var uid, out _, out var meta))
        {
            // Names are checked first, because this walks over the whole map.
            if (meta.EntityPrototype?.ID is not { } id
                || !(id.Contains("Arcade", StringComparison.Ordinal)
                    || id.StartsWith("SlotMachine", StringComparison.Ordinal)
                    || id.StartsWith("Fitness", StringComparison.Ordinal)
                    || id.EndsWith("Board", StringComparison.Ordinal)
                    || id.EndsWith("Instrument", StringComparison.Ordinal)))
                continue;

            if (KindOf(uid) is { } kind)
                _toys.Add((uid, kind));
        }

        return _toys;
    }

    /// <param name="Pace">Seconds between two visible actions.</param>
    /// <param name="WinChance">Nothing for something that cannot be won.</param>
    private sealed record Game(VisitorHobby Hobby, float Shortest, float Longest, float Pace, float? WinChance);
}

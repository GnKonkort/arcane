using System.Linq;
using Content.Server.Chat.Systems;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Bed.Sleep;
using Content.Shared.Chat;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The past, the mood, and the body language of visitors. Everything that happens to a visitor leaves a feeling here,
/// and the other systems ask for the sum instead of keeping tempers of their own.
/// </summary>
public sealed class StationVisitorPersonaSystem : EntitySystem
{
    public const int GoodMood = 20;
    public const int BadMood = -20;
    private const int Limit = 100;
    private const float AudienceRange = 9f;
    private const float GestureRange = 8f;
    private const float SoundRange = 9f;
    private static readonly TimeSpan GestureGap = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan SoundGap = TimeSpan.FromSeconds(40);
    private static readonly TimeSpan SoundPause = TimeSpan.FromMinutes(2);
    private static readonly string[] Topics = ["origin", "work", "family", "dream", "past"];

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorDriveSystem _drives = default!;
    [Dependency] private readonly LodgerMonitorSystem _lodgers = default!;
    [Dependency] private readonly StationVisitorOrderSystem _orders = default!;
    [Dependency] private readonly StationVisitorBeaconSystem _beacons = default!;
    [Dependency] private readonly StationVisitorReviewSystem _reviews = default!;

    private readonly Dictionary<string, int> _counts = new();
    private readonly List<(MapCoordinates Place, TimeSpan At)> _gestures = new();
    private readonly List<(MapCoordinates Place, TimeSpan At)> _sounds = new();

    public void InitializeVisitor(EntityUid uid)
    {
        if (HasComp<StationVisitorPersonaComponent>(uid))
            return;

        var persona = AddComp<StationVisitorPersonaComponent>(uid);
        foreach (var topic in Topics)
        {
            if (PickKey($"visitor-bio-{topic}") is { } key)
                persona.Facts[topic] = key;
        }

        persona.Hobby = PickHobby(uid);
        if (PickKey($"visitor-bio-hobby-{persona.Hobby.ToString().ToLowerInvariant()}") is { } hobby)
            persona.Facts["hobby"] = hobby;
        persona.NextGesture = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(30f, 90f));
    }

    #region Mood

    /// <summary>
    /// Leaves a feeling. The same reason does not add up, it only lasts longer.
    /// </summary>
    public void Feel(EntityUid uid, string reason, int change, float minutes = 10f)
    {
        if (!TryComp<StationVisitorPersonaComponent>(uid, out var persona))
            return;

        persona.Feelings.RemoveAll(feeling => feeling.Reason == reason);
        persona.Feelings.Add(new VisitorFeeling { Reason = reason, Change = change, Until = _timing.CurTime + TimeSpan.FromMinutes(minutes) });
        _reviews.Note(uid, reason, change);
        Log.Debug($"visitor {ToPrettyString(uid)} feels {reason} {change}, mood {Mood(uid)}");
    }

    public int Mood(EntityUid uid)
    {
        if (!TryComp<StationVisitorPersonaComponent>(uid, out var persona))
            return 0;

        persona.Feelings.RemoveAll(feeling => feeling.Until <= _timing.CurTime);
        var mood = Math.Clamp(persona.Feelings.Sum(feeling => feeling.Change), -Limit, Limit);
        if (mood > BadMood)
            persona.GloomySince = null;
        else
            persona.GloomySince ??= _timing.CurTime;

        return mood;
    }

    public VisitorMood Level(EntityUid uid)
    {
        var mood = Mood(uid);
        return mood >= GoodMood ? VisitorMood.Good : mood <= BadMood ? VisitorMood.Bad : VisitorMood.Calm;
    }

    /// <summary>
    /// How long the visitor has been in a bad mood.
    /// </summary>
    public TimeSpan Gloom(EntityUid uid)
    {
        Mood(uid);
        return CompOrNull<StationVisitorPersonaComponent>(uid)?.GloomySince is { } since ? _timing.CurTime - since : TimeSpan.Zero;
    }

    /// <summary>
    /// The strongest feeling, or nothing when the visitor is at ease.
    /// </summary>
    public string? MainReason(EntityUid uid)
    {
        Mood(uid);
        return CompOrNull<StationVisitorPersonaComponent>(uid)?.Feelings.MaxBy(feeling => Math.Abs(feeling.Change))?.Reason;
    }

    /// <summary>
    /// A line that tells how the visitor is and why.
    /// </summary>
    public string? MoodLine(EntityUid uid)
    {
        if (MainReason(uid) is { } reason && PickKey($"visitor-mood-{reason}") is { } key)
            return key;

        return PickKey($"visitor-mood-{Level(uid).ToString().ToLowerInvariant()}");
    }

    #endregion

    #region Past

    /// <summary>
    /// A guest who comes back has the life story it told before.
    /// </summary>
    public void Restore(EntityUid uid, StationVisitorArchiveEntry entry)
    {
        if (!TryComp<StationVisitorPersonaComponent>(uid, out var persona) || entry.Facts.Count == 0)
            return;

        persona.Facts = new Dictionary<string, string>(entry.Facts);
        if (Enum.TryParse<VisitorHobby>(entry.Hobby, out var hobby))
            persona.Hobby = hobby;
    }

    public string? Fact(EntityUid uid, string topic)
    {
        return CompOrNull<StationVisitorPersonaComponent>(uid)?.Facts.GetValueOrDefault(topic);
    }

    /// <summary>
    /// A conversation about the lives or the moods of the two. Every answer is true for the one who gives it.
    /// </summary>
    public List<string>? PickTalk(EntityUid uid, EntityUid partner)
    {
        if (!TryComp<StationVisitorPersonaComponent>(uid, out var persona) || !TryComp<StationVisitorPersonaComponent>(partner, out var other))
            return null;

        var topics = other.Facts.Keys.Where(topic => !persona.Discussed.Contains((partner, topic))).ToList();
        topics.Add("mood");
        var picked = _random.Pick(topics);
        var answer = picked == "mood" ? MoodLine(partner) : other.Facts[picked];
        if (answer == null || PickKey($"visitor-talk-ask-{picked}") is not { } question)
            return null;

        persona.Discussed.Add((partner, picked));
        var lines = new List<string> { question, answer };
        if (picked != "mood" && persona.Facts.TryGetValue(picked, out var own) && own != answer && _random.Prob(0.4f))
        {
            other.Discussed.Add((uid, picked));
            lines.Add(own);
            AddKey(lines, $"visitor-talk-react-{CharacterKey(partner)}");
            return lines;
        }

        AddKey(lines, picked == "mood" ? $"visitor-talk-mood-{Level(partner).ToString().ToLowerInvariant()}" : $"visitor-talk-react-{CharacterKey(uid)}");
        return lines;
    }

    private void AddKey(List<string> lines, string prefix)
    {
        if (PickKey(prefix) is { } key)
            lines.Add(key);
    }

    private VisitorHobby PickHobby(EntityUid uid)
    {
        if (TryComp<StationVisitorSocialComponent>(uid, out var social))
        {
            if (StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Bookworm))
                return VisitorHobby.Books;
            if (StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Alcoholic))
                return VisitorHobby.Food;
            if (social.Character == StationVisitorCharacter.Aggressive && _random.Prob(0.5f))
                return VisitorHobby.Sport;
        }

        return _random.Pick(Enum.GetValues<VisitorHobby>());
    }

    #endregion

    #region Body language

    /// <summary>
    /// Now and then a visitor does something small and silent that fits the place and the mood. Nobody does it for an empty room.
    /// </summary>
    public void TickGesture(EntityUid uid)
    {
        if (!TryComp<StationVisitorPersonaComponent>(uid, out var persona) || _timing.CurTime < persona.NextGesture)
            return;

        persona.NextGesture = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(100f, 220f));
        var here = _transform.GetMapCoordinates(uid);
        if (!IsFree(_gestures, here, GestureRange, GestureGap) || !HasAudience(here))
        {
            persona.NextGesture = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(15f, 35f));
            return;
        }

        Gesture(uid, PickContext(uid));
    }

    /// <summary>
    /// A silent action in words, such as a look at the watch.
    /// </summary>
    public bool Gesture(EntityUid uid, string context)
    {
        if (HasComp<SleepingComponent>(uid) || PickKey($"visitor-gesture-{context}") is not { } key)
            return false;

        _gestures.Add((_transform.GetMapCoordinates(uid), _timing.CurTime));
        _chat.TrySendInGameICMessage(uid, Loc.GetString(key), InGameICChatType.Emote, ChatTransmitRange.Normal, hideLog: true, checkRadioPrefix: false, ignoreActionBlocker: true, checkEmote: false);
        return true;
    }

    /// <summary>
    /// An emotion with a voice. It always has a reason, and a company shares one pause, so a bar does not sigh in chorus.
    /// </summary>
    public bool Sound(EntityUid uid, string emote, bool urgent = false)
    {
        if (!TryComp<StationVisitorPersonaComponent>(uid, out var persona) || _timing.CurTime < persona.NextSound)
            return false;

        var here = _transform.GetMapCoordinates(uid);
        if (!IsFree(_sounds, here, SoundRange, urgent ? TimeSpan.FromSeconds(8) : SoundGap))
            return false;

        persona.NextSound = _timing.CurTime + (urgent ? TimeSpan.FromSeconds(45) : SoundPause);
        _sounds.Add((here, _timing.CurTime));
        _chat.TryEmoteWithChat(uid, emote, ignoreActionBlocker: true);
        return true;
    }

    private string PickContext(EntityUid uid)
    {
        var options = new List<string> { "idle", CharacterKey(uid) };
        var level = Level(uid);
        if (level != VisitorMood.Calm)
            options.Add(level == VisitorMood.Good ? "good" : "bad");
        if (_lodgers.IsNapping(uid))
            return "nap";
        if (_orders.IsDining(uid))
            return "wait";
        if (_lodgers.IsHome(uid))
            return _random.Prob(0.6f) ? "room" : _random.Pick(options);
        if (_drives.IsSeated(uid))
            options.Add("seated");

        var place = _beacons.PlaceAt(uid, 9f) switch
        {
            StationVisitorBeaconPurpose.Bar => "bar",
            StationVisitorBeaconPurpose.Cafeteria => "cafeteria",
            StationVisitorBeaconPurpose.Library => "library",
            StationVisitorBeaconPurpose.Corridor => "corridor",
            _ => null,
        };
        if (place != null)
            options.Add(place);

        return _random.Pick(options);
    }

    private bool HasAudience(MapCoordinates here)
    {
        var query = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapID == here.MapId && _transform.GetMapCoordinates(uid, xform).InRange(here, AudienceRange))
                return true;
        }

        return false;
    }

    private bool IsFree(List<(MapCoordinates Place, TimeSpan At)> recent, MapCoordinates here, float range, TimeSpan gap)
    {
        recent.RemoveAll(entry => _timing.CurTime - entry.At > gap);
        return !recent.Exists(entry => entry.Place.InRange(here, range));
    }

    #endregion

    public string? PickKey(string prefix)
    {
        if (!_counts.TryGetValue(prefix, out var count))
        {
            while (Loc.HasString($"{prefix}-{count + 1}"))
            {
                count++;
            }

            _counts[prefix] = count;
        }

        return count == 0 ? null : $"{prefix}-{_random.Next(1, count + 1)}";
    }

    private string CharacterKey(EntityUid uid)
    {
        return StationVisitorPersonality.Key(CompOrNull<StationVisitorSocialComponent>(uid)?.Character ?? StationVisitorCharacter.Calm);
    }
}

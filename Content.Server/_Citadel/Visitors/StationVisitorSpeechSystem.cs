using Content.Server.Chat.Systems;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Bed.Sleep;
using Content.Shared.Chat;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Systems;
using Content.Shared.Random.Helpers;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The single place where a visitor or a lodger opens its mouth. It picks the line from what happens around the speaker.
/// Lines are found by number, so a new one only needs the next locale key: visitor-say-(subject)-(number),
/// visitor-say-(subject)-(character)-(number), visitor-chat-(subject)-(number)-(a, b, c, ...) or visitor-sex-(phase)-(number).
/// </summary>
public sealed partial class StationVisitorSpeechSystem : EntitySystem
{
    private const int MemorySize = 14;
    private const int CharacterWeight = 3;
    private const float PersonalTalkChance = 0.5f;
    private const float NeighbourRange = 9f;
    private static readonly TimeSpan NeighbourMemory = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan NeighbourGap = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan UrgentCooldown = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ReactionCooldown = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ContextCooldown = TimeSpan.FromMinutes(4);

    // The last resort may come back sooner, because it has the largest pool.
    private static readonly TimeSpan GeneralCooldown = TimeSpan.FromMinutes(2);

    // Both people in an act and those who see it make no small talk for this long after each action.
    private static readonly TimeSpan IntimateSilence = TimeSpan.FromSeconds(12);

    private const string General = "mono";

    // These subjects have lines written for each character in the personality file.
    private static readonly HashSet<string> PersonalityLines =
    [
        General, "hurt", "rough", "strip", "gift", "heal", "revive", "genitals", "breasts", "watch", "flee",
    ];

    // A narrow subject may also use the lines of a wider one.
    private static readonly Dictionary<string, string> Wider = new()
    {
        ["wait-drink"] = "wait",
        ["wait-dish"] = "wait",
        ["crew-medical"] = "crew",
        ["crew-security"] = "crew",
        ["crew-engineering"] = "crew",
        ["crew-science"] = "crew",
        ["crew-cargo"] = "crew",
        ["crew-service"] = "crew",
        ["crew-command"] = "crew",
    };

    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorDriveSystem _drives = default!;
    [Dependency] private readonly StationVisitorMindSystem _mind = default!;
    [Dependency] private readonly StationVisitorSocialSystem _social = default!;
    [Dependency] private readonly StationVisitorTraitorSystem _traitors = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;

    private readonly Dictionary<string, int> _counts = new();
    private readonly List<HeardLine> _heard = new();
    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextUpdate)
            return;

        _nextUpdate = _timing.CurTime + TimeSpan.FromSeconds(0.5);
        _heard.RemoveAll(line => _timing.CurTime - line.At > NeighbourMemory);
        var query = EntityQueryEnumerator<StationVisitorComponent, StationVisitorSocialComponent>();
        while (query.MoveNext(out var uid, out var visitor, out var social))
        {
            if (!_mobState.IsAlive(uid) || _traitors.IsRevealed(uid))
                continue;

            var speech = Speech(uid);
            SayPending(uid, speech);
            UpdateIntimate(uid, visitor, social, speech);

            // The small talk is about being a guest here.
            if (!HasComp<CallWorkerComponent>(uid) && _timing.CurTime >= speech.NextRemark)
                TryRemark(uid, visitor, social, speech);
        }
    }

    /// <summary>
    /// A direct reply to somebody. It is always said.
    /// </summary>
    public void Answer(EntityUid uid, string context, EntityUid? listener = null, params (string, object)[] args)
    {
        var speech = Speech(uid);
        if (PickLine(uid, speech, Prefixes(uid, context), true) is { } key)
            Utter(uid, speech, key, listener, args);
    }

    /// <summary>
    /// A direct reply to something that comes again and again, such as a bandage after a bandage. Only the first one gets words.
    /// </summary>
    public bool AnswerRarely(EntityUid uid, string context, EntityUid? listener = null)
    {
        return Subject(uid, Speech(uid), context, listener, UrgentCooldown);
    }

    /// <summary>
    /// A direct reply with text of its own, such as the request itself or the payment.
    /// </summary>
    public void AnswerText(EntityUid uid, string text, EntityUid? listener = null)
    {
        var speech = Speech(uid);
        if (_timing.CurTime - speech.LastSaid < TimeSpan.FromSeconds(1))
        {
            speech.Pending = new VisitorPendingLine(_timing.CurTime + TimeSpan.FromSeconds(2.5), null, text, listener, true);
            return;
        }

        Send(uid, speech, text, listener);
    }

    /// <summary>
    /// The latest line of the visitor and its number, to notice a new one.
    /// </summary>
    public (int Count, string Text) LastText(EntityUid uid)
    {
        var speech = Speech(uid);
        return (speech.Said, speech.LastText);
    }

    /// <summary>
    /// One of the prepared lines of a conversation or a farewell, with the right gender forms.
    /// </summary>
    public void SayLine(EntityUid uid, string key, EntityUid? listener = null, params (string, object)[] args)
    {
        Utter(uid, Speech(uid), key, listener, args);
    }

    /// <summary>
    /// Danger and pain. It ends an intimate scene at once and only waits for the same subject.
    /// </summary>
    public bool Urgent(EntityUid uid, string context, EntityUid? listener = null)
    {
        EndIntimate(uid);
        return Subject(uid, Speech(uid), context, listener, UrgentCooldown);
    }

    /// <summary>
    /// A response to something seen. Somebody who is busy with a partner does not give it.
    /// </summary>
    public bool React(EntityUid uid, string context, EntityUid? listener = null)
    {
        return !IsIntimate(uid) && Subject(uid, Speech(uid), context, listener, ReactionCooldown);
    }

    /// <summary>
    /// A remark about the current business. It gives way to anything more important.
    /// </summary>
    public bool Remark(EntityUid uid, string context, EntityUid? listener = null)
    {
        return CanSmallTalk(uid) && Subject(uid, Speech(uid), context, listener, ContextCooldown);
    }

    /// <summary>
    /// A line that follows shortly, so it does not stick to the one before it and a crowd does not speak in chorus.
    /// </summary>
    public void SayLater(EntityUid uid, string context, float seconds, EntityUid? listener = null, bool urgent = false)
    {
        // A payment or an answer that already waits is more important.
        var speech = Speech(uid);
        if (speech.Pending?.Text == null)
            speech.Pending = new VisitorPendingLine(_timing.CurTime + TimeSpan.FromSeconds(seconds), context, null, listener, urgent);
    }

    /// <summary>
    /// A player asked for a chat. The visitor talks about what matters to it now, and general small talk comes last.
    /// </summary>
    public void Chat(EntityUid uid, EntityUid user)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return;

        var speech = Speech(uid);
        foreach (var context in ListContexts(uid, visitor, social, user))
        {
            if (IsCooling(speech, context) || PickLine(uid, speech, Prefixes(uid, context), false) is not { } key)
                continue;

            StartCooldown(speech, context);
            Utter(uid, speech, key, user);
            return;
        }

        Answer(uid, General, user);
    }

    /// <summary>
    /// False while the visitor is in an intimate scene, has just seen one, or sleeps.
    /// </summary>
    public bool CanSmallTalk(EntityUid uid)
    {
        return !_mind.IsPanicking(uid) && !IsIntimate(uid) && !SeesIntimacy(uid) && !HasComp<SleepingComponent>(uid);
    }

    /// <summary>
    /// Picks a conversation in which every reply belongs to the line before it. Null when this is no time to chat.
    /// </summary>
    public List<string>? PickDialogue(EntityUid uid, EntityUid partner)
    {
        if (!CanSmallTalk(uid)
            || !CanSmallTalk(partner)
            || !TryComp<StationVisitorComponent>(uid, out var visitor)
            || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return null;

        var speech = Speech(uid);
        var contexts = ListContexts(uid, visitor, social, partner);
        if (contexts.Exists(DangerContexts.Contains))
            return null;

        // Talk about themselves comes before prepared scenes, until they know each other.
        if (_random.Prob(PersonalTalkChance) && _persona.PickTalk(uid, partner) is { } personal)
            return personal;

        foreach (var context in contexts)
        {
            var subject = "chat-" + context;
            var openings = Openings(context);
            openings.RemoveAll(line => IsStale(uid, speech, line[0]));
            if (openings.Count == 0 || context != General && IsCooling(speech, subject))
                continue;

            StartCooldown(speech, subject);

            // The other one must not open with the same subject right after this conversation.
            StartCooldown(Speech(partner), subject);
            return _random.Pick(openings);
        }

        var general = Openings(General);
        return general.Count > 0 ? _random.Pick(general) : null;
    }

    public void NoteMet(EntityUid uid, EntityUid partner)
    {
        var met = Speech(uid).Met;
        met[partner] = met.GetValueOrDefault(partner) + 1;
    }

    private void TryRemark(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, StationVisitorSpeechComponent speech)
    {
        if (speech.NextRemark == TimeSpan.Zero)
        {
            speech.NextRemark = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(15f, 60f));
            return;
        }

        speech.NextRemark = _timing.CurTime + TimeSpan.FromSeconds(5);
        if (social.Busy || social.TalkUser != null || speech.Pending != null || !CanSmallTalk(uid) || HearsSpeech(uid))
            return;

        // Nobody around means nobody to say it to.
        if (!TryFindListener(uid, out var listener))
        {
            speech.NextRemark = _timing.CurTime + TimeSpan.FromSeconds(12);
            return;
        }

        foreach (var context in ListContexts(uid, visitor, social, listener))
        {
            if (IsCooling(speech, context) || PickLine(uid, speech, Prefixes(uid, context), false) is not { } key)
                continue;

            StartCooldown(speech, context);
            Utter(uid, speech, key, ListenerContexts.Contains(context) ? listener : null);
            var pause = social.Character switch
            {
                StationVisitorCharacter.Lively or StationVisitorCharacter.Cheerful => _random.NextFloat(50f, 100f),
                StationVisitorCharacter.Shy => _random.NextFloat(90f, 180f),
                _ => _random.NextFloat(70f, 130f),
            };
            speech.NextRemark = _timing.CurTime + TimeSpan.FromSeconds(pause);
            return;
        }

        speech.NextRemark = _timing.CurTime + TimeSpan.FromSeconds(20);
    }

    private void SayPending(EntityUid uid, StationVisitorSpeechComponent speech)
    {
        if (speech.Pending is not { } line || _timing.CurTime < line.At)
            return;

        speech.Pending = null;
        var listener = Exists(line.Listener) ? line.Listener : null;
        if (line.Text != null)
            Send(uid, speech, line.Text, listener);
        else if (line.Context != null && line.Urgent)
            Urgent(uid, line.Context, listener);
        else if (line.Context != null)
            Remark(uid, line.Context, listener);
    }

    private bool Subject(EntityUid uid, StationVisitorSpeechComponent speech, string context, EntityUid? listener, TimeSpan cooldown)
    {
        if (IsCooling(speech, context) || PickLine(uid, speech, Prefixes(uid, context), true) is not { } key)
            return false;

        speech.Cooldowns[context] = _timing.CurTime + cooldown;
        Utter(uid, speech, key, listener);
        return true;
    }

    private bool IsCooling(StationVisitorSpeechComponent speech, string context)
    {
        return speech.Cooldowns.TryGetValue(context, out var until) && until > _timing.CurTime;
    }

    private void StartCooldown(StationVisitorSpeechComponent speech, string context)
    {
        speech.Cooldowns[context] = _timing.CurTime + (context == General ? GeneralCooldown : context is "fire" or "air" or "fight" ? UrgentCooldown : ContextCooldown);
    }

    /// <summary>
    /// Every group of lines that suits this subject and this character. The weight favours the personal ones.
    /// </summary>
    private List<(string Prefix, int Weight)> Prefixes(EntityUid uid, string context)
    {
        var character = CharacterKey(uid);
        var found = new List<(string Prefix, int Weight)>();
        for (var name = context; name != null; name = Wider.GetValueOrDefault(name))
        {
            found.Add(($"visitor-say-{name}", 1));
            found.Add(($"visitor-say-{name}-{character}", CharacterWeight));
        }

        if (PersonalityLines.Contains(context))
            found.Add(($"station-visitor-{character}-{context}", CharacterWeight));
        if (context == General)
            found.Add(("station-visitor-mono", 1));
        return found;
    }

    /// <summary>
    /// A line this visitor and its neighbours have not said lately. When a reply is due anyway, the oldest one will do.
    /// </summary>
    private string? PickLine(EntityUid uid, StationVisitorSpeechComponent speech, List<(string Prefix, int Weight)> prefixes, bool always)
    {
        var fresh = new Dictionary<string, float>();
        string? oldest = null;
        var oldestAt = int.MaxValue;
        foreach (var (prefix, weight) in prefixes)
        {
            var count = Count(prefix, string.Empty);
            for (var i = 1; i <= count; i++)
            {
                var key = $"{prefix}-{i}";
                if (!IsStale(uid, speech, key))
                {
                    fresh[key] = weight;
                    continue;
                }

                var at = speech.Recent.LastIndexOf(key);
                if (at >= oldestAt)
                    continue;

                oldestAt = at;
                oldest = key;
            }
        }

        if (fresh.Count > 0)
            return _random.Pick(fresh);

        return always ? oldest : null;
    }

    private bool IsStale(EntityUid uid, StationVisitorSpeechComponent speech, string key)
    {
        if (speech.Recent.Contains(key))
            return true;

        var here = _transform.GetMapCoordinates(uid);
        return _heard.Exists(line => line.Key == key && line.Place.InRange(here, NeighbourRange));
    }

    /// <summary>
    /// Somebody nearby has just said something, so this visitor lets it end.
    /// </summary>
    private bool HearsSpeech(EntityUid uid)
    {
        var here = _transform.GetMapCoordinates(uid);
        return _heard.Exists(line => _timing.CurTime - line.At < NeighbourGap && line.Place.InRange(here, NeighbourRange));
    }

    private int Count(string prefix, string suffix)
    {
        var name = prefix + suffix;
        if (_counts.TryGetValue(name, out var count))
            return count;

        while (Loc.HasString($"{prefix}-{count + 1}{suffix}"))
            count++;

        _counts[name] = count;
        return count;
    }

    private List<List<string>> Openings(string context)
    {
        var found = new List<List<string>>();
        var prefix = "visitor-chat-" + context;
        var count = Count(prefix, "-a");
        for (var i = 1; i <= count; i++)
        {
            var lines = new List<string>();
            for (var letter = 'a'; Loc.HasString($"{prefix}-{i}-{letter}"); letter++)
                lines.Add($"{prefix}-{i}-{letter}");
            found.Add(lines);
        }

        if (context != General)
            return found;

        foreach (var topic in _proto.EnumeratePrototypes<StationVisitorDialogueTopicPrototype>())
        {
            if (topic.Sex)
                continue;

            foreach (var dialogue in topic.Dialogues)
            {
                if (dialogue.Lines.Count > 0)
                    found.Add(new List<string>(dialogue.Lines));
            }
        }

        return found;
    }

    private void Utter(EntityUid uid, StationVisitorSpeechComponent speech, string key, EntityUid? listener, params (string, object)[] args)
    {
        speech.Recent.Remove(key);
        speech.Recent.Add(key);
        if (speech.Recent.Count > MemorySize)
            speech.Recent.RemoveAt(0);

        var all = new List<(string, object)>(args)
        {
            ("a", IsFemale(uid) ? "а" : string.Empty),
            ("sya", IsFemale(uid) ? "ась" : "ся"),
            ("ta", listener is { } other && IsFemale(other) ? "а" : string.Empty),
        };
        Send(uid, speech, Loc.GetString(key, all.ToArray()), listener, key);
    }

    private void Send(EntityUid uid, StationVisitorSpeechComponent speech, string text, EntityUid? listener, string key = "")
    {
        speech.LastSaid = _timing.CurTime;
        speech.LastText = text;
        speech.Said++;
        _heard.Add(new HeardLine(key, _transform.GetMapCoordinates(uid), _timing.CurTime));
        if (listener is { } other)
            _mind.LookAt(uid, other);

        _chat.TrySendInGameICMessage(uid, text, InGameICChatType.Speak, false, checkRadioPrefix: false, ignoreActionBlocker: true);
        _mind.NoteSpoke(uid);
    }

    /// <summary>
    /// Russian past tense and short adjectives change with the gender, and the lines take the ending as an argument.
    /// </summary>
    private bool IsFemale(EntityUid uid)
    {
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var humanoid))
            return false;

        return humanoid.Gender switch
        {
            Gender.Female => true,
            Gender.Male => false,
            _ => humanoid.Sex == Sex.Female,
        };
    }

    private string CharacterKey(EntityUid uid)
    {
        return StationVisitorPersonality.Key(CompOrNull<StationVisitorSocialComponent>(uid)?.Character ?? StationVisitorCharacter.Calm);
    }

    private StationVisitorSpeechComponent Speech(EntityUid uid)
    {
        return EnsureComp<StationVisitorSpeechComponent>(uid);
    }

    private readonly record struct HeardLine(string Key, MapCoordinates Place, TimeSpan At);
}

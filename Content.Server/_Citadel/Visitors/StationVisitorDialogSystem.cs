using System.Linq;
using Content.Server.Chat.Systems;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Chat;
using Content.Shared.Damage.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The conversation window. The player picks a line, the character says it aloud, and a moment later the visitor answers.
/// Everything the visitor says while the window is open shows up in it.
/// </summary>
public sealed class StationVisitorDialogSystem : EntitySystem
{
    private const string Root = "root";
    private const string About = "about";
    private const string Chat = "chat";
    private const string Leave = "leave";
    private const string Papers = "papers";
    private const int HurtAmount = 15;
    private const float TalkRange = 2f;
    private const int TasksInLine = 3;

    private static readonly string[] PaperQuestions = ["name", "birth", "origin", "job", "reason", "total"];

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.2);

    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly LodgerMonitorSystem _lodgers = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly StationVisitorDeskSystem _desks = default!;
    [Dependency] private readonly StationVisitorDriveSystem _drives = default!;
    [Dependency] private readonly StationVisitorMindSystem _mind = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly StationVisitorSocialSystem _social = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly CallWorkerSystem _workers = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<StationVisitorComponent, GetVerbsEvent<AlternativeVerb>>(OnAltVerbs);
        SubscribeLocalEvent<StationVisitorComponent, GetVerbsEvent<InteractionVerb>>(OnVerbs);
        Subs.BuiEvents<StationVisitorComponent>(StationVisitorUiKey.Key, subs =>
        {
            subs.Event<StationVisitorChoiceMessage>(OnChoice);
        });
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + CheckInterval;
        var talks = new List<Entity<StationVisitorTalkComponent, StationVisitorComponent>>();
        var query = EntityQueryEnumerator<StationVisitorTalkComponent, StationVisitorComponent>();
        while (query.MoveNext(out var uid, out var talk, out var visitor))
        {
            talks.Add((uid, talk, visitor));
        }

        foreach (var ent in talks)
        {
            UpdateTalk(ent);
        }
    }

    private void OnAltVerbs(Entity<StationVisitorComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || args.User == ent.Owner || !args.CanAccess && !_desks.CanTalkAcross(ent, args.User))
            return;

        // The highest priority makes this the one that Alt+click runs.
        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("station-visitor-verb"),
            Priority = 100,
            Act = () => Open(ent, user),
        });
    }

    private void OnVerbs(Entity<StationVisitorComponent> ent, ref GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanInteract || args.User == ent.Owner || !args.CanAccess && !_desks.CanTalkAcross(ent, args.User))
            return;

        var user = args.User;
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("station-visitor-verb"),
            Act = () => Open(ent, user),
        });
    }

    private void Open(Entity<StationVisitorComponent> ent, EntityUid user)
    {
        if (!CanReach(ent, user) || _ui.IsUiOpen(ent.Owner, StationVisitorUiKey.Key, user))
            return;

        if (_social.RefusesTalk(ent, user))
        {
            _speech.Answer(ent, "refuse", user);
            return;
        }

        if (_mind.IsPanicking(ent))
        {
            _speech.Answer(ent, "talk-panic", user);
            return;
        }

        if (TryComp<StationVisitorTalkComponent>(ent, out var old) && old.User != user)
        {
            _speech.Answer(ent, "talk-occupied", user);
            return;
        }

        var talk = EnsureComp<StationVisitorTalkComponent>(ent);
        talk.User = user;
        talk.Menu = Root;
        talk.Action = null;
        talk.Line = string.Empty;
        talk.Heard = _speech.LastText(ent);
        _ui.TryOpenUi(ent.Owner, StationVisitorUiKey.Key, user);
        Refresh((ent, talk, ent.Comp));

        // Small talk of its own must not run into the greeting.
        if (_workers.IsWorker(ent))
        {
            _speech.Answer(ent, _workers.Greeting(ent), user);
            return;
        }

        _speech.Answer(ent, _persona.Level(ent) switch
        {
            VisitorMood.Good => "talk-hello-good",
            VisitorMood.Bad => "talk-hello-bad",
            _ => "talk-hello",
        }, user);
    }

    /// <summary>
    /// The window does not check the distance by itself, because a talk also goes through the glass of a desk.
    /// </summary>
    private bool CanReach(EntityUid uid, EntityUid user)
    {
        return _interaction.InRangeUnobstructed(user, uid, TalkRange) || _desks.CanTalkAcross(uid, user);
    }

    private void UpdateTalk(Entity<StationVisitorTalkComponent, StationVisitorComponent> ent)
    {
        var (uid, talk, _) = ent;
        if (!Exists(talk.User) || !_ui.IsUiOpen(uid, StationVisitorUiKey.Key, talk.User))
        {
            RemComp<StationVisitorTalkComponent>(uid);
            return;
        }

        if (!CanReach(uid, talk.User))
        {
            Close(ent);
            return;
        }

        var heard = _speech.LastText(uid);
        if (heard.Count != talk.Heard.Count)
        {
            talk.Heard = heard;
            talk.Line = heard.Text;
            Refresh(ent);
        }

        if (talk.Action is not { } action || _timing.CurTime < talk.ActAt)
            return;

        talk.Action = null;
        Act(ent, action);
        if (HasComp<StationVisitorTalkComponent>(uid))
            Refresh(ent);
    }

    private void OnChoice(Entity<StationVisitorComponent> ent, ref StationVisitorChoiceMessage args)
    {
        var id = args.Id;
        if (!TryComp<StationVisitorTalkComponent>(ent, out var talk)
            || talk.User != args.Actor
            || talk.Action != null
            || talk.Options.Find(option => option.Id == id) is not { } picked)
            return;

        // The character says exactly what stands in the window.
        _chat.TrySendInGameICMessage(args.Actor, picked.Text, InGameICChatType.Speak, ChatTransmitRange.Normal, checkRadioPrefix: false, checkEmote: false);
        talk.Action = id;
        talk.ActAt = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(1f, 1.6f));
        Refresh((ent, talk, ent.Comp));
    }

    private void Act(Entity<StationVisitorTalkComponent, StationVisitorComponent> ent, string action)
    {
        var (uid, talk, visitor) = ent;
        var user = talk.User;
        var guest = new Entity<StationVisitorComponent>(uid, visitor);
        if (_workers.IsWorker(uid))
        {
            if (_workers.Act(guest, user, action))
                Close(ent);
            return;
        }

        switch (action)
        {
            case "purpose":
                _visitors.TellPurpose(guest, user);
                break;
            case "needs":
                TellNeeds(guest, user);
                break;
            case "mood":
                if (_persona.MoodLine(uid) is { } mood)
                    _speech.SayLine(uid, mood, user);
                break;
            case "about":
                talk.Menu = About;
                _speech.Answer(uid, "talk-about", user);
                break;
            case "origin" or "work" or "family" or "dream" or "past" or "hobby":
                if (_persona.Fact(uid, action) is { } fact)
                    _speech.SayLine(uid, fact, user);
                talk.Told.Add(action);
                break;
            case "papers":
                talk.Menu = Papers;
                _speech.Answer(uid, "talk-papers", user);
                break;
            case "ask-name" or "ask-birth" or "ask-origin" or "ask-job" or "ask-reason" or "ask-total":
                _desks.AnswerQuestion(uid, user, action["ask-".Length..]);
                break;
            case "chat":
                if (_social.TryTalk(guest, user))
                    talk.Menu = Chat;
                break;
            case "kind" or "joke" or "rude":
                Reply(guest, user, action);
                talk.Menu = Root;
                break;
            case "doctor":
                _drives.Unblock(uid, VisitorDrive.Treatment);
                _speech.Answer(uid, "talk-doctor", user);
                break;
            case "gift":
                GiveGift(guest, user);
                break;
            case "follow":
                _visitors.StartFollowing(guest, user);
                Close(ent);
                break;
            case "stay":
                _visitors.StopFollowing(guest, user);
                break;
            case "contacts":
                _social.TryExchangeContacts(guest, user);
                break;
            case "leave":
                talk.Menu = Leave;
                _speech.Answer(uid, "talk-leave", user);
                break;
            case "leave-yes":
                _persona.Feel(uid, "sent-away", -15);
                _visitors.AskToLeave(guest);
                Close(ent);
                break;
            case "leave-no":
                talk.Menu = Root;
                _speech.Answer(uid, "talk-relief", user);
                break;
            case "back":
                talk.Menu = Root;
                _speech.Answer(uid, "talk-back", user);
                break;
            case "bye":
                _speech.Answer(uid, _persona.Level(uid) == VisitorMood.Bad ? "talk-bye-bad" : "talk-bye", user);
                Close(ent);
                break;
        }
    }

    private void TellNeeds(Entity<StationVisitorComponent> ent, EntityUid user)
    {
        var tasks = _lodgers.TaskTexts(ent);
        if (tasks.Count == 0)
        {
            _speech.Answer(ent, "talk-nothing", user);
            return;
        }

        _speech.AnswerText(ent, string.Join(" ", tasks.Take(TasksInLine)), user);
    }

    /// <summary>
    /// The same words land differently: a joke cheers up one visitor and annoys another.
    /// </summary>
    private void Reply(Entity<StationVisitorComponent> ent, EntityUid user, string tone)
    {
        var character = CompOrNull<StationVisitorSocialComponent>(ent)?.Character ?? StationVisitorCharacter.Calm;
        var liked = tone switch
        {
            "kind" => character != StationVisitorCharacter.Aggressive,
            "joke" => character is StationVisitorCharacter.Lively or StationVisitorCharacter.Cheerful or StationVisitorCharacter.Curious,
            _ => false,
        };

        _speech.Answer(ent, $"talk-{tone}-{(liked ? "liked" : "disliked")}", user);
        _social.Thank(ent, user, liked ? 3 : tone == "rude" ? -6 : -1, liked ? "talk" : "rude");
        if (liked)
            _persona.Feel(ent, "company", 8);
        else if (tone == "rude")
            _persona.Feel(ent, "insulted", -12);

        if (liked && tone == "joke")
            _persona.Sound(ent, "Laugh");
    }

    private void GiveGift(Entity<StationVisitorComponent> ent, EntityUid user)
    {
        if (_hands.GetActiveItem(user) is not { } item || !_visitors.TryGiveGift(ent, user, item))
        {
            _speech.Answer(ent, "talk-no-gift", user);
            return;
        }

        _persona.Feel(ent, "gift", 15);
    }

    private void Close(Entity<StationVisitorTalkComponent, StationVisitorComponent> ent)
    {
        _ui.CloseUi(ent.Owner, StationVisitorUiKey.Key, ent.Comp1.User);
        RemComp<StationVisitorTalkComponent>(ent);
    }

    private void Refresh(Entity<StationVisitorTalkComponent, StationVisitorComponent> ent)
    {
        var (uid, talk, visitor) = ent;
        talk.Options = ListOptions(ent);
        var mood = Loc.GetString($"station-visitor-mood-{_persona.Level(uid).ToString().ToLowerInvariant()}");
        _ui.SetUiState(uid, StationVisitorUiKey.Key, new StationVisitorBuiState(
            Name(uid),
            Loc.GetString("station-visitor-subtitle", ("job", visitor.JobName), ("mood", mood), ("rank", _social.RankFor(uid, talk.User))),
            talk.Line,
            talk.Options,
            talk.Action != null));
    }

    private List<StationVisitorDialogOption> ListOptions(Entity<StationVisitorTalkComponent, StationVisitorComponent> ent)
    {
        var (uid, talk, visitor) = ent;
        var options = new List<StationVisitorDialogOption>();
        if (_workers.IsWorker(uid))
        {
            foreach (var option in _workers.ListOptions(uid, talk.User))
            {
                Add(option);
            }

            return options;
        }

        switch (talk.Menu)
        {
            case About:
                foreach (var topic in new[] { "origin", "work", "family", "hobby", "past", "dream" })
                {
                    if (!talk.Told.Contains(topic) && _persona.Fact(uid, topic) != null)
                        Add(topic);
                }

                Add("back");
                return options;
            case Papers:
                foreach (var question in PaperQuestions)
                {
                    Add($"ask-{question}");
                }

                Add("back");
                return options;
            case Chat:
                Add("kind");
                Add("joke");
                Add("rude");
                return options;
            case Leave:
                Add("leave-yes");
                Add("leave-no");
                return options;
        }

        if (HasComp<LodgerComponent>(uid))
            Add("needs");
        else if (!visitor.Completed && !_prison.IsPrisoner(uid))
            Add("purpose");
        if (_desks.CanAsk(uid, talk.User))
            Add("papers");
        Add("mood");
        Add("about");
        Add("chat");
        if (TryComp<DamageableComponent>(uid, out var damage) && damage.TotalDamage > HurtAmount)
            Add("doctor");
        if (_hands.GetActiveItem(talk.User) is { } item)
            options.Add(new StationVisitorDialogOption("gift", Loc.GetString("station-visitor-option-gift", ("item", Name(item)))));
        if (_social.CanOfferContacts(uid, talk.User))
            Add("contacts");
        if (!visitor.Leaving)
        {
            Add(visitor.FollowTarget == null ? "follow" : "stay");
            if (!_prison.IsPrisoner(uid))
                Add("leave");
        }

        Add("bye");
        return options;

        void Add(string id)
        {
            options.Add(new StationVisitorDialogOption(id, Loc.GetString($"station-visitor-option-{id}")));
        }
    }
}

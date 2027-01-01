using System.Linq;
using System.Numerics;
using Content.Server._Citadel.NPC;
using Content.Server.AlertLevel;
using Content.Server.Cargo.Systems;
using Content.Server.Humanoid;
using Content.Server.NPC.HTN;
using Content.Server.Station.Systems;
using Content.Shared._Arcane.Body.Part;
using Content.Shared._Arcane.ErpPanel;
using Content.Shared._Arcane.ErpPanel.Requirements;
using Content.Shared._Arcane.ERP;
using Content.Shared._Citadel.ERP;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Medical;
using Content.Shared.Medical.Healing;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Visitor conversations, reactions, personal reputation, and friend recall.
/// </summary>
public sealed partial class StationVisitorSocialSystem : EntitySystem
{
    private const float TalkRange = 4f;
    private const float WitnessRange = 10f;
    private const float PhraseDelay = 2.5f;
    private const int OrderCancelDamage = 5;
    private const string SmallTalk = "SmallTalk";

    // Two free visitors sometimes talk about each other instead of the station.
    private const float ProposalChance = 0.2f;

    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly VisitorPresetSystem _presets = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly StationSystem _stations = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly StationVisitorTraitorSystem _traitors = default!;
    [Dependency] private readonly HumanoidAppearanceSystem _humanoid = default!;
    [Dependency] private readonly SharedErpPanelSystem _erp = default!;
    [Dependency] private readonly ErpJumpsuitFlySystem _fly = default!;
    [Dependency] private readonly HTNSystem _htn = default!;
    [Dependency] private readonly PricingSystem _pricing = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly AlertLevelSystem _alerts = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorPersonalitySystem _personality = default!;
    [Dependency] private readonly StationVisitorMindSystem _mind = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly RotateToFaceSystem _rotate = default!;
    [Dependency] private readonly StationVisitorDriveSystem _drives = default!;
    [Dependency] private readonly StationVisitorOrderSystem _orders = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly StationVisitorReviewSystem _reviews = default!;
    [Dependency] private readonly StationVisitorLustSystem _lust = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<StationVisitorComponent, ComponentShutdown>(OnVisitorShutdown);
        SubscribeLocalEvent<StationVisitorComponent, BoundUIOpenedEvent>(OnTalkOpened);
        SubscribeLocalEvent<StationVisitorComponent, BoundUIClosedEvent>(OnTalkClosed);
        SubscribeLocalEvent<StationVisitorComponent, DamageChangedEvent>(OnDamage);
        SubscribeLocalEvent<StationVisitorComponent, ErpInteractionCompletedEvent>(OnVisitorErp);
        SubscribeLocalEvent<ErpInteractionWitnessEvent>(OnWitnessErp);
        SubscribeLocalEvent<StationVisitorComponent, HealingDoAfterEvent>(OnHealed, after: new[] { typeof(HealingSystem) });
        SubscribeLocalEvent<StationVisitorInjectedEvent>(OnInjected);
        SubscribeLocalEvent<StationVisitorStrippedEvent>(OnStripped);
        SubscribeLocalEvent<StationVisitorComponent, TargetDefibrillatedEvent>(OnDefib);
        SubscribeLocalEvent<AlertLevelChangedEvent>(OnAlert);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<StationVisitorComponent, StationVisitorSocialComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var visitor, out var social, out var xform))
        {
            if (!_mobState.IsAlive(uid) || _traitors.IsRevealed(uid))
                continue;

            UpdateHold(uid, visitor, social, xform);
            UpdateDanger(uid, visitor, social);
            UpdateHostile(uid, visitor, social);
            if (social.Busy)
                UpdateBusy(uid, visitor, social, xform);
            else
                TryStartDialogue(uid, visitor, social, xform);

            if (_timing.CurTime >= social.NextWitness)
            {
                social.NextWitness = _timing.CurTime + TimeSpan.FromMinutes(2);
                TryWitnessNudity(uid, social, xform);
            }
        }
    }

    public bool IsOccupied(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social) && (social.Busy || social.Hostile || IsHeld(uid));
    }

    public bool IsHeld(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        return social.TalkUser != null
            || social.ErpPartner != null
            || social.WatchTarget != null
            || social.Topic == "Sex"
            || HasOpenErpPanel(uid);
    }

    public void ReleaseHold(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social))
            return;

        if (social.TalkUser is { } talker)
            _ui.CloseUi(uid, StationVisitorUiKey.Key, talker);

        social.TalkUser = null;
        social.ErpPartner = null;
        social.WatchTarget = null;
        social.ErpResponse = null;
        social.HoldUntil = TimeSpan.Zero;
        if (!social.Busy)
            SetHtn(uid, true);
    }

    public bool RefusesTalk(EntityUid visitor, EntityUid user)
    {
        if (!TryComp<StationVisitorSocialComponent>(visitor, out var social))
            return false;

        return _traitors.IsRevealed(visitor) || social.Hostile || GetReputation(social, user) <= StationVisitorReputation.Hostile;
    }

    public void InitializeVisitor(EntityUid uid, EntityUid? station)
    {
        if (HasComp<StationVisitorSocialComponent>(uid))
            return;

        var social = EnsureComp<StationVisitorSocialComponent>(uid);
        social.Horny = _random.Prob(0.18f);
        social.NextSocial = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(18f, 36f));
        social.NextWitness = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(4f, 10f));
        _ = station;
    }

    public void ArchiveVisitor(EntityUid uid, StationVisitorComponent visitor)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || social.Archived)
            return;

        var station = visitor.Station ?? _stations.GetOwningStation(uid);
        if (station == null || !TryComp<HumanoidAppearanceComponent>(uid, out var humanoid))
            return;

        social.Archived = true;
        if (social.Contacts.Count == 0)
            return;

        var archive = EnsureComp<StationVisitorArchiveComponent>(station.Value);
        archive.Entries.Add(new StationVisitorArchiveEntry
        {
            Id = archive.NextId++,
            Name = Name(uid),
            Look = CompOrNull<VisitorPresetComponent>(uid)?.Look ?? string.Empty,
            Job = visitor.JobName,
            Species = humanoid.Species,
            Sex = humanoid.Sex,
            Gender = humanoid.Gender,
            Age = humanoid.Age,
            SkinColor = humanoid.SkinColor,
            EyeColor = humanoid.EyeColor,
            Markings = new MarkingSet(humanoid.MarkingSet),
            Horny = social.Horny,
            Character = social.Character,
            Traits = social.Traits,
            Reputation = new Dictionary<string, int>(social.Reputation),
            Reasons = social.Reasons.ToDictionary(pair => pair.Key, pair => pair.Value.ToList()),
            Facts = TryComp<StationVisitorPersonaComponent>(uid, out var persona) ? new Dictionary<string, string>(persona.Facts) : new(),
            Hobby = persona?.Hobby.ToString() ?? string.Empty,
            Contacts = new HashSet<string>(social.Contacts),
        });
    }

    public List<StationVisitorReputationEntry> ListFor(EntityUid viewer)
    {
        var key = CharacterKey(viewer);
        var station = _stations.GetOwningStation(viewer);
        var list = new List<StationVisitorReputationEntry>();
        if (station == null)
            return list;

        var query = EntityQueryEnumerator<StationVisitorComponent, StationVisitorSocialComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var visitor, out var social, out var xform))
        {
            if ((visitor.Station ?? _stations.GetOwningStation(uid, xform)) != station || _traitors.IsLost(uid) || HasComp<CallWorkerComponent>(uid))
                continue;

            var rep = GetReputation(social, key, station);
            list.Add(new StationVisitorReputationEntry(0, Name(uid), visitor.JobName, rep, true, false, RankText(social.Reputation, key), ReasonsText(social.Reasons, key)));
        }

        if (TryComp<StationVisitorArchiveComponent>(station.Value, out var archive))
        {
            foreach (var entry in archive.Entries)
            {
                if (!entry.Contacts.Contains(key))
                    continue;

                var rep = entry.Reputation.GetValueOrDefault(key, StationVisitorReputation.Starting(_visitors.GetRecord(station.Value).Popularity));
                list.Add(new StationVisitorReputationEntry(entry.Id, entry.Name, entry.Job, rep, false, true, RankText(entry.Reputation, key), ReasonsText(entry.Reasons, key)));
            }
        }

        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    public bool TryRecall(EntityUid viewer, int archiveId)
    {
        var station = _stations.GetOwningStation(viewer);
        if (station == null || !TryComp<StationVisitorArchiveComponent>(station.Value, out var archive))
            return false;

        var entry = archive.Entries.FirstOrDefault(item => item.Id == archiveId);
        if (entry == null)
            return false;

        var key = CharacterKey(viewer);
        if (!entry.Contacts.Contains(key))
            return false;

        if (_visitors.CountVisitors(station.Value) >= _visitors.MaxVisitors(station.Value))
            return false;

        if (!_visitors.TryGetRecallCoordinates(station.Value, out var coords))
            return false;

        // A character from a preset comes back in the clothes and with the traits it is known for.
        var look = _presets.TryGetLook(entry.Look, out var known) ? _presets.Arrive(known) : null;
        archive.Entries.Remove(entry);
        var uid = _visitors.SpawnVisitor(coords, station, look);
        if (uid == null)
        {
            archive.Entries.Add(entry);
            return false;
        }

        ApplyArchive(uid.Value, entry);
        return true;
    }

    public bool TryTalk(Entity<StationVisitorComponent> visitor, EntityUid user)
    {
        if (!TryComp<StationVisitorSocialComponent>(visitor, out var social) || RefusesTalk(visitor, user))
            return false;

        if (_speech.IsIntimate(visitor))
        {
            if (!_speech.IsIntimateWith(visitor, user))
                _speech.Answer(visitor, "busy", user);
            else
                _speech.SayIntimate(visitor, user);
            return false;
        }

        var key = CharacterKey(user);
        if (social.TalkReady.TryGetValue(key, out var ready) && _timing.CurTime < ready || !_speech.CanSmallTalk(visitor))
        {
            _speech.Answer(visitor, "later", user);
            return false;
        }

        social.TalkReady[key] = _timing.CurTime + StationVisitorReputation.TalkCooldown;
        _speech.Chat(visitor, user);
        AddReputation(visitor, social, user, StationVisitorReputation.Talk, "talk");
        return true;
    }

    public bool TryGift(Entity<StationVisitorComponent> visitor, EntityUid user, EntityUid item)
    {
        if (!TryComp<StationVisitorSocialComponent>(visitor, out var social))
            return false;

        var gain = StationVisitorReputation.Gift(_pricing.GetPrice(item));
        AddFavor(visitor, social, user, gain, "gift", pause: false);
        _speech.Answer(visitor, "gift", user);
        return true;
    }

    private void OnVisitorShutdown(Entity<StationVisitorComponent> ent, ref ComponentShutdown args)
    {
        _spotSearches.Remove(ent);
        ArchiveVisitor(ent, ent.Comp);
    }

    private void OnTalkOpened(Entity<StationVisitorComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (!Equals(args.UiKey, StationVisitorUiKey.Key) || !TryComp<StationVisitorSocialComponent>(ent, out var social))
            return;

        social.TalkUser = args.Actor;
        social.WatchTarget = null;
        StopMoving(ent, social);
        _rotate.TryFaceCoordinates(ent, _transform.GetWorldPosition(args.Actor));
    }

    private void OnTalkClosed(Entity<StationVisitorComponent> ent, ref BoundUIClosedEvent args)
    {
        if (!Equals(args.UiKey, StationVisitorUiKey.Key) || !TryComp<StationVisitorSocialComponent>(ent, out var social))
            return;

        if (social.TalkUser != args.Actor)
            return;

        social.TalkUser = null;
        if (!social.Busy && social.ErpPartner == null)
            SetHtn(ent, true);
    }

    private void UpdateHold(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (social.TalkUser is { } talker)
        {
            if (!Exists(talker) || !_transform.InRange(uid, talker, 5f) || !_ui.IsUiOpen(uid, StationVisitorUiKey.Key, talker))
            {
                if (Exists(talker))
                    _ui.CloseUi(uid, StationVisitorUiKey.Key, talker);
                social.TalkUser = null;
                if (!social.Busy && social.ErpPartner == null)
                    SetHtn(uid, true);
            }
            else
            {
                StopMoving((uid, visitor), social);
                _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(talker));
            }
        }

        if (HasOpenErpPanel(uid))
            StopMoving((uid, visitor), social);

        if (social.WatchTarget is { } watched)
        {
            if (!Exists(watched) || !_transform.InRange(uid, watched, WitnessRange))
            {
                EndWatch(uid, visitor, social, walkAway: false);
            }
            else if (!social.WatchDecided && _timing.CurTime >= social.WatchStarted + TimeSpan.FromSeconds(18))
            {
                social.WatchDecided = true;
                social.WatchStay = StaysWatching(social);
                if (!social.WatchStay)
                {
                    EndWatch(uid, visitor, social, walkAway: true);
                }
                else
                {
                    social.HoldUntil = _timing.CurTime + TimeSpan.FromSeconds(24);
                }
            }
            else if (social.WatchDecided && social.WatchStay && _timing.CurTime >= social.HoldUntil)
            {
                EndWatch(uid, visitor, social, walkAway: false);
            }
            else
            {
                StopMoving((uid, visitor), social);
                _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(watched));
                if (social.IsHorny && _timing.CurTime >= social.NextErpResponse)
                {
                    social.NextErpResponse = _timing.CurTime + TimeSpan.FromSeconds(4);
                    _lust.Pleasure(uid, social);
                }
            }
        }

        if (social.ErpPartner is not { } partner)
            return;

        if (!Exists(partner) || !_transform.InRange(uid, partner, 2.2f) || social.Hostile || _timing.CurTime >= social.HoldUntil)
        {
            social.ErpPartner = null;
            social.ErpResponse = null;
            if (!social.Busy && social.TalkUser == null)
                SetHtn(uid, true);
            return;
        }

        StopMoving((uid, visitor), social);
        _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(partner));
        if (social.ErpResponse == null || _timing.CurTime < social.NextErpResponse)
            return;

        social.NextErpResponse = _timing.CurTime + TimeSpan.FromSeconds(4);
        if (!CanTakePartInSex(uid) || !CanTakePartInSex(partner))
        {
            social.ErpPartner = null;
            social.ErpResponse = null;
            return;
        }

        if (social.ErpResponse == RideResponse && Uncover(uid, social, ErpBodyPartType.Groin) == VisitorStep.Running)
            return;

        _erp.ProccessInteraction(uid, partner, social.ErpResponse);
    }

    private void BeginWatch(EntityUid uid, StationVisitorSocialComponent social, EntityUid target)
    {
        // Under an aphrodisiac nobody is content with looking.
        if (social.Aphrodisiac || social.TalkUser != null || social.ErpPartner != null || social.Topic == "Sex" || _traitors.IsRevealed(uid))
            return;

        if (_timing.CurTime < social.NextWatchAllowed)
            return;

        if (social.WatchTarget == target)
            return;

        social.WatchTarget = target;
        social.WatchStarted = _timing.CurTime;
        social.WatchDecided = false;
        social.WatchStay = false;
        social.HoldUntil = _timing.CurTime + TimeSpan.FromSeconds(40);
        social.NextErpResponse = _timing.CurTime + TimeSpan.FromSeconds(1.5f);
        if (TryComp<StationVisitorComponent>(uid, out var visitor))
            StopMoving((uid, visitor), social);
    }

    private bool StaysWatching(StationVisitorSocialComponent social)
    {
        if (social.IsHorny || social.Character == StationVisitorCharacter.Curious)
            return true;

        if (social.Character == StationVisitorCharacter.Shy)
            return false;

        return _random.Prob(social.Character == StationVisitorCharacter.Calm ? 0.25f : 0.45f);
    }

    private void EndWatch(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, bool walkAway)
    {
        var watched = social.WatchTarget;
        social.WatchTarget = null;
        social.WatchDecided = false;
        social.WatchStay = false;
        social.NextWatchAllowed = _timing.CurTime + TimeSpan.FromSeconds(35);
        if (!social.Busy && social.TalkUser == null && social.ErpPartner == null && !HasOpenErpPanel(uid))
            SetHtn(uid, true);

        if (!walkAway || watched is not { } target || !Exists(target))
            return;

        social.WalkAwayFrom = target;
    }

    public void StepAwayFrom(EntityUid uid, EntityUid target)
    {
        if (TryComp<StationVisitorSocialComponent>(uid, out var social))
            social.WalkAwayFrom = target;
    }

    /// <summary>
    /// A few punches with fists. Both stay on the station afterwards.
    /// </summary>
    public void StartBrawl(EntityUid uid, EntityUid target)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || !TryComp<StationVisitorSocialComponent>(uid, out var social) || social.Hostile)
            return;

        BecomeHostile((uid, visitor), social, target);
        if (!social.Hostile)
            return;

        social.Brawl = true;
        social.FightUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(6f, 10f));
    }

    public bool WantsWatchLeave(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social) && social.WalkAwayFrom is { } target && Exists(target);
    }

    public bool FindWatchLeave(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || social.WalkAwayFrom is not { } target || !Exists(target))
            return false;

        var away = _transform.GetWorldPosition(uid) - _transform.GetWorldPosition(target);
        if (away.LengthSquared() < 0.01f)
            away = new Vector2(1f, 0f);
        var here = _transform.GetMapCoordinates(uid);
        _visitors.SetMoveTarget(uid, _transform.ToCoordinates(here.Offset(Vector2.Normalize(away) * 4f)));
        return true;
    }

    public VisitorStep WatchLeaveStep(EntityUid uid)
    {
        StopWatchLeave(uid, false);
        return VisitorStep.Done;
    }

    public void StopWatchLeave(EntityUid uid, bool failed)
    {
        if (TryComp<StationVisitorSocialComponent>(uid, out var social))
            social.WalkAwayFrom = null;
    }

    private bool TryStartErpResponse(Entity<StationVisitorComponent> visitor, StationVisitorSocialComponent social, EntityUid user, string interactionId)
    {
        if (social.Hostile || !HasComp<ActorComponent>(user))
            return false;

        if (!CanTakePartInSex(visitor) || !CanTakePartInSex(user))
            return false;

        var rep = GetReputation(social, user);
        if (!social.IsHorny && rep <= StationVisitorReputation.AcceptErp)
            return false;

        var response = interactionId switch
        {
            "HairFaceFuck" => "CockBlowjob",
            "CockPussyFuck" => RideResponse,
            _ => null,
        };
        if (response == null)
            return false;

        var chance = social.IsHorny ? 0.8f : 0.55f;
        if (!_random.Prob(chance))
            return false;

        social.ErpPartner = user;
        social.ErpResponse = response;
        social.WatchTarget = null;
        social.NextErpResponse = _timing.CurTime + TimeSpan.FromSeconds(1.2f);
        social.HoldUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(18f, 28f));
        StopMoving(visitor, social);
        _speech.SayIntimate(visitor, user, response == "CockBlowjob" ? "mouth" : "ride");
        return true;
    }

    private void StopMoving(Entity<StationVisitorComponent> visitor, StationVisitorSocialComponent social)
    {
        if (!_drives.IsEscaping(visitor))
            visitor.Comp.TravelTarget = null;
        visitor.Comp.FollowTarget = null;
        SetHtn(visitor, true);
        _visitors.SyncVisitor(visitor);
        _ = social;
    }

    private bool HasOpenErpPanel(EntityUid visitor)
    {
        foreach (var panel in _lookup.GetEntitiesInRange<ErpPanelOwnerComponent>(Transform(visitor).Coordinates, 4.5f))
        {
            if (panel.Comp.Target == visitor && _mobState.IsAlive(panel.Owner))
                return true;
        }

        return false;
    }

    private void OnDamage(Entity<StationVisitorComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.DamageDelta == null || _traitors.IsRevealed(ent))
            return;

        // Hunger hurts in small doses without an attacker, and food is the cure for that.
        if (args.Origin != null && args.Origin != ent.Owner || args.DamageDelta.GetTotal() >= OrderCancelDamage)
            _orders.Cancel(ent);

        if (args.Origin == null)
            return;

        if (!TryComp<StationVisitorSocialComponent>(ent, out var social))
            return;

        var origin = ResolveAttacker(args.Origin.Value);
        if (origin == ent.Owner || !Exists(origin))
            return;

        // A cut of a surgeon is a part of the cure.
        if (IsOperating(ent, origin))
        {
            NoteHelp(social, origin);
            return;
        }

        _mind.Remember(ent, Name(origin), "hurt");
        _persona.Feel(ent, "hurt", -30, 15f);
        InterruptSex(ent);
        ReleaseHold(ent);

        if (HasComp<ActorComponent>(origin) && !HasComp<StationVisitorComponent>(origin))
        {
            NoteAssault(ent, social, origin, args.DamageDelta.GetTotal().Float());
            _speech.Answer(ent, "hurt", origin);
            if (GetReputation(social, origin) <= StationVisitorReputation.Hostile)
            {
                BecomeHostile(ent, social, origin);
                return;
            }
        }
        else
        {
            _speech.Urgent(ent, "hurt", origin);
        }

        if (!social.Hostile)
            _mind.ReactToAttack(ent, origin);
    }

    /// <summary>
    /// Danger or pain ends everything intimate at once, for the partner too.
    /// </summary>
    public void InterruptSex(EntityUid uid)
    {
        _speech.EndIntimate(uid);
        if (TryComp<StationVisitorSocialComponent>(uid, out var social) && social.SexPhase != StationVisitorSexPhase.None)
            AbortSex(uid, social);
    }

    /// <summary>
    /// What the visitor thinks of somebody it has already dealt with. Null for a stranger.
    /// </summary>
    public int? Opinion(EntityUid uid, EntityUid user)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social) && social.Reputation.TryGetValue(CharacterKey(user), out var value) ? value : null;
    }

    /// <summary>
    /// Ends small talk between two visitors for both of them. Sex has its own ending.
    /// </summary>
    public void EndDialogue(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || !social.Busy || social.SexPhase != StationVisitorSexPhase.None)
            return;

        var partner = social.Partner;
        EndBusy(uid, social);
        _persona.Feel(uid, "company", 8, 8f);
        if (TryComp<StationVisitorSocialComponent>(partner, out var partnerSocial) && partnerSocial.Partner == uid)
            EndBusy(partner.Value, partnerSocial);
    }

    private EntityUid ResolveAttacker(EntityUid origin)
    {
        var current = origin;
        for (var i = 0; i < 4; i++)
        {
            if (HasComp<MobStateComponent>(current))
                return current;

            var parent = Transform(current).ParentUid;
            if (!parent.IsValid() || parent == current)
                break;

            current = parent;
        }

        return origin;
    }

    public void HandleOrgasm(Entity<StationVisitorComponent> ent)
    {
        _speech.Climax(ent);
        if (!TryComp<StationVisitorSocialComponent>(ent, out var social))
            return;

        if (social.LastErpUser is not { } user || !Exists(user) || _timing.CurTime - social.LastErpAt > StationVisitorReputation.OrgasmWindow)
            return;

        if (!HasComp<ActorComponent>(user))
            return;

        AddReputation(ent, social, user, StationVisitorReputation.Orgasm, "intimacy");
    }

    private void OnVisitorErp(Entity<StationVisitorComponent> ent, ref ErpInteractionCompletedEvent args)
    {
        if (args.Target != ent.Owner || args.User == ent.Owner)
            return;

        if (!TryComp<StationVisitorSocialComponent>(ent, out var social) || !HasComp<ActorComponent>(args.User))
            return;

        if (!CanTakePartInSex(ent) || !CanTakePartInSex(args.User))
            return;

        social.LastErpUser = args.User;
        social.LastErpAt = _timing.CurTime;
        if (!ReactToErp(ent, social, args.User, args.InteractionId))
        {
            _speech.EndIntimate(ent);
            return;
        }

        if (IsErp(args.InteractionId))
        {
            EndDialogue(ent);
            _speech.NoteIntimate(ent, args.User);
            UncoverFor(ent, social);
        }

        if (TryStartErpResponse(ent, social, args.User, args.InteractionId) || !_random.Prob(0.55f))
            return;

        if (IsErp(args.InteractionId))
            _speech.SayIntimate(ent, args.User);
        else
            _speech.SayIntimate(ent, args.User, "flirt");
    }

    private void OnWitnessErp(ErpInteractionWitnessEvent args)
    {
        if (!TryComp<TransformComponent>(args.Target, out var targetXform))
            return;

        var erp = IsErp(args.InteractionId);
        var adults = CanTakePartInSex(args.User) && CanTakePartInSex(args.Target);
        var query = EntityQueryEnumerator<StationVisitorComponent, StationVisitorSocialComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var social, out var xform))
        {
            if (uid == args.User || uid == args.Target || social.Busy || social.Hostile || !_mobState.IsAlive(uid))
                continue;

            if (!CanSee(uid, xform, args.Target, targetXform))
                continue;

            var alreadyWatching = social.WatchTarget == args.Target;
            BeginWatch(uid, social, args.Target);
            if (!erp || alreadyWatching || social.WatchTarget != args.Target || _timing.CurTime < social.NextWatchLine)
                continue;

            social.NextWatchLine = _timing.CurTime + TimeSpan.FromSeconds(40);
            if (!adults || !CanTakePartInSex(uid))
                _speech.React(uid, "look-away");
            else if (social.IsHorny && _random.Prob(0.35f))
                _speech.React(uid, "watch-horny");
            else if (_random.Prob(0.45f))
                _speech.React(uid, "watch");
        }
    }

    private void OnHealed(Entity<StationVisitorComponent> ent, ref HealingDoAfterEvent args)
    {
        if (args.Cancelled || !args.Handled || !TryComp<StationVisitorSocialComponent>(ent, out var social))
            return;

        NoteHelp(social, args.User);
        AddFavor(ent, social, args.User, StationVisitorReputation.Heal, "heal");
        Witness(ent, args.User, StationVisitorReputation.SawHelp, "saw-help");
        _persona.Feel(ent, "healed", 12);
        _speech.AnswerRarely(ent, "heal", args.User);
    }

    private void OnInjected(StationVisitorInjectedEvent args)
    {
        if (!TryComp<StationVisitorComponent>(args.Target, out var visitor) || !TryComp<StationVisitorSocialComponent>(args.Target, out var social))
            return;

        ReactToInjection((args.Target, visitor), social, args.User, args.Reagents);
    }

    private void OnStripped(StationVisitorStrippedEvent args)
    {
        if (!TryComp<StationVisitorComponent>(args.Target, out var visitor) || !TryComp<StationVisitorSocialComponent>(args.Target, out var social))
            return;

        if (social.IsHorny || GetReputation(social, args.User) > StationVisitorReputation.AcceptErp)
            return;

        AddReputation((args.Target, visitor), social, args.User, StationVisitorReputation.Strip, "strip");
        _speech.Answer(args.Target, "strip", args.User);
        _mind.Remember(args.Target, Name(args.User), "strip");
    }

    private void OnDefib(Entity<StationVisitorComponent> ent, ref TargetDefibrillatedEvent args)
    {
        NoteReviver(ent, args.User);
    }

    public void HandleMobState(Entity<StationVisitorComponent> ent, MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            NoteDeath(ent, args.Origin);
        if (args.NewMobState != MobState.Alive || args.OldMobState == MobState.Alive)
            return;

        if (args.OldMobState == MobState.Dead)
            _reviews.ForgiveDeath(ent);

        if (!TryComp<StationVisitorSocialComponent>(ent, out var social) || social.PendingReviver is not { } user)
            return;

        social.PendingReviver = null;
        if (!Exists(user))
            return;

        NoteHelp(social, user);
        AddFavor(ent, social, user, StationVisitorReputation.Revive, "revive");
        Witness(ent, user, StationVisitorReputation.SawHelp, "saw-help");
        _speech.Answer(ent, "revive", user);
    }

    public void NoteReviver(EntityUid visitor, EntityUid user)
    {
        if (TryComp<StationVisitorSocialComponent>(visitor, out var social))
            social.PendingReviver = user;
    }

    private void OnAlert(AlertLevelChangedEvent args)
    {
        if (!IsDangerAlert(args.AlertLevel))
            return;

        EvacuateStation(args.Station, args.AlertLevel);
    }

    /// <summary>
    /// True when the visitor welcomes what the player does.
    /// </summary>
    private bool ReactToErp(Entity<StationVisitorComponent> visitor, StationVisitorSocialComponent social, EntityUid user, string interactionId)
    {
        var rep = GetReputation(social, user);
        var rough = IsRough(interactionId) || (rep < 0 && IsErp(interactionId));
        if (rough)
        {
            AddReputation(visitor, social, user, rep < 0 && !IsRough(interactionId) ? StationVisitorReputation.NegativeErp : StationVisitorReputation.Rough, "rough");
            _speech.Answer(visitor, "rough", user);
            if (GetReputation(social, user) <= StationVisitorReputation.Hostile)
                BecomeHostile(visitor, social, user);
            return false;
        }

        if (social.IsHorny || rep > StationVisitorReputation.AcceptErp)
        {
            if (!IsErp(interactionId))
                TryFriendly(visitor, social, user);
            return true;
        }

        if (rep <= StationVisitorReputation.AcceptErp && IsErp(interactionId))
        {
            _speech.Answer(visitor, "rough", user);
            TryRespond(visitor, user);
        }
        else
        {
            TryFriendly(visitor, social, user);
        }

        return false;
    }

    private void TryFriendly(Entity<StationVisitorComponent> visitor, StationVisitorSocialComponent social, EntityUid user)
    {
        var key = CharacterKey(user);
        if (social.FriendlyReady.TryGetValue(key, out var ready) && _timing.CurTime < ready)
            return;

        social.FriendlyReady[key] = _timing.CurTime + StationVisitorReputation.FriendlyCooldown;
        AddReputation(visitor, social, user, StationVisitorReputation.Friendly, "friendly");
    }

    private void TryStartDialogue(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (visitor.Leaving || visitor.FollowTarget != null || _timing.CurTime < social.NextSocial || !_drives.CanChat(uid))
            return;

        social.NextSocial = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(22f, 40f));
        if (!_random.Prob(0.35f))
            return;

        EntityUid? partner = null;
        StationVisitorSocialComponent? partnerSocial = null;
        foreach (var other in _lookup.GetEntitiesInRange<StationVisitorComponent>(xform.Coordinates, TalkRange))
        {
            if (other.Owner == uid || other.Comp.Leaving || other.Comp.FollowTarget != null)
                continue;
            if (!TryComp<StationVisitorSocialComponent>(other, out var otherSocial) || otherSocial.Busy || otherSocial.Hostile)
                continue;
            if (!_mobState.IsAlive(other) || !_examine.InRangeUnOccluded(uid, other.Owner, TalkRange))
                continue;

            if (!_drives.CanChat(other))
                continue;

            partner = other.Owner;
            partnerSocial = otherSocial;
            break;
        }

        if (partner == null || partnerSocial == null)
            return;

        if (_random.Prob(ProposalChance) && TryStartProposal(uid, social, partner.Value, partnerSocial))
            return;

        TryStartChat(uid, partner.Value);
    }

    /// <summary>
    /// Starts a conversation about what matters to the first of the two now.
    /// </summary>
    public bool TryStartChat(EntityUid uid, EntityUid partner)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social)
            || !TryComp<StationVisitorSocialComponent>(partner, out var partnerSocial)
            || IsOccupied(uid)
            || IsOccupied(partner)
            || _speech.PickDialogue(uid, partner) is not { } lines)
            return false;

        BeginDialogue(uid, social, partner, partnerSocial, SmallTalk, lines);
        return true;
    }

    private bool TryStartProposal(EntityUid uid, StationVisitorSocialComponent social, EntityUid partner, StationVisitorSocialComponent partnerSocial)
    {
        if (!CanTakePartInSex(uid)
            || !CanTakePartInSex(partner)
            || !_speech.CanSmallTalk(uid)
            || !_speech.CanSmallTalk(partner)
            || !_drives.IsFree(uid)
            || !_drives.IsFree(partner))
            return false;

        foreach (var topic in _proto.EnumeratePrototypes<StationVisitorDialogueTopicPrototype>())
        {
            if (!topic.Sex || topic.Dialogues.Count == 0)
                continue;

            BeginDialogue(uid, social, partner, partnerSocial, topic.ID, _random.Pick(topic.Dialogues).Lines);
            return true;
        }

        return false;
    }

    private void BeginDialogue(EntityUid uid, StationVisitorSocialComponent social, EntityUid partner, StationVisitorSocialComponent partnerSocial, string topic, List<string> lines)
    {
        social.Busy = true;
        partnerSocial.Busy = true;
        SetHtn(uid, true);
        SetHtn(partner, true);
        social.Partner = partner;
        partnerSocial.Partner = uid;
        social.Topic = topic;
        partnerSocial.Topic = topic;
        social.Lines = new List<string>(lines);
        partnerSocial.Lines = social.Lines;
        social.LineIndex = 0;
        partnerSocial.LineIndex = 0;
        social.LineFromPartner = false;
        partnerSocial.LineFromPartner = true;
        social.NextLine = _timing.CurTime;
        partnerSocial.NextLine = _timing.CurTime + TimeSpan.FromSeconds(PhraseDelay);
        social.BusyUntil = _timing.CurTime + TimeSpan.FromSeconds(PhraseDelay * (lines.Count + 1) + 2f);
        partnerSocial.BusyUntil = social.BusyUntil;
    }

    private void UpdateBusy(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (social.SexPhase != StationVisitorSexPhase.None)
        {
            UpdateSex(uid, visitor, social, xform);
            return;
        }

        if (social.Lines.Count == 0
            || social.Partner is not { } partner
            || !_mobState.IsAlive(partner)
            || !TryComp<StationVisitorSocialComponent>(partner, out var partnerSocial)
            || !partnerSocial.Busy
            || partnerSocial.Partner != uid)
        {
            EndDialogue(uid);
            return;
        }

        if (_timing.CurTime >= social.NextLine && social.LineIndex < social.Lines.Count && !social.LineFromPartner)
        {
            // Something intimate or a nap in the middle of small talk ends it.
            if (social.Topic == SmallTalk && !_speech.CanSmallTalk(uid))
            {
                EndDialogue(uid);
                return;
            }

            _speech.SayLine(uid, social.Lines[social.LineIndex], partner);
            social.LineIndex++;
            social.LineFromPartner = true;
            partnerSocial.LineIndex = social.LineIndex;
            partnerSocial.LineFromPartner = false;
            partnerSocial.NextLine = _timing.CurTime + TimeSpan.FromSeconds(PhraseDelay);
        }

        if (_timing.CurTime < social.BusyUntil)
            return;

        if (social.LineIndex >= social.Lines.Count)
            FinishDialogue(uid, visitor, social);
        else
            EndDialogue(uid);
    }

    private void TrySexAction(EntityUid uid, StationVisitorSocialComponent social, EntityUid partner)
    {
        if (!CanTakePartInSex(uid) || !CanTakePartInSex(partner))
            return;

        if (!_interaction.InRangeUnobstructed(uid, partner, 1.8f))
            return;

        // Everybody undresses by themselves, a piece at a time, with a hug or a kiss in between.
        if (_random.Prob(0.7f) && UncoverFor(uid, social))
            return;

        var actions = new List<string>(SexActions);
        _random.Shuffle(actions);
        foreach (var action in actions)
        {
            if (_erp.ProccessInteraction(uid, partner, action))
                return;
        }
    }

    private void FinishDialogue(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social)
    {
        var partner = social.Partner;
        var topic = social.Topic;
        EndDialogue(uid);
        if (partner is { } companion)
        {
            _speech.NoteMet(uid, companion);
            _speech.NoteMet(companion, uid);
        }

        if (topic == null || partner == null || !_proto.TryIndex<StationVisitorDialogueTopicPrototype>(topic, out var proto) || !proto.Sex)
            return;

        if (!TryComp<StationVisitorSocialComponent>(uid, out var self) || !TryComp<StationVisitorSocialComponent>(partner.Value, out var other))
            return;

        var chance = self.IsHorny || other.IsHorny ? 0.75f : 0.45f;
        if (_random.Prob(chance))
            BeginSex(uid, visitor, self, partner.Value, other, "invite");
    }

    private void BeginSex(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, EntityUid partner, StationVisitorSocialComponent partnerSocial, string invitation)
    {
        if (visitor.Leaving || !TryComp<StationVisitorComponent>(partner, out var other) || other.Leaving)
            return;

        if (!CanTakePartInSex(uid) || !CanTakePartInSex(partner))
            return;

        StartSexWalk(uid, visitor, social, partner, other, partnerSocial);
        _speech.NoteIntimate(uid, partner);
        _speech.NoteIntimate(partner, uid);

        // It follows the last line of the talk that led here.
        _speech.InviteLater(uid, partner, invitation);
    }

    private void EndBusy(EntityUid uid, StationVisitorSocialComponent social)
    {
        RestoreClothes(uid, social);
        ClearSex(uid, social);
        social.Busy = false;
        SetHtn(uid, true);
        social.Partner = null;
        social.Topic = null;
        social.Lines.Clear();
        social.LineIndex = 0;
        social.NextSocial = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(45f, 90f));
        _needs.NoteCompany(uid);
        if (TryComp<StationVisitorComponent>(uid, out _))
            _visitors.SyncVisitor(uid);
    }

    private void UnequipSlot(EntityUid uid, StationVisitorSocialComponent social, string slot)
    {
        if (!_inventory.TryGetSlotEntity(uid, slot, out var item))
            return;

        // Pockets hang on the jumpsuit, so their contents need a new place too.
        var dependents = new List<(EntityUid Item, string Slot)>();
        if (_inventory.TryGetSlots(uid, out var slots))
        {
            foreach (var definition in slots)
            {
                if (definition.DependsOn == slot && _inventory.TryGetSlotEntity(uid, definition.Name, out var dependent))
                    dependents.Add((dependent.Value, definition.Name));
            }
        }

        if (!_inventory.TryUnequip(uid, slot, silent: true, force: true))
            return;

        StoreClothes(uid, social, item.Value, slot);
        foreach (var (dependent, name) in dependents)
        {
            if (Exists(dependent) && !_npcInventory.IsWornOrCarried(uid, dependent))
                StoreClothes(uid, social, dependent, name);
        }
    }

    private void StoreClothes(EntityUid uid, StationVisitorSocialComponent social, EntityUid item, string slot)
    {
        social.StoredClothes.Add(item);
        social.StoredSlots[item] = slot;
        _npcInventory.TryCarry(uid, item);
    }

    private void RestoreClothes(EntityUid uid, StationVisitorSocialComponent social)
    {
        // Parents go on first so that pocket contents have a pocket again.
        foreach (var item in social.StoredClothes.ToArray())
        {
            if (TryRestoreItem(uid, social, item) || !CanRecover(uid, item) || _npcInventory.IsWornOrCarried(uid, item) || _transform.InRange(uid, item, 2f))
            {
                social.StoredClothes.Remove(item);
                social.StoredSlots.Remove(item);
            }
        }

        FastenSuit(uid, social);
    }

    public bool CanRecover(EntityUid uid, EntityUid item)
    {
        if (TerminatingOrDeleted(item))
            return false;

        if (_npcInventory.IsWornOrCarried(uid, item))
            return true;

        return !_containers.IsEntityOrParentInContainer(item) && Transform(item).MapID == Transform(uid).MapID;
    }

    public bool TryRestoreItem(EntityUid uid, StationVisitorSocialComponent social, EntityUid item)
    {
        if (!CanRecover(uid, item))
            return false;

        if (!_npcInventory.IsWornOrCarried(uid, item) && !_transform.InRange(uid, item, 2f))
            return false;

        if (social.StoredSlots.TryGetValue(item, out var slot))
        {
            if (_inventory.TryGetSlotEntity(uid, slot, out var worn))
            {
                if (worn == item)
                    return true;

                social.StoredClothes.Remove(item);
                return true;
            }

            return _inventory.TryEquip(uid, item, slot, silent: true, force: true);
        }

        foreach (var fallback in new[] { "jumpsuit", "outerClothing", "underwear", "undershirt" })
        {
            if (_inventory.TryEquip(uid, item, fallback, silent: true))
                return true;
        }

        return false;
    }

    private void TryWitnessNudity(EntityUid uid, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (social.Busy || social.Hostile)
            return;

        foreach (var other in _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(xform.Coordinates, WitnessRange))
        {
            if (other.Owner == uid)
                continue;
            if (!CanSee(uid, xform, other.Owner, Transform(other)))
                continue;

            var genitals = StationVisitorExposure.GenitalsVisible(other.Owner, EntityManager);
            var breasts = StationVisitorExposure.BreastsVisible(other.Owner, EntityManager);
            if (!genitals && !breasts)
                continue;

            if (!CanTakePartInSex(uid) || !CanTakePartInSex(other))
                _speech.Remark(uid, "exposed", other);
            else if (social.IsHorny)
                _speech.Remark(uid, genitals ? "genitals-horny" : "breasts-horny", other);
            else
                _speech.Remark(uid, genitals ? "genitals" : "breasts", other);
            return;
        }
    }

    private void UpdateDanger(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social)
    {
        if (visitor.Leaving || visitor.Station is not { } station)
            return;

        var alert = _alerts.GetLevel(station);
        if (!IsDangerAlert(alert) || StaysHome(uid, alert) || _mind.ShouldDelayAlertLeave(uid))
            return;

        _visitors.SendVisitorToCryo(uid);
        _speech.SayLater(uid, "danger-leave", _random.NextFloat(0.5f, 5f), urgent: true);
        _ = social;
    }

    private void UpdateHostile(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social)
    {
        if (!social.Hostile)
            return;

        if (social.HostileTarget is not { } target || !Exists(target) || _timing.CurTime >= social.FightUntil || social.Brawl && !_mobState.IsAlive(target))
        {
            social.Hostile = false;
            social.HostileTarget = null;
            RestoreVisitorTask(uid);

            // A slap for wandering hands is no reason to fly home.
            if (!social.Brawl)
                _visitors.SendVisitorToCryo(uid);
            social.Brawl = false;
            return;
        }

        if (!TryComp<HTNComponent>(uid, out var htn))
            return;

        htn.Blackboard.SetValue("Target", target);
        htn.Blackboard.SetValue("TargetCoordinates", Transform(target).Coordinates);
        _ = visitor;
    }

    private void BecomeHostile(Entity<StationVisitorComponent> visitor, StationVisitorSocialComponent social, EntityUid target)
    {
        // It fights with its own plan already, and that plan does not end after a few seconds.
        if (_traitors.IsRevealed(visitor) || _prison.IsCuffed(visitor))
            return;

        InterruptSex(visitor);
        EndDialogue(visitor);
        social.Hostile = true;
        social.Brawl = false;
        social.HostileTarget = target;
        social.FightUntil = _timing.CurTime + TimeSpan.FromSeconds(12);
        SetHtn(visitor, true);
        visitor.Comp.FollowTarget = null;
        visitor.Comp.TravelTarget = null;
        if (TryComp<HTNComponent>(visitor, out var htn))
        {
            htn.RootTask = new HTNCompoundTask { Task = "StationVisitorHostileCompound" };
            htn.Blackboard.SetValue("MeleeRange", 1.4f);
            htn.Blackboard.SetValue("Target", target);
            htn.Blackboard.SetValue("TargetCoordinates", Transform(target).Coordinates);
            _htn.Replan(htn);
        }

        _speech.Answer(visitor, "hostile", target);
    }

    /// <summary>
    /// Ends talk, sex, watching, and a short fight, and gives the visitor back to its usual plan.
    /// </summary>
    public void EndCompany(EntityUid uid)
    {
        InterruptSex(uid);
        EndDialogue(uid);
        ReleaseHold(uid);
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social))
            return;

        social.Hostile = false;
        social.Brawl = false;
        social.HostileTarget = null;
        SetHtn(uid, true);
        RestoreVisitorTask(uid);
    }

    private void SetHtn(EntityUid uid, bool enabled)
    {
        if (TryComp<HTNComponent>(uid, out var htn))
            htn.Enabled = enabled;
    }

    private void RestoreVisitorTask(EntityUid uid)
    {
        if (!TryComp<HTNComponent>(uid, out var htn))
            return;

        htn.RootTask = new HTNCompoundTask { Task = "StationVisitorCompound" };
        _htn.Replan(htn);
    }

    /// <summary>
    /// A lodger locks itself in its room instead of flying off, unless the whole station is about to go.
    /// </summary>
    private bool StaysHome(EntityUid uid, string alert)
    {
        return alert != "delta" && HasComp<LodgerComponent>(uid);
    }

    private void EvacuateStation(EntityUid station, string alert)
    {
        var query = EntityQueryEnumerator<StationVisitorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var visitor, out var xform))
        {
            if ((visitor.Station ?? _stations.GetOwningStation(uid, xform)) != station || visitor.Leaving || StaysHome(uid, alert))
                continue;

            _visitors.SendVisitorToCryo(uid);
        }
    }

    /// <summary>
    /// A saved character that has been here before still knows its friends.
    /// </summary>
    public void Remember(EntityUid uid, EntityUid station, string look)
    {
        if (!TryComp<StationVisitorArchiveComponent>(station, out var archive) || archive.Entries.Find(item => item.Look == look) is not { } entry)
            return;

        ApplyArchive(uid, entry);
        archive.Entries.Remove(entry);
    }

    private void ApplyArchive(EntityUid uid, StationVisitorArchiveEntry entry)
    {
        if (_proto.TryIndex<SpeciesPrototype>(entry.Species, out _) && TryComp<HumanoidAppearanceComponent>(uid, out var humanoid))
        {
            humanoid.Species = entry.Species;
            humanoid.SkinColor = entry.SkinColor;
            humanoid.EyeColor = entry.EyeColor;
            humanoid.Age = entry.Age;
            humanoid.Gender = entry.Gender;
            humanoid.MarkingSet = new MarkingSet(entry.Markings);
            _humanoid.SetSex(uid, entry.Sex, true, humanoid);
            Dirty(uid, humanoid);
        }

        _meta.SetEntityName(uid, entry.Name);
        if (TryComp<StationVisitorComponent>(uid, out var visitor))
            visitor.JobName = entry.Job;

        var social = EnsureComp<StationVisitorSocialComponent>(uid);
        social.Horny = entry.Horny;
        social.Reputation = new Dictionary<string, int>(entry.Reputation);
        social.Reasons = entry.Reasons.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());
        social.Contacts = new HashSet<string>(entry.Contacts);
        social.Archived = false;
        _personality.Restore(uid, entry);
        _persona.Restore(uid, entry);
    }

    public bool CanOfferContacts(EntityUid visitor, EntityUid user)
    {
        if (!TryComp<StationVisitorSocialComponent>(visitor, out var social) || social.Hostile)
            return false;

        var key = CharacterKey(user);
        return !social.Contacts.Contains(key) && GetReputation(social, user) >= StationVisitorReputation.Friend;
    }

    public bool TryExchangeContacts(Entity<StationVisitorComponent> visitor, EntityUid user)
    {
        if (!TryComp<StationVisitorSocialComponent>(visitor, out var social) || !_interaction.InRangeUnobstructed(user, visitor.Owner))
            return false;

        if (!CanOfferContacts(visitor.Owner, user))
        {
            _speech.AnswerText(visitor, Loc.GetString("station-visitor-contacts-refuse"), user);
            return false;
        }

        social.Contacts.Add(CharacterKey(user));
        _speech.AnswerText(visitor, Loc.GetString("station-visitor-contacts-accept"), user);
        return true;
    }

    private void OfferContacts(Entity<StationVisitorComponent> visitor, StationVisitorSocialComponent social, string key)
    {
        if (social.Contacts.Contains(key) || !social.ContactOffered.Add(key))
            return;

        _speech.AnswerText(visitor, Loc.GetString("station-visitor-contacts-offer"));
    }

    private int GetReputation(StationVisitorSocialComponent social, EntityUid user)
    {
        var station = CompOrNull<StationVisitorComponent>(social.Owner)?.Station;
        return GetReputation(social, CharacterKey(user), station);
    }

    private int GetReputation(StationVisitorSocialComponent social, string key, EntityUid? station)
    {
        if (social.Reputation.TryGetValue(key, out var value))
            return value;

        if (station != null)
            return StationVisitorReputation.Starting(_visitors.GetRecord(station.Value).Popularity);

        return 0;
    }

    private string CharacterKey(EntityUid user)
    {
        return Name(user);
    }

    private bool CanSee(EntityUid viewer, TransformComponent viewerXform, EntityUid target, TransformComponent targetXform)
    {
        if (viewerXform.MapID != targetXform.MapID)
            return false;

        if (!_transform.InRange(viewerXform.Coordinates, targetXform.Coordinates, WitnessRange))
            return false;

        return _examine.InRangeUnOccluded(viewer, target, WitnessRange);
    }

    private bool IsRough(string interactionId)
    {
        return _proto.TryIndex<PanelInteractionPrototype>(interactionId, out var interaction) && interaction.Tags.Contains("Rough");
    }

    private bool IsErp(string interactionId)
    {
        return _proto.TryIndex<PanelInteractionPrototype>(interactionId, out var interaction) && interaction.Tags.Contains(ErpPanelConstants.ErpInteractionTag);
    }

    private void TryRespond(Entity<StationVisitorComponent> visitor, EntityUid user)
    {
        if (!_interaction.InRangeUnobstructed(visitor.Owner, user, 1.6f))
            return;

        _erp.TryProccessForcedInteraction(visitor.Owner, user, "Handshake");
    }

    private static bool IsDangerAlert(string level)
    {
        return level is "red" or "gamma" or "delta";
    }
}

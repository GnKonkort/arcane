using System.Linq;
using Content.Server._Citadel.NPC;
using Content.Server.NPC.Pathfinding;
using Content.Shared._Arcane.Body.Part;
using Content.Shared._Arcane.ERP;
using Content.Shared._Arcane.ERP.OrgansAppearance;
using Content.Shared._Arcane.ERP.Preferences;
using Content.Shared._Arcane.ErpPanel;
using Content.Shared._Citadel.ERP;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Bed.Sleep;
using Content.Shared.Examine;
using Content.Shared.Ghost;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// What arousal makes adult visitors do by themselves: seek relief, show off, and touch what others show.
/// An aphrodisiac turns anybody into a horny visitor without shame. Nobody touches a player who has not allowed it.
/// </summary>
public sealed class StationVisitorLustSystem : EntitySystem
{
    private const float HighArousal = 50f;
    private const float SightRange = 7f;
    private const float TouchRange = 1.5f;
    private const float PrivateReach = 45f;
    private const int PrivateTries = 16;

    private static readonly TimeSpan AphrodisiacTime = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan PieceTime = TimeSpan.FromSeconds(1.5);

    // A little longer than the cooldown of an interaction.
    private static readonly TimeSpan TouchTime = TimeSpan.FromSeconds(3.3);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ArousalSystem _arousal = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly PathfindingSystem _paths = default!;
    [Dependency] private readonly RotateToFaceSystem _rotate = default!;
    [Dependency] private readonly SharedErpPanelSystem _erp = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorDriveSystem _drives = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;
    [Dependency] private readonly StationVisitorPersonalitySystem _personality = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly StationVisitorSocialSystem _social = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly StationVisitorTraitorSystem _traitors = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<StationVisitorComponent, ArousalReagentEvent>(OnReagent);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<StationVisitorComponent, StationVisitorSocialComponent>();
        while (query.MoveNext(out var uid, out var visitor, out var social))
        {
            var lust = Lust(uid);
            if (_timing.CurTime < lust.NextUpdate)
                continue;

            lust.NextUpdate = _timing.CurTime + PieceTime;
            social.Aphrodisiac = lust.AphrodisiacUntil > _timing.CurTime;
            if (!_mobState.IsAlive(uid) || visitor.Leaving || _traitors.IsRevealed(uid))
            {
                lust.HighSince = null;
                lust.Baring = null;
                lust.ExposedUntil = TimeSpan.Zero;
                continue;
            }

            if (!TryComp<ArousalComponent>(uid, out var arousal) || _arousal.GetArousal(arousal) < HighArousal)
                lust.HighSince = null;
            else
                lust.HighSince ??= _timing.CurTime;

            UpdateFlash(uid, social, lust);
            if (social.OpenedFly || social.PulledDown)
                Tidy(uid, social);
        }
    }

    /// <summary>
    /// True while the visitor is undressed on purpose, so it does not put its clothes on.
    /// </summary>
    public bool IsExposing(EntityUid uid)
    {
        return TryComp<StationVisitorLustComponent>(uid, out var lust) && (lust.Relieving || lust.ExposedUntil > _timing.CurTime);
    }

    private StationVisitorLustComponent Lust(EntityUid uid)
    {
        if (TryComp<StationVisitorLustComponent>(uid, out var known))
            return known;

        var lust = EnsureComp<StationVisitorLustComponent>(uid);
        lust.NextFlash = In(120f, 420f);
        lust.NextGrope = In(60f, 180f);
        lust.NextAlone = In(60f, 300f);
        return lust;
    }

    private TimeSpan In(float from, float to)
    {
        return _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(from, to));
    }

    private void OnReagent(Entity<StationVisitorComponent> ent, ref ArousalReagentEvent args)
    {
        if (!_social.CanTakePartInSex(ent))
            return;

        var lust = Lust(ent);
        if (lust.AphrodisiacUntil <= _timing.CurTime)
        {
            lust.NextFlash = In(15f, 60f);
            lust.NextGrope = In(10f, 30f);
            _debug.LogAction(ent, "visitor-lust", extra: "aphrodisiac");
        }

        lust.AphrodisiacUntil = _timing.CurTime + AphrodisiacTime;
        if (TryComp<StationVisitorSocialComponent>(ent, out var social))
            social.Aphrodisiac = true;
    }

    private bool IsBusy(EntityUid uid)
    {
        return _social.IsOccupied(uid) || _speech.IsIntimate(uid) || _needs.HearsAlert(uid) || _drives.IsEscaping(uid) || HasComp<SleepingComponent>(uid);
    }

    private bool Sees(EntityUid uid, EntityUid other)
    {
        return _examine.InRangeUnOccluded(uid, other, SightRange);
    }

    /// <summary>
    /// Clothes that were only opened are not a reason for a walk, so they are put in order at the first free moment.
    /// </summary>
    private void Tidy(EntityUid uid, StationVisitorSocialComponent social)
    {
        if (!IsExposing(uid) && !_social.IsOccupied(uid) && !_speech.IsIntimate(uid))
            _social.CoverUp(uid, social);
    }

    #region Showing off

    private void UpdateFlash(EntityUid uid, StationVisitorSocialComponent social, StationVisitorLustComponent lust)
    {
        if (lust.Baring is { } part)
        {
            // Something more important has come up.
            if (IsBusy(uid) || lust.ExposedUntil <= _timing.CurTime)
            {
                lust.Baring = null;
                lust.ExposedUntil = TimeSpan.Zero;
                return;
            }

            switch (_social.Uncover(uid, social, part))
            {
                case VisitorStep.Done:
                    lust.Baring = null;
                    _speech.React(uid, "flash");
                    _debug.LogAction(uid, "visitor-lust", extra: $"flash {part}");
                    break;
                case VisitorStep.Failed:
                    lust.Baring = null;
                    lust.ExposedUntil = TimeSpan.Zero;
                    break;
            }

            return;
        }

        if (!social.IsHorny || _timing.CurTime < lust.NextFlash)
            return;

        lust.NextFlash = In(20f, 40f);
        if (lust.Relieving || lust.ExposedUntil > _timing.CurTime || IsBusy(uid) || !_social.CanTakePartInSex(uid) || !HasAudience(uid))
            return;

        lust.NextFlash = social.Aphrodisiac ? In(90f, 180f) : In(360f, 800f);
        Bare(uid, lust);
    }

    private void Bare(EntityUid uid, StationVisitorLustComponent lust)
    {
        lust.Baring = _social.HasBreasts(uid) && _random.Prob(0.5f) ? ErpBodyPartType.Chest : ErpBodyPartType.Groin;
        lust.ExposedUntil = In(60f, 140f);
    }

    private bool HasAudience(EntityUid uid)
    {
        foreach (var other in _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(Transform(uid).Coordinates, SightRange, LookupFlags.Uncontained))
        {
            if (other.Owner != uid && _mobState.IsAlive(other) && Sees(uid, other))
                return true;
        }

        return false;
    }

    #endregion

    #region Touching

    public bool WantsGrope(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || !social.IsHorny)
            return false;

        var lust = Lust(uid);
        if (lust.GropeTarget is { } target)
            return Exists(target);

        if (_timing.CurTime < lust.NextGrope)
            return false;

        lust.NextGrope = In(4f, 8f);
        if (IsBusy(uid) || !_social.CanTakePartInSex(uid))
            return false;

        lust.GropeTarget = FindGropeTarget(uid);
        return lust.GropeTarget != null;
    }

    public bool FindGrope(EntityUid uid)
    {
        if (Lust(uid).GropeTarget is not { } target || !CanGrope(uid, target))
            return false;

        _visitors.SetMoveTarget(uid, target);
        return true;
    }

    public VisitorStep GropeStep(EntityUid uid)
    {
        var lust = Lust(uid);
        if (lust.GropeTarget is not { } target || !CanGrope(uid, target) || !_interaction.InRangeUnobstructed(uid, target, TouchRange))
            return VisitorStep.Failed;

        _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(target));
        if (!Touch(uid, target))
            return VisitorStep.Failed;

        lust.GropeTarget = null;
        lust.NextGrope = CompOrNull<StationVisitorSocialComponent>(uid)?.Aphrodisiac == true ? In(30f, 70f) : In(150f, 360f);
        if (TryComp<StationVisitorSocialComponent>(target, out var social))
            AnswerTouch(target, social, uid);
        else
            _debug.LogAction(uid, "visitor-lust", target, "touch player");
        return VisitorStep.Done;
    }

    public void StopGrope(EntityUid uid, bool failed)
    {
        Lust(uid).GropeTarget = null;
    }

    private EntityUid? FindGropeTarget(EntityUid uid)
    {
        var found = new List<EntityUid>();
        foreach (var other in _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(Transform(uid).Coordinates, SightRange, LookupFlags.Uncontained))
        {
            if (CanGrope(uid, other) && Sees(uid, other))
                found.Add(other);
        }

        return found.Count > 0 ? _random.Pick(found) : null;
    }

    /// <summary>
    /// Only what is shown openly is touched, never somebody asleep, hurt, or under the shower.
    /// </summary>
    private bool CanGrope(EntityUid uid, EntityUid target)
    {
        if (uid == target
            || TerminatingOrDeleted(target)
            || !_mobState.IsAlive(target)
            || HasComp<GhostComponent>(target)
            || HasComp<SleepingComponent>(target)
            || !_social.CanTakePartInSex(target)
            || !StationVisitorExposure.IntimateVisible(target, EntityManager))
            return false;

        if (HasComp<ActorComponent>(target))
            return CompOrNull<ErpStatusComponent>(target)?.Preference == ErpPreference.Yes;

        return TryComp<StationVisitorComponent>(target, out var visitor)
            && !visitor.Leaving
            && !_traitors.IsRevealed(target)
            && !IsBusy(target)
            && CompOrNull<StationVisitorDriveComponent>(target)?.Current != VisitorDrive.Hygiene;
    }

    private bool Touch(EntityUid uid, EntityUid target)
    {
        var actions = new List<string>();
        if (StationVisitorExposure.GenitalsVisible(target, EntityManager))
        {
            actions.Add("TargetCockFap");
            actions.Add("PussyTouch");
        }

        if (StationVisitorExposure.BreastsVisible(target, EntityManager))
            actions.Add("BoobsMassage");

        // The interaction itself knows whether the target has what it is meant for.
        _random.Shuffle(actions);
        return actions.Any(action => _erp.ProccessInteraction(uid, target, action));
    }

    /// <summary>
    /// A horny visitor touches back. Others may like it, refuse, or hit.
    /// </summary>
    private void AnswerTouch(EntityUid uid, StationVisitorSocialComponent social, EntityUid from)
    {
        _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(from));
        var lust = Lust(uid);
        if (social.IsHorny)
        {
            _debug.LogAction(uid, "visitor-lust", from, "touched welcome");
            _speech.Answer(uid, "grope-welcome", from);
            if ((lust.HighSince != null || Lust(from).HighSince != null) && _random.Prob(0.5f) && _social.TryBeginRelief(uid, from))
                return;

            // The other one shows something too, and the hands go both ways.
            if (!StationVisitorExposure.IntimateVisible(from, EntityManager))
                Bare(from, Lust(from));
            lust.NextGrope = In(4f, 7f);
            return;
        }

        var chance = lust.HighSince != null ? 0.55f : 0.25f;
        chance += social.Character switch
        {
            StationVisitorCharacter.Lively or StationVisitorCharacter.Cheerful or StationVisitorCharacter.Curious => 0.1f,
            StationVisitorCharacter.Shy or StationVisitorCharacter.Aggressive => -0.15f,
            _ => 0f,
        };
        if (_random.Prob(Math.Max(chance, 0.05f)))
        {
            _debug.LogAction(uid, "visitor-lust", from, "touched allow");
            _speech.Answer(uid, "grope-allow", from);
            return;
        }

        lust.Baring = null;
        lust.ExposedUntil = TimeSpan.Zero;
        _social.CoverUp(uid, social);
        _persona.Feel(uid, "groped", -12, 8f);
        var anger = social.Character switch
        {
            StationVisitorCharacter.Aggressive => 0.6f,
            StationVisitorCharacter.Shy => 0.05f,
            _ => 0.2f,
        };
        if (!_random.Prob(anger))
        {
            _debug.LogAction(uid, "visitor-lust", from, "touched refuse");
            _speech.Answer(uid, "grope-refuse", from);
            _social.StepAwayFrom(from, uid);
            return;
        }

        _debug.LogAction(uid, "visitor-lust", from, "touched fight");
        _social.StartBrawl(uid, from);
        if (_random.Prob(0.4f))
            _social.StartBrawl(from, uid);
    }

    #endregion

    #region Relief

    public bool WantsRelief(EntityUid uid)
    {
        var lust = Lust(uid);
        if (lust.Relieving)
            return true;

        if (_timing.CurTime < lust.NextRelief || !TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        var wait = social.Aphrodisiac ? 12 : social.Horny ? 60 : 120;
        var overdue = lust.HighSince is { } since && _timing.CurTime - since >= TimeSpan.FromSeconds(wait);
        if (!overdue && (!social.Horny || _timing.CurTime < lust.NextAlone))
            return false;

        if (IsBusy(uid) || !_social.CanTakePartInSex(uid) || !TryComp<ArousalComponent>(uid, out var arousal) || _arousal.IsRefractory(arousal))
            return false;

        if (overdue)
            return true;

        lust.NextAlone = In(10f, 20f);
        return _drives.IsFree(uid) && IsPrivateHere(uid);
    }

    /// <summary>
    /// A willing partner comes first. Alone, a horny visitor stays where it is, and the rest look for a place without eyes.
    /// </summary>
    public bool FindRelief(EntityUid uid)
    {
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        var lust = Lust(uid);
        if (lust.HighSince != null && FindPartner(uid, social) is { } partner && _social.TryBeginRelief(uid, partner))
        {
            _debug.LogAction(uid, "visitor-lust", partner, "relief together");
            lust.NextRelief = In(60f, 90f);
            return false;
        }

        if (!social.IsHorny && !IsPrivateHere(uid))
        {
            if (!TryFindPrivatePlace(uid, out var place))
            {
                lust.NextRelief = In(45f, 90f);
                return false;
            }

            _visitors.SetMoveTarget(uid, place);
        }

        _debug.LogAction(uid, "visitor-lust", extra: "relief alone");
        lust.Relieving = true;
        lust.Misses = 0;
        lust.NextTouch = TimeSpan.Zero;
        lust.NextAlone = In(240f, 600f);
        return true;
    }

    public VisitorStep ReliefStep(EntityUid uid)
    {
        var lust = Lust(uid);
        if (!lust.Relieving || !TryComp<StationVisitorSocialComponent>(uid, out var social) || !TryComp<ArousalComponent>(uid, out var arousal))
            return VisitorStep.Failed;

        // The need has to end here, or the same plan starts anew every tick until the arousal may grow again.
        if (_arousal.IsRefractory(arousal))
        {
            StopRelief(uid, false);
            return VisitorStep.Done;
        }

        if (_timing.CurTime < lust.NextTouch)
            return VisitorStep.Running;

        if (!social.IsHorny && !IsPrivateHere(uid))
        {
            _speech.React(uid, "caught");
            return VisitorStep.Failed;
        }

        var step = Pleasure(uid, social);
        lust.NextTouch = _timing.CurTime + (step == VisitorStep.Running ? PieceTime : TouchTime);
        if (step == VisitorStep.Failed && ++lust.Misses >= 3)
            return VisitorStep.Failed;

        return VisitorStep.Running;
    }

    public void StopRelief(EntityUid uid, bool failed)
    {
        var lust = Lust(uid);
        if (!lust.Relieving)
            return;

        lust.Relieving = false;
        lust.NextRelief = failed ? In(60f, 120f) : In(180f, 360f);
        if (TryComp<StationVisitorSocialComponent>(uid, out var social) && social.SexPhase == StationVisitorSexPhase.None)
            _social.CoverUp(uid, social);
    }

    /// <summary>
    /// One touch of the visitor's own body, or one piece of clothing less on the way to it.
    /// </summary>
    public VisitorStep Pleasure(EntityUid uid, StationVisitorSocialComponent social)
    {
        if (!_social.CanTakePartInSex(uid))
            return VisitorStep.Failed;

        var step = _social.Uncover(uid, social, ErpBodyPartType.Groin);
        if (step != VisitorStep.Done)
            return step;

        return _erp.ProccessInteraction(uid, uid, HasPenis(uid) ? "CockFap" : "PussyFingering") ? VisitorStep.Done : VisitorStep.Failed;
    }

    private bool HasPenis(EntityUid uid)
    {
        return TryComp<ErpOrganVisualsComponent>(uid, out var visuals) && visuals.Organs.Count > 0
            ? visuals.Organs.ContainsKey(ErpOrganSlots.Penis)
            : CompOrNull<HumanoidAppearanceComponent>(uid)?.Sex != Sex.Female;
    }

    private bool IsPrivateHere(EntityUid uid)
    {
        return _personality.IsPrivate(uid, _transform.GetMapCoordinates(uid));
    }

    /// <summary>
    /// Somebody in sight who wants it as well. An unwilling visitor is never picked.
    /// </summary>
    private EntityUid? FindPartner(EntityUid uid, StationVisitorSocialComponent social)
    {
        var willing = new List<EntityUid>();
        foreach (var other in _lookup.GetEntitiesInRange<StationVisitorSocialComponent>(Transform(uid).Coordinates, SightRange, LookupFlags.Uncontained))
        {
            if (other.Owner == uid
                || !_mobState.IsAlive(other)
                || _traitors.IsRevealed(other)
                || !TryComp<StationVisitorComponent>(other, out var visitor)
                || visitor.Leaving
                || visitor.FollowTarget != null
                || IsBusy(other)
                || !_social.CanTakePartInSex(other)
                || !Sees(uid, other))
                continue;

            var eager = Lust(other).HighSince != null;
            if (eager || other.Comp.Aphrodisiac || other.Comp.Horny && _drives.IsFree(other) && _random.Prob(0.6f))
                willing.Add(other);
        }

        // Two strangers in a sober mind do not always agree.
        return willing.Count > 0 && (social.IsHorny || _random.Prob(0.5f)) ? _random.Pick(willing) : null;
    }

    private bool TryFindPrivatePlace(EntityUid uid, out EntityCoordinates place)
    {
        place = default;
        if (_paths.GetReach(uid, PrivateReach) is not { } reach)
            return false;

        var options = reach.Cost.Where(pair => pair.Value is > 3f and <= PrivateReach).Select(pair => pair.Key).ToList();
        for (var i = 0; i < PrivateTries && options.Count > 0; i++)
        {
            if (!_social.TryOpenTile(_random.PickAndTake(options).Coordinates, out var tile) || !_personality.IsPrivate(uid, _transform.ToMapCoordinates(tile)))
                continue;

            place = tile;
            return true;
        }

        return false;
    }

    #endregion
}

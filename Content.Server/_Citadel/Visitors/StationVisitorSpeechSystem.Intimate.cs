using Content.Shared._Arcane.ERP;
using Content.Shared._Citadel.Visitors;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The separate set of lines for an intimate scene between two consenting adults. While it lasts, nothing else is said.
/// </summary>
public sealed partial class StationVisitorSpeechSystem
{
    private const float HighArousal = 45f;
    private const float NearArousal = 82f;
    private const float PartnerRange = 4f;
    private static readonly TimeSpan SceneTime = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan AfterTime = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan InvitePause = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan IntimateGap = TimeSpan.FromSeconds(3);

    [Dependency] private readonly ArousalSystem _arousal = default!;

    /// <summary>
    /// True from the invitation until the quiet minute after it.
    /// </summary>
    public bool IsIntimate(EntityUid uid)
    {
        if (TryComp<StationVisitorSpeechComponent>(uid, out var speech) && speech.IntimatePartner != null)
            return true;

        return TryComp<StationVisitorSocialComponent>(uid, out var social)
            && (social.SexPhase != StationVisitorSexPhase.None || social.ErpPartner != null || social.Topic == "Sex");
    }

    public bool IsIntimateWith(EntityUid uid, EntityUid other)
    {
        return CompOrNull<StationVisitorSpeechComponent>(uid)?.IntimatePartner == other;
    }

    /// <summary>
    /// An act just happened to this visitor or in front of it.
    /// </summary>
    public bool SeesIntimacy(EntityUid uid)
    {
        return CompOrNull<StationVisitorSocialComponent>(uid)?.WatchTarget != null
            || TryComp<StationVisitorNeedsComponent>(uid, out var needs)
            && needs.ErpSeenUntil > TimeSpan.Zero
            && needs.ErpSeenUntil + IntimateSilence > _timing.CurTime;
    }

    /// <summary>
    /// Both agreed. Every further action with a player keeps the scene going.
    /// </summary>
    public void NoteIntimate(EntityUid uid, EntityUid partner)
    {
        if (!_social.CanTakePartInSex(uid) || !_social.CanTakePartInSex(partner))
            return;

        var speech = Speech(uid);
        if (speech.IntimatePartner != partner || speech.AfterUntil > TimeSpan.Zero)
        {
            ClearIntimate(speech);
            speech.IntimatePartner = partner;
            speech.NextIntimate = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(3f, 7f));
        }

        speech.IntimateUntil = _timing.CurTime + SceneTime;
    }

    /// <summary>
    /// Danger, pain, a refusal, or an interruption. Not a word of this set is said after that.
    /// </summary>
    public void EndIntimate(EntityUid uid)
    {
        if (TryComp<StationVisitorSpeechComponent>(uid, out var speech))
            ClearIntimate(speech);
    }

    /// <summary>
    /// The scene of two visitors came to its natural end.
    /// </summary>
    public void BeginAfter(EntityUid uid, EntityUid partner)
    {
        // A scene cut short by danger leaves nothing to say.
        var speech = Speech(uid);
        if (speech.IntimatePartner == partner)
            StartAfter(speech);
    }

    /// <summary>
    /// The pair has parted. Only a scene that ended by itself still has a few words left.
    /// </summary>
    public void PartPair(EntityUid uid)
    {
        if (TryComp<StationVisitorSpeechComponent>(uid, out var speech) && speech.AfterUntil == TimeSpan.Zero)
            ClearIntimate(speech);
    }

    public void Climax(EntityUid uid)
    {
        var speech = Speech(uid);
        if (speech.IntimatePartner is not { } partner || speech.AfterUntil > TimeSpan.Zero)
            return;

        speech.ClimaxAt = _timing.CurTime;
        SayIntimate(uid, partner, "climax");
        speech.NextIntimate = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(5f, 8f));
    }

    /// <summary>
    /// A line that suits the moment: how far it has gone and how aroused the visitor is.
    /// </summary>
    public bool SayIntimate(EntityUid uid, EntityUid partner)
    {
        var speech = Speech(uid);
        var phase = "low";
        if (!speech.StartSaid)
            phase = "start";
        else if (speech.ClimaxAt > TimeSpan.Zero && _timing.CurTime - speech.ClimaxAt < AfterTime)
            phase = "after";
        else if (TryComp<ArousalComponent>(uid, out var arousal))
        {
            var value = _arousal.GetArousal(arousal);
            if (value >= NearArousal)
                phase = "near";
            else if (value >= HighArousal)
                phase = "high";
        }

        speech.StartSaid = true;
        return SayIntimate(uid, partner, phase);
    }

    /// <summary>
    /// A lodger asks a player to come to its room, and only once in a while.
    /// </summary>
    public bool InviteToRoom(EntityUid uid, EntityUid user)
    {
        var speech = Speech(uid);
        if (IsCooling(speech, "room-invite") || !CanSmallTalk(uid) || !_examine.InRangeUnOccluded(uid, user, ListenRange) || !SayIntimate(uid, user, "room"))
            return false;

        speech.Cooldowns["room-invite"] = _timing.CurTime + InvitePause;
        return true;
    }

    public bool SayIntimate(EntityUid uid, EntityUid partner, string phase)
    {
        if (!_social.CanTakePartInSex(uid) || !_social.CanTakePartInSex(partner))
            return false;

        var speech = Speech(uid);
        if (_timing.CurTime - speech.LastSaid < IntimateGap && phase != "climax")
            return false;

        var danger = new List<string>();
        if (TryComp<StationVisitorComponent>(uid, out var visitor))
            AddDanger(uid, visitor, danger);
        if (danger.Count > 0)
        {
            Urgent(uid, danger[0]);
            return false;
        }

        var prefix = "visitor-sex-" + phase;
        var prefixes = new List<(string Prefix, int Weight)>
        {
            (prefix, 1),
            ($"{prefix}-{CharacterKey(uid)}", CharacterWeight),
            ($"{prefix}-{(IsClose(uid, partner) ? "close" : "new")}", CharacterWeight),
        };
        if (PickLine(uid, speech, prefixes, true) is not { } key)
            return false;

        Utter(uid, speech, key, partner);
        speech.NextIntimate = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(9f, 16f));
        return true;
    }

    /// <summary>
    /// The visitor asks its partner to come along a moment after they have agreed.
    /// </summary>
    public void InviteLater(EntityUid uid, EntityUid partner, string phase)
    {
        var speech = Speech(uid);
        if (speech.IntimatePartner != partner)
            return;

        speech.Invitation = phase;
        speech.NextIntimate = _timing.CurTime + TimeSpan.FromSeconds(1.5);
    }

    private void UpdateIntimate(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, StationVisitorSpeechComponent speech)
    {
        if (speech.IntimatePartner is not { } partner)
            return;

        if (visitor.Leaving || social.Hostile || _drives.IsEscaping(uid) || !Exists(partner) || !_mobState.IsAlive(partner))
        {
            ClearIntimate(speech);
            return;
        }

        var walking = social.SexPhase is StationVisitorSexPhase.Searching or StationVisitorSexPhase.Walking;
        if (!walking && !_transform.InRange(uid, partner, PartnerRange))
        {
            ClearIntimate(speech);
            return;
        }

        var active = social.SexPhase != StationVisitorSexPhase.None || social.ErpPartner == partner || _timing.CurTime < speech.IntimateUntil;
        if (!active && speech.AfterUntil == TimeSpan.Zero)
            StartAfter(speech);

        if (speech.AfterUntil > TimeSpan.Zero && (_timing.CurTime >= speech.AfterUntil || speech.AfterLines <= 0))
        {
            ClearIntimate(speech);
            return;
        }

        if (_timing.CurTime < speech.NextIntimate || HearsSpeech(uid))
            return;

        speech.NextIntimate = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(5f, 9f));
        if (speech.Invitation is { } invitation)
        {
            speech.Invitation = null;
            SayIntimate(uid, partner, invitation);
        }
        else if (speech.AfterUntil > TimeSpan.Zero)
        {
            speech.AfterLines--;
            SayIntimate(uid, partner, "after");
        }
        else if (!walking)
        {
            SayIntimate(uid, partner);
        }
        else if (!speech.WalkSaid && social.SexPhase == StationVisitorSexPhase.Walking)
        {
            speech.WalkSaid = true;
            SayIntimate(uid, partner, "walk");
        }
    }

    private void StartAfter(StationVisitorSpeechComponent speech)
    {
        speech.AfterUntil = _timing.CurTime + AfterTime;
        speech.AfterLines = _random.Next(1, 3);
        speech.NextIntimate = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(1.5f, 6f));
    }

    private static void ClearIntimate(StationVisitorSpeechComponent speech)
    {
        speech.IntimatePartner = null;
        speech.IntimateUntil = TimeSpan.Zero;
        speech.ClimaxAt = TimeSpan.Zero;
        speech.AfterUntil = TimeSpan.Zero;
        speech.AfterLines = 0;
        speech.Invitation = null;
        speech.WalkSaid = false;
        speech.StartSaid = false;
    }

    private bool IsClose(EntityUid uid, EntityUid partner)
    {
        return Speech(uid).Met.GetValueOrDefault(partner) >= FriendMeetings
            || _social.Opinion(uid, partner) >= StationVisitorReputation.Friend;
    }
}

using Robust.Shared.Map;

namespace Content.Shared._Citadel.Visitors;

public enum StationVisitorSexPhase : byte
{
    None,
    Searching,
    Walking,
    Together,
}

/// <summary>
/// Round-local social state for one station visitor.
/// Personal reputation is keyed by the character name.
/// </summary>
[RegisterComponent]
public sealed partial class StationVisitorSocialComponent : Component
{
    [DataField]
    public bool Horny;

    /// <summary>
    /// An aphrodisiac acts on the visitor now.
    /// </summary>
    [ViewVariables]
    public bool Aphrodisiac;

    public bool IsHorny => Horny || Aphrodisiac;

    /// <summary>
    /// A short fight over an insult. The visitor stays on the station after it.
    /// </summary>
    [ViewVariables]
    public bool Brawl;

    /// <summary>
    /// The visitor opened its own fly or pulled its own jacket down, so it also puts them back.
    /// </summary>
    [ViewVariables]
    public bool OpenedFly;

    [ViewVariables]
    public bool PulledDown;

    [DataField]
    public StationVisitorCharacter Character = StationVisitorCharacter.Calm;

    [DataField]
    public StationVisitorTrait Traits;

    [DataField]
    public TimeSpan NextPersonality;

    [DataField]
    public TimeSpan FleeUntil;

    [DataField]
    public EntityUid? PersonalityTarget;

    [DataField]
    public bool Busy;

    [DataField]
    public bool Hostile;

    [DataField]
    public bool Archived;

    [DataField]
    public EntityUid? Partner;

    [DataField]
    public EntityUid? HostileTarget;

    [DataField]
    public EntityUid? LastErpUser;

    [DataField]
    public TimeSpan LastErpAt;

    [DataField]
    public TimeSpan BusyUntil;

    [DataField]
    public TimeSpan FightUntil;

    [DataField]
    public TimeSpan NextSocial;

    [DataField]
    public TimeSpan NextLine;

    [DataField]
    public TimeSpan NextWitness;

    [DataField]
    public int LineIndex;

    [DataField]
    public bool LineFromPartner;

    [DataField]
    public string? Topic;

    [DataField]
    public List<string> Lines = new();

    [DataField]
    public Dictionary<string, int> Reputation = new();

    /// <summary>
    /// What each opinion comes from, the latest first.
    /// </summary>
    [ViewVariables]
    public Dictionary<string, List<string>> Reasons = new();

    /// <summary>
    /// How many times in a row somebody has done the same favor.
    /// </summary>
    [ViewVariables]
    public Dictionary<(string Key, string Reason), (int Count, TimeSpan At)> Favors = new();

    [ViewVariables]
    public EntityUid? LastAttacker;

    [ViewVariables]
    public TimeSpan LastAttackAt;

    /// <summary>
    /// Who treated the visitor last. A cure is their merit.
    /// </summary>
    [ViewVariables]
    public EntityUid? LastHelper;

    [ViewVariables]
    public TimeSpan LastHelpAt;

    [DataField]
    public HashSet<string> Contacts = new();

    [DataField]
    public HashSet<string> ContactOffered = new();

    [DataField]
    public Dictionary<string, TimeSpan> TalkReady = new();

    [DataField]
    public Dictionary<string, TimeSpan> FriendlyReady = new();

    [DataField]
    public List<EntityUid> StoredClothes = new();

    [DataField]
    public EntityUid? PendingReviver;

    [DataField]
    public EntityUid? TalkUser;

    [DataField]
    public EntityUid? ErpPartner;

    [DataField]
    public EntityUid? WatchTarget;

    public TimeSpan WatchStarted;

    public TimeSpan NextWatchLine;

    public TimeSpan NextWatchAllowed;

    public bool WatchDecided;

    public bool WatchStay;

    /// <summary>
    /// Someone the visitor stopped watching and now steps away from.
    /// </summary>
    public EntityUid? WalkAwayFrom;

    [DataField]
    public TimeSpan HoldUntil;

    [DataField]
    public TimeSpan NextErpResponse;

    [DataField]
    public string? ErpResponse;

    public StationVisitorSexPhase SexPhase;

    /// <summary>
    /// The shared point both visitors walk to before sex.
    /// </summary>
    public EntityCoordinates? SexSpot;

    public bool SexArrived;

    /// <summary>
    /// Slot each stored item was taken from.
    /// </summary>
    public Dictionary<EntityUid, string> StoredSlots = new();
}

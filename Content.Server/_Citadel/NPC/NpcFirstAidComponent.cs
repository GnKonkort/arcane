using Content.Shared.DoAfter;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// State of an NPC that treats wounds, its own or an ally's, and of an ally that is being treated.
/// </summary>
[RegisterComponent]
public sealed partial class NpcFirstAidComponent : Component
{
    [ViewVariables]
    public TimeSpan NextTreatment;

    [ViewVariables]
    public TimeSpan NextSearch;

    /// <summary>
    /// Medicine that did nothing for a patient and the time until which it is skipped.
    /// </summary>
    [ViewVariables]
    public Dictionary<(EntityUid Item, EntityUid Patient), TimeSpan> Useless = new();

    /// <summary>
    /// The treatment in progress.
    /// </summary>
    [ViewVariables]
    public NpcTreatment? Treatment;

    /// <summary>
    /// The item the NPC walks to.
    /// </summary>
    [ViewVariables]
    public EntityUid? Wanted;

    [ViewVariables]
    public TimeSpan NextPatientSearch;

    /// <summary>
    /// The ally found by the last search.
    /// </summary>
    [ViewVariables]
    public EntityUid? FoundPatient;

    /// <summary>
    /// That ally is dead or in critical condition.
    /// </summary>
    [ViewVariables]
    public bool FoundUrgent;

    /// <summary>
    /// Allies the NPC could not reach or help and the time until which they are skipped.
    /// </summary>
    [ViewVariables]
    public Dictionary<EntityUid, TimeSpan> SkippedPatients = new();

    [ViewVariables]
    public NpcAidJob? Job;

    /// <summary>
    /// Someone is treating this NPC, so it stands still until this time.
    /// </summary>
    [ViewVariables]
    public TimeSpan HoldUntil;

    /// <summary>
    /// How many times this patient was shocked without coming back.
    /// </summary>
    [ViewVariables]
    public int FailedZaps;
}

public sealed class NpcTreatment
{
    public EntityUid Item;

    public EntityUid Patient;

    /// <summary>
    /// Fast enough to use while an enemy is watching.
    /// </summary>
    public bool Quick;

    /// <summary>
    /// The NPC waits for its own movement to stop, but not longer than this.
    /// </summary>
    public TimeSpan StartBy;

    public TimeSpan NextLook;

    /// <summary>
    /// The item was applied. The action below stays empty when it was instant or refused.
    /// </summary>
    public bool Applied;

    public Content.Shared.DoAfter.DoAfter? Action;

    /// <summary>
    /// A bandage put on to stop bleeding. It comes off as soon as the bleeding stops.
    /// </summary>
    public bool ForBleeding;

    /// <summary>
    /// The item did its work and the action was ended on purpose.
    /// </summary>
    public bool Enough;

    /// <summary>
    /// How much medicine the item held before use.
    /// </summary>
    public float Amount;
}

/// <summary>
/// Help given to one ally, from walking up to the last step.
/// </summary>
public sealed class NpcAidJob
{
    public EntityUid Patient;

    public TimeSpan ArriveBy;

    public bool Walking;

    /// <summary>
    /// The current step of an operation. Only medics operate.
    /// </summary>
    public Content.Shared.DoAfter.DoAfter? Operation;

    /// <summary>
    /// Tending wounds did not lower the damage any more.
    /// </summary>
    public bool CannotTend;
}

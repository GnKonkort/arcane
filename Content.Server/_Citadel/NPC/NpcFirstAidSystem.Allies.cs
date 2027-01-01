using System.Linq;
using System.Numerics;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared._Citadel.NPC;
using Content.Shared._EinsteinEngines.Silicon.Components;
using Content.Shared._Shitmed.Medical.Surgery.Consciousness.Components;
using Content.Shared.Atmos.Rotting;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Components;
using Content.Shared.DoAfter;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Medical;
using Content.Shared.Medical.Healing;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.NPC;
using Content.Shared.NPC.Components;
using Content.Shared.PowerCell;
using Content.Shared.Traits.Assorted;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Help for allies: brings the dead back with a defibrillator, stabilizes those in critical condition, and patches up the rest.
/// </summary>
public sealed partial class NpcFirstAidSystem
{
    /// <summary>
    /// A body is patched up to this damage before the shock, so the patient can get up soon after it.
    /// </summary>
    private const float ReviveDamage = 70f;

    private const float AllyHurt = 0.15f;
    private const float AidRange = 10f;
    private const float AidReach = 1.2f;
    private const int MaxZaps = 6;
    private const float ShockDamage = 5f;

    private static readonly ProtoId<ReagentPrototype> EmergencyDrug = "Epinephrine";
    private static readonly ProtoId<SpeciesPrototype> Plasmaman = "Plasmaman";
    private static readonly TimeSpan PatientSearchPause = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ArriveTime = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan HoldTime = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan SkipPause = TimeSpan.FromSeconds(15);

    [Dependency] private readonly NPCSteeringSystem _steering = default!;
    [Dependency] private readonly NpcSquadSystem _squads = default!;
    [Dependency] private readonly PowerCellSystem _cells = default!;
    [Dependency] private readonly SharedRottingSystem _rotting = default!;

    private enum AidStep : byte
    {
        None,
        UseItem,
        Operate,
    }

    /// <summary>
    /// True when an ally nearby needs help that this NPC can give now. During an attack only medics leave the fight,
    /// and only for the dead and those in critical condition.
    /// </summary>
    public bool CanAid(EntityUid npc, bool urgent)
    {
        var medic = HasComp<NpcMedicComponent>(npc);
        var attacking = _squads.IsAttacking(npc);
        if (attacking && !(medic && urgent) || !CanUseHands(npc))
            return false;

        var now = _timing.CurTime;
        var aid = EnsureComp<NpcFirstAidComponent>(npc);
        if (now >= aid.NextPatientSearch)
        {
            aid.NextPatientSearch = now + PatientSearchPause;
            aid.FoundPatient = null;
            if (!SeesEnemy(npc))
                FindPatient((npc, aid));
        }

        // A medic without a fight around has nothing more important to do.
        return aid.FoundPatient is { } patient &&
               !TerminatingOrDeleted(patient) &&
               (!urgent || aid.FoundUrgent || medic && !attacking);
    }

    /// <summary>
    /// True when this NPC has something to do for the patient, wherever the patient is.
    /// </summary>
    public bool CanHelp(EntityUid npc, EntityUid patient)
    {
        return CanUseHands(npc) && !TerminatingOrDeleted(patient) && GetStep(npc, patient, null, out _) != AidStep.None;
    }

    public bool IsAiding(EntityUid npc)
    {
        return TryComp<NpcFirstAidComponent>(npc, out var aid) && aid.Job != null;
    }

    /// <summary>
    /// A short pause after an interrupted treatment.
    /// </summary>
    public bool IsResting(EntityUid npc)
    {
        return TryComp<NpcFirstAidComponent>(npc, out var aid) && _timing.CurTime < aid.NextTreatment;
    }

    public void StartAid(EntityUid npc)
    {
        var aid = EnsureComp<NpcFirstAidComponent>(npc);
        if (aid.FoundPatient is { } patient)
            StartAid(npc, patient);
    }

    public void StartAid(EntityUid npc, EntityUid patient)
    {
        var aid = EnsureComp<NpcFirstAidComponent>(npc);
        aid.FoundPatient = null;
        aid.Job = new NpcAidJob { Patient = patient, ArriveBy = _timing.CurTime + ArriveTime };
        _debug.LogAction(npc, "aid-begin", patient, $"hurt={GetHurt(patient):0.00}");
    }

    public HTNOperatorStatus UpdateAid(EntityUid npc)
    {
        if (!TryComp<NpcFirstAidComponent>(npc, out var aid) || aid.Job is not { } job)
            return HTNOperatorStatus.Failed;

        var patient = job.Patient;
        if (TerminatingOrDeleted(patient))
            return HTNOperatorStatus.Finished;

        Hold(patient);
        if (aid.Treatment is { } treatment)
        {
            var status = UpdateUse(npc, treatment);
            if (status == HTNOperatorStatus.Continuing)
            {
                if (!IsPatchedUp(patient, treatment.Item))
                    return status;

                treatment.Enough = true;
            }

            FinishUse(npc, aid);
            return SeesEnemy(npc) || _timing.CurTime < aid.NextTreatment
                ? HTNOperatorStatus.Finished
                : HTNOperatorStatus.Continuing;
        }

        if (job.Operation is { } operation)
        {
            if (operation is { Cancelled: false, Completed: false })
                return HTNOperatorStatus.Continuing;

            job.Operation = null;
            if (operation.Cancelled)
            {
                aid.NextTreatment = _timing.CurTime + InterruptPause;
                return HTNOperatorStatus.Finished;
            }
        }

        if (!TryReach(npc, aid, job))
            return HTNOperatorStatus.Finished;

        if (job.Walking || IsMoving(npc) && _timing.CurTime < job.ArriveBy)
            return HTNOperatorStatus.Continuing;

        switch (GetStep(npc, patient, job, out var item))
        {
            case AidStep.UseItem when BeginUse(npc, patient, item, quick: false):
                return HTNOperatorStatus.Continuing;
            case AidStep.Operate when TryOperate(npc, job):
                return HTNOperatorStatus.Continuing;
            default:
                return HTNOperatorStatus.Finished;
        }
    }

    public void StopAid(EntityUid npc)
    {
        if (!TryComp<NpcFirstAidComponent>(npc, out var aid) || aid.Job is not { } job)
            return;

        FinishUse(npc, aid);
        if (job.Operation is { Cancelled: false, Completed: false } operation)
            _doAfter.Cancel(operation.Id);

        aid.Job = null;
        _steering.Unregister(npc);
        if (TryComp<NpcFirstAidComponent>(job.Patient, out var held))
            held.HoldUntil = TimeSpan.Zero;

        _debug.LogAction(npc, "aid-end", TerminatingOrDeleted(job.Patient) ? null : job.Patient, $"hurt={GetHurt(job.Patient):0.00} dead={_mobState.IsDead(job.Patient)}");
    }

    /// <summary>
    /// True while an ally is treating this NPC, so it should stand still.
    /// </summary>
    public bool IsHeld(EntityUid npc)
    {
        return TryComp<NpcFirstAidComponent>(npc, out var aid) && _timing.CurTime < aid.HoldUntil;
    }

    private void Hold(EntityUid patient)
    {
        if (HasComp<ActiveNPCComponent>(patient))
            EnsureComp<NpcFirstAidComponent>(patient).HoldUntil = _timing.CurTime + HoldTime;
    }

    /// <summary>
    /// Walks up to the patient. False when the patient cannot be reached.
    /// </summary>
    private bool TryReach(EntityUid npc, NpcFirstAidComponent aid, NpcAidJob job)
    {
        if (_transform.InRange(npc, job.Patient, AidReach + 0.2f) && _interaction.InRangeUnobstructed(npc, job.Patient))
        {
            if (job.Walking)
                _steering.Unregister(npc);

            job.Walking = false;
            return true;
        }

        var now = _timing.CurTime;
        if (now < job.ArriveBy)
        {
            if (!job.Walking)
            {
                job.Walking = true;
                var steering = _steering.Register(npc, new EntityCoordinates(job.Patient, Vector2.Zero));
                steering.Range = AidReach;
                steering.ArriveOnLineOfSight = false;
                return true;
            }

            if (TryComp<NPCSteeringComponent>(npc, out var current) && current.Status == SteeringStatus.Moving)
                return true;
        }

        aid.SkippedPatients[job.Patient] = now + SkipPause;
        _debug.LogAction(npc, "aid-no-path", job.Patient);
        return false;
    }

    private void FindPatient(Entity<NpcFirstAidComponent> npc)
    {
        var best = float.MaxValue;
        foreach (var (patient, urgent, distance) in GetHurtAllies(npc))
        {
            // The urgent ones come first, whatever the distance.
            var cost = distance + (urgent ? 0f : 100f);
            if (cost >= best || GetStep(npc, patient, null, out _) == AidStep.None)
                continue;

            best = cost;
            npc.Comp.FoundPatient = patient;
            npc.Comp.FoundUrgent = urgent;
        }
    }

    private IEnumerable<(EntityUid Patient, bool Urgent, float Distance)> GetHurtAllies(Entity<NpcFirstAidComponent> npc)
    {
        var now = _timing.CurTime;
        var origin = _transform.GetMapCoordinates(npc);
        var medic = CompOrNull<NpcMedicComponent>(npc);
        var range = medic?.SearchRange ?? AidRange;
        foreach (var other in _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(origin, range, LookupFlags.Uncontained))
        {
            var ally = other.Owner;
            if (ally == npc.Owner ||
                !HasComp<MobStateComponent>(ally) ||
                !_factions.IsEntityFriendly(npc.Owner, ally) ||
                npc.Comp.SkippedPatients.TryGetValue(ally, out var until) && now < until)
                continue;

            var urgent = _mobState.IsIncapacitated(ally);
            if (!urgent && GetHurt(ally) < GetAllyLimit(medic != null) && !IsBleeding(ally) && !NeedsSurgeryBy(npc, ally) ||
                IsTakenByOther(npc, ally) ||
                medic == null && !_examine.InRangeUnOccluded(npc, ally, range))
                continue;

            var distance = (_transform.GetMapCoordinates(ally).Position - origin.Position).Length();
            yield return (ally, urgent, distance);
        }
    }

    /// <summary>
    /// A medic takes care of small wounds too, because the others leave them to it.
    /// </summary>
    private static float GetAllyLimit(bool medic)
    {
        return medic ? CalmHurt : AllyHurt;
    }

    /// <summary>
    /// True when the squad's medic can take this patient or already treats it. Then the others only stop bleeding.
    /// </summary>
    private bool IsMedicFree(EntityUid npc, EntityUid patient)
    {
        return _squads.GetMates(npc).Any(mate =>
            mate != patient &&
            TryComp<NpcMedicComponent>(mate, out var medic) &&
            HasComp<ActiveNPCComponent>(mate) &&
            _mobState.IsAlive(mate) &&
            !IsAlert(mate) &&
            _transform.InRange(mate, patient, medic.SearchRange) &&
            (!TryComp<NpcFirstAidComponent>(mate, out var aid) || CanTake(aid)));

        bool CanTake(NpcFirstAidComponent aid)
        {
            if (aid.SkippedPatients.TryGetValue(patient, out var until) && _timing.CurTime < until)
                return false;

            return aid.Job != null ? aid.Job.Patient == patient : aid.Treatment == null;
        }
    }

    private bool IsTakenByOther(EntityUid npc, EntityUid patient)
    {
        var query = EntityQueryEnumerator<NpcFirstAidComponent, ActiveNPCComponent>();
        while (query.MoveNext(out var uid, out var aid, out _))
        {
            if (uid != npc && aid.Job?.Patient == patient)
                return true;
        }

        return false;
    }

    private AidStep GetStep(EntityUid npc, EntityUid patient, NpcAidJob? job, out EntityUid item)
    {
        item = default;
        if (!TryComp<DamageableComponent>(patient, out var damage))
            return AidStep.None;

        var medic = HasComp<NpcMedicComponent>(npc);
        var limited = !medic && IsMedicFree(npc, patient);
        if (_mobState.IsDead(patient))
        {
            if (limited || !CanRevive(patient) || !TryFindDefibrillator(npc, patient, out var defibrillator))
                return AidStep.None;

            if (medic && NeedsSurgery(patient))
                return AidStep.Operate;

            if (damage.TotalDamage.Float() > ReviveDamage)
            {
                if (medic && job?.CannotTend != true)
                    return AidStep.Operate;

                if (TryChooseItem(npc, patient, Carried(npc), false, out item, out _))
                    return AidStep.UseItem;
            }

            item = defibrillator;
            return WouldRevive((patient, damage)) ? AidStep.UseItem : AidStep.None;
        }

        var critical = _mobState.IsCritical(patient);
        if (critical && !limited && CanTakeEmergencyPen(patient) && TryFindPen(npc, patient, EmergencyPen, EmergencyDrug, out item))
            return AidStep.UseItem;

        if (medic && NeedsSurgery(patient))
            return AidStep.Operate;

        var hurt = !limited && (critical || GetHurt(patient) >= GetAllyLimit(medic));
        if (!hurt && !IsBleeding(patient))
            return AidStep.None;

        // Operations come first for a medic. Medicine is for what they cannot fix.
        if (medic && job?.CannotTend != true)
            return AidStep.Operate;

        var items = hurt ? Carried(npc) : Carried(npc).Where(StopsBleeding);
        return TryChooseItem(npc, patient, items, false, out item, out _) ? AidStep.UseItem : AidStep.None;
    }

    private bool CanTakeEmergencyPen(EntityUid patient)
    {
        return !HasComp<SiliconComponent>(patient) &&
               !(TryComp<HumanoidAppearanceComponent>(patient, out var humanoid) && humanoid.Species == Plasmaman);
    }

    private bool CanRevive(EntityUid patient)
    {
        return !HasComp<UnrevivableComponent>(patient) &&
               !_rotting.IsRotten(patient) &&
               !(TryComp<ConsciousnessComponent>(patient, out var consciousness) && consciousness.ForceDead) &&
               !(TryComp<NpcFirstAidComponent>(patient, out var aid) && aid.FailedZaps >= MaxZaps);
    }

    /// <summary>
    /// Makes the same check that the shock itself will make.
    /// </summary>
    private bool WouldRevive(Entity<DamageableComponent> patient)
    {
        if (!_thresholds.TryGetThresholdForState(patient, MobState.Dead, out var dead))
            return false;

        const float zapHeal = 40f;
        var suffocation = Math.Min(zapHeal, GetDamage(patient, "Asphyxiation"));
        return _thresholds.CheckVitalDamage(patient, patient.Comp).Float() + ShockDamage - suffocation < dead.Value.Float();
    }

    private bool TryFindDefibrillator(EntityUid npc, EntityUid patient, out EntityUid item)
    {
        item = Carried(npc).FirstOrDefault(ent => IsUsableDefibrillator(npc, patient, ent));
        return item.IsValid();
    }

    private bool IsUsableDefibrillator(EntityUid npc, EntityUid patient, EntityUid item)
    {
        return HasComp<DefibrillatorComponent>(item) &&
               !IsGone(item) &&
               _cells.HasActivatableCharge(item) &&
               !(TryComp<NpcFirstAidComponent>(npc, out var aid) &&
                 aid.Useless.TryGetValue((item, patient), out var until) &&
                 _timing.CurTime < until);
    }

    /// <summary>
    /// True when a dead patient no longer needs this bandage, because it is time for the shock.
    /// </summary>
    private bool IsPatchedUp(EntityUid patient, EntityUid item)
    {
        return HasComp<HealingComponent>(item) &&
               _mobState.IsDead(patient) &&
               TryComp<DamageableComponent>(patient, out var damage) &&
               damage.TotalDamage.Float() <= ReviveDamage;
    }

    /// <summary>
    /// Finds a loose defibrillator for a dead ally, or medicine for a wounded one, when the NPC does not carry it.
    /// </summary>
    private bool TryFindForAlly(EntityUid npc, float range, out EntityUid item)
    {
        item = default;
        if (IsAlert(npc) || !TryComp<NpcFirstAidComponent>(npc, out var aid))
            return false;

        foreach (var (ally, _, _) in GetHurtAllies((npc, aid)))
        {
            if (GetStep(npc, ally, null, out _) != AidStep.None || !HasComp<NpcMedicComponent>(npc) && IsMedicFree(npc, ally))
                continue;

            if (_mobState.IsDead(ally))
            {
                if (CanRevive(ally) &&
                    !Carried(npc).Any(HasComp<DefibrillatorComponent>) &&
                    TryFindNearest(npc, range, ent => IsUsableDefibrillator(npc, ally, ent), out item))
                    return true;

                continue;
            }

            if (TryFindLooseFor(npc, ally, range, false, out item))
                return true;
        }

        return false;
    }
}

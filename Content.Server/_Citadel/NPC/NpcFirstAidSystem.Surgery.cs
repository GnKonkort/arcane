using System.Linq;
using Content.Shared._Citadel.NPC;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Robust.Shared.Audio.Systems;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Operations by NPC medics. They need no tools, table, or anesthesia: every step plays a random surgery sound and then
/// repairs one body part or tends wounds.
/// </summary>
public sealed partial class NpcFirstAidSystem
{
    /// <summary>
    /// Enough to close every bleeding wound of a body part.
    /// </summary>
    private const float StopAllBleeding = 100f;

    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly TraumaSystem _traumas = default!;
    [Dependency] private readonly WoundSystem _wounds = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<NpcMedicComponent, NpcSurgeryDoAfterEvent>(OnOperated);
    }

    private bool TryOperate(EntityUid npc, NpcAidJob job)
    {
        if (!TryComp<NpcMedicComponent>(npc, out var medic) || SeesEnemy(npc))
            return false;

        _brawlers.Sheathe(npc);
        _guns.TryHolsterGuns(npc);
        var started = _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, npc, medic.StepTime, new NpcSurgeryDoAfterEvent(), npc, target: job.Patient)
        {
            BreakOnMove = true,
            BreakOnWeightlessMove = false,
            BreakOnDamage = false,
        });
        if (!started || !TryComp<DoAfterComponent>(npc, out var actions))
            return false;

        foreach (var action in actions.DoAfters.Values)
        {
            if (action.Args.Event is NpcSurgeryDoAfterEvent && !action.Cancelled && !action.Completed)
                job.Operation = action;
        }

        _audio.PlayPvs(medic.Sound, job.Patient);
        return job.Operation != null;
    }

    private void OnOperated(Entity<NpcMedicComponent> npc, ref NpcSurgeryDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Target is not { } patient || TerminatingOrDeleted(patient))
            return;

        args.Handled = true;
        if (TryRepairPart(patient, out var part))
        {
            _debug.LogAction(npc, "operate", patient, $"part={ToPrettyString(part)}");
            return;
        }

        var before = GetTotalDamage(patient);
        var bleeding = IsBleeding(patient);
        TendWounds(npc, patient);
        var after = GetTotalDamage(patient);
        if (after >= before && !(bleeding && !IsBleeding(patient)) && TryComp<NpcFirstAidComponent>(npc, out var aid) && aid.Job is { } job)
        {
            job.CannotTend = true;
            aid.SkippedPatients[patient] = _timing.CurTime + SkipPause;
        }

        _debug.LogAction(npc, "tend", patient, $"damage={before:0}->{after:0}");
    }

    private bool NeedsSurgeryBy(EntityUid npc, EntityUid patient)
    {
        return HasComp<NpcMedicComponent>(npc) && NeedsSurgery(patient);
    }

    private bool NeedsSurgery(EntityUid patient)
    {
        return HasComp<BodyComponent>(patient) && _body.GetBodyChildren(patient).Any(part => NeedsRepair(part.Id));
    }

    private bool NeedsRepair(EntityUid part)
    {
        return _traumas.HasBoneDamage(part) || _traumas.HasOrganDamage(part) || _traumas.HasHealingBlockingTrauma(part);
    }

    /// <summary>
    /// Mends the bones and organs of the first damaged body part and removes everything that keeps its wounds from healing.
    /// Lost limbs and organs do not come back.
    /// </summary>
    private bool TryRepairPart(EntityUid patient, out EntityUid part)
    {
        part = _body.GetBodyChildren(patient).Select(child => child.Id).FirstOrDefault(NeedsRepair);
        if (!part.IsValid())
            return false;

        foreach (var (organ, component) in _body.GetPartOrgans(part).ToArray())
        {
            if (component.OrganIntegrity < component.IntegrityCap || component.IntegrityModifiers.Count > 0)
                _traumas.RestoreOrganIntegrity(organ, component);
        }

        if (TryComp<WoundableComponent>(part, out var woundable) && woundable.Bone != null)
        {
            foreach (var bone in woundable.Bone.ContainedEntities.ToArray())
            {
                if (TryComp<BoneComponent>(bone, out var component))
                    _traumas.SetBoneIntegrity(bone, component.IntegrityCap, component);
            }
        }

        if (_traumas.TryGetWoundableTrauma(part, out var traumas))
        {
            foreach (var trauma in traumas)
            {
                _traumas.RemoveTrauma(trauma);
            }
        }

        _wounds.TryHealBleedingWounds(part, -StopAllBleeding, out _);
        _traumas.UpdateBodyBoneAlert(patient);
        return true;
    }

    private void TendWounds(Entity<NpcMedicComponent> npc, EntityUid patient)
    {
        var left = npc.Comp.TendAmount;
        foreach (var (part, _) in _body.GetBodyChildren(patient).ToArray())
        {
            _wounds.TryHealBleedingWounds(part, -StopAllBleeding, out _);
            if (left <= 0f || !TryComp<DamageableComponent>(part, out var damage) || damage.TotalDamage <= 0)
                continue;

            // Every kind of damage on the part goes down by the same share.
            var before = damage.TotalDamage.Float();
            var share = Math.Min(1f, left / before);
            _damageable.ChangeDamage(part, new DamageSpecifier(damage.Damage) * -share, true, false, npc);
            left -= Math.Max(0f, before - damage.TotalDamage.Float());
        }

        if (!TryComp<BloodstreamComponent>(patient, out var blood))
            return;

        if (blood.BleedAmount > 0f)
            _blood.TryModifyBleedAmount((patient, blood), -blood.BleedAmount);

        if (_blood.GetBloodLevel((patient, blood)) < LowBlood)
            _blood.TryModifyBloodLevel((patient, blood), npc.Comp.BloodAmount);
    }

    private float GetTotalDamage(EntityUid patient)
    {
        return TryComp<DamageableComponent>(patient, out var damage) ? damage.TotalDamage.Float() : 0f;
    }
}

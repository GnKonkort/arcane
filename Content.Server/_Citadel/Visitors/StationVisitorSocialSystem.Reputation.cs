using System.Linq;
using Content.Shared._Citadel.Visitors;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage.Components;
using Robust.Shared.Player;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The opinion each visitor has of each person, and what it comes from: help, work, harm, and what the visitor has seen.
/// </summary>
public sealed partial class StationVisitorSocialSystem
{
    private const int ReasonsKept = 3;
    private const float HurtDamage = 5f;
    private static readonly TimeSpan HelpMemory = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan KillMemory = TimeSpan.FromMinutes(3);

    /// <summary>
    /// A visitor remembers what somebody did for it, or to it.
    /// </summary>
    public void Thank(Entity<StationVisitorComponent> visitor, EntityUid user, int delta, string reason)
    {
        if (HasComp<ActorComponent>(user) && TryComp<StationVisitorSocialComponent>(visitor, out var social))
            AddReputation(visitor, social, user, delta, reason);
    }

    /// <summary>
    /// Who has treated the visitor lately, so a finished cure has somebody to thank.
    /// </summary>
    public EntityUid? RecentHelper(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social)
            && _timing.CurTime - social.LastHelpAt <= HelpMemory
            && Exists(social.LastHelper)
                ? social.LastHelper
                : null;
    }

    /// <summary>
    /// The level of acquaintance in words.
    /// </summary>
    public string RankFor(EntityUid uid, EntityUid user)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social) ? RankText(social.Reputation, CharacterKey(user)) : string.Empty;
    }

    private string RankText(Dictionary<string, int> opinions, string key)
    {
        return Loc.GetString($"visitor-rank-{(opinions.TryGetValue(key, out var value) ? StationVisitorReputation.Rank(value) : "stranger")}");
    }

    private string ReasonsText(Dictionary<string, List<string>> reasons, string key)
    {
        return reasons.TryGetValue(key, out var list)
            ? string.Join(", ", list.Select(reason => Loc.GetString($"visitor-reason-{reason}")))
            : string.Empty;
    }

    private void AddReputation(Entity<StationVisitorComponent> visitor, StationVisitorSocialComponent social, EntityUid user, int delta, string reason)
    {
        if (delta == 0)
            return;

        var key = CharacterKey(user);
        var current = GetReputation(social, key, visitor.Comp.Station);
        var next = StationVisitorReputation.Clamp(current + delta);
        social.Reputation[key] = next;
        if (!social.Reasons.TryGetValue(key, out var reasons))
            social.Reasons[key] = reasons = new List<string>();

        reasons.Remove(reason);
        reasons.Insert(0, reason);
        if (reasons.Count > ReasonsKept)
            reasons.RemoveAt(ReasonsKept);

        _debug.LogAction(visitor, "visitor-opinion", extra: $"of={key} {reason} {delta:+0;-0} now={next}");
        if (current < StationVisitorReputation.Friend && next >= StationVisitorReputation.Friend)
            OfferContacts(visitor, social, key);
    }

    /// <summary>
    /// A kindness that can be repeated. Each time in a row it is worth less.
    /// </summary>
    private void AddFavor(Entity<StationVisitorComponent> visitor, StationVisitorSocialComponent social, EntityUid user, int value, string reason, bool pause = true)
    {
        var id = (CharacterKey(user), reason);
        var (count, at) = social.Favors.GetValueOrDefault(id);
        var gap = _timing.CurTime - at;
        if (count > 0 && pause && gap < StationVisitorReputation.FavorPause)
            return;

        if (gap > StationVisitorReputation.FavorMemory)
            count = 0;

        social.Favors[id] = (count + 1, _timing.CurTime);
        AddReputation(visitor, social, user, StationVisitorReputation.Favor(value, count), reason);
    }

    private void NoteHelp(StationVisitorSocialComponent social, EntityUid user)
    {
        social.LastHelper = user;
        social.LastHelpAt = _timing.CurTime;
    }

    private bool IsOperating(EntityUid patient, EntityUid surgeon)
    {
        return _ui.IsUiOpen(patient, SurgeryUIKey.Key, surgeon);
    }

    /// <summary>
    /// Medicine helps only the one who is hurt, and poison is an assault.
    /// </summary>
    private void ReactToInjection(Entity<StationVisitorComponent> visitor, StationVisitorSocialComponent social, EntityUid user, List<string> reagents)
    {
        if (_traitors.IsRevealed(visitor))
            return;

        var poison = false;
        var medicine = false;
        foreach (var id in reagents)
        {
            if (!_proto.TryIndex<ReagentPrototype>(id, out var reagent) || reagent.Metabolisms == null)
                continue;

            var cures = reagent.Metabolisms.ContainsKey("Medicine");
            medicine |= cures;
            poison |= !cures && reagent.Metabolisms.ContainsKey("Poison");
        }

        // A surgeon may put the patient to sleep.
        if (poison && !IsOperating(visitor, user))
        {
            _mind.Remember(visitor, Name(user), "hurt");
            _persona.Feel(visitor, "poisoned", -30, 15f);
            _speech.Answer(visitor, "poisoned", user);
            if (HasComp<ActorComponent>(user) && !HasComp<StationVisitorComponent>(user))
            {
                StartAssault(visitor, social, user);
                AddReputation(visitor, social, user, StationVisitorReputation.Poison, "poison");
                if (GetReputation(social, user) <= StationVisitorReputation.Hostile)
                    BecomeHostile(visitor, social, user);
            }

            return;
        }

        if (!medicine || !TryComp<DamageableComponent>(visitor, out var damage) || damage.TotalDamage.Float() < HurtDamage)
            return;

        NoteHelp(social, user);
        AddFavor(visitor, social, user, StationVisitorReputation.Inject, "medicine");
        Witness(visitor, user, StationVisitorReputation.SawHelp, "saw-help");
        _persona.Feel(visitor, "healed", 12);
        _speech.AnswerRarely(visitor, "heal", user);
    }

    private void NoteAssault(Entity<StationVisitorComponent> visitor, StationVisitorSocialComponent social, EntityUid attacker, float damage)
    {
        var loss = StationVisitorReputation.Damage(damage);
        if (StartAssault(visitor, social, attacker))
            loss += StationVisitorReputation.FirstHit;
        AddReputation(visitor, social, attacker, loss, "hurt");
    }

    /// <summary>
    /// A series of hits is one assault for the station and for those who see it. True for the first hit.
    /// </summary>
    private bool StartAssault(Entity<StationVisitorComponent> visitor, StationVisitorSocialComponent social, EntityUid attacker)
    {
        var first = social.LastAttacker != attacker || _timing.CurTime - social.LastAttackAt > StationVisitorReputation.AssaultGap;
        social.LastAttacker = attacker;
        social.LastAttackAt = _timing.CurTime;

        // Whoever defends against a furious visitor is not to blame.
        if (!first || social.Hostile)
            return false;

        _reviews.ChangePopularity(visitor.Comp.Station, -StationVisitorEconomy.AssaultPopularity, "assault");
        Witness(visitor, attacker, StationVisitorReputation.SawAttack, "saw-attack", -12);
        return true;
    }

    private void NoteDeath(Entity<StationVisitorComponent> visitor, EntityUid? origin)
    {
        // A traitor took off its mask, and nobody mourns it.
        if (_traitors.IsRevealed(visitor) || !TryComp<StationVisitorSocialComponent>(visitor, out var social))
            return;

        var killer = origin is { } source && Exists(source)
            ? ResolveAttacker(source)
            : _timing.CurTime - social.LastAttackAt <= KillMemory ? social.LastAttacker : null;
        var murder = killer != visitor.Owner && !social.Hostile && Exists(killer) && HasComp<ActorComponent>(killer) && !HasComp<StationVisitorComponent>(killer);
        _reviews.NoteDeath(visitor, murder);
        if (murder)
            Witness(visitor, killer!.Value, StationVisitorReputation.SawKill, "saw-kill", -20);
    }

    /// <summary>
    /// Everybody who sees what somebody does to this visitor thinks better or worse of them.
    /// </summary>
    private void Witness(EntityUid visitor, EntityUid actor, int delta, string reason, int feeling = 0)
    {
        if (!HasComp<ActorComponent>(actor))
            return;

        var place = Transform(visitor);
        var query = EntityQueryEnumerator<StationVisitorComponent, StationVisitorSocialComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var witness, out var social, out var xform))
        {
            if (uid == visitor || uid == actor || !_mobState.IsAlive(uid) || _traitors.IsRevealed(uid) || !CanSee(uid, xform, visitor, place))
                continue;

            if (delta > 0)
                AddFavor((uid, witness), social, actor, delta, reason);
            else
                AddReputation((uid, witness), social, actor, delta, reason);

            if (feeling != 0)
                _persona.Feel(uid, reason, feeling, 12f);
        }
    }
}

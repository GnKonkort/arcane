using System.Linq;
using Content.Server._Citadel.NPC;
using Content.Server.NPC.HTN;
using Content.Shared._Citadel.CCVars;
using Content.Shared._Citadel.NPC;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Damage.Systems;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Polymorph;
using Content.Shared.Random.Helpers;
using Content.Shared.Station;
using Content.Shared.Whitelist;
using Content.Shared.Zombies;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Gives a few visitors a hidden role and reveals it later. Until then the visitor is an ordinary guest in every way.
/// A revealed one keeps its body, name, and memory, but the drive pyramid lets it do nothing except its role.
/// </summary>
public sealed partial class StationVisitorTraitorSystem : EntitySystem
{
    /// <summary>
    /// Whatever the server settings say, the chance stays below three percent.
    /// </summary>
    private const float MaxChance = 0.029f;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);

    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;
    [Dependency] private readonly HTNSystem _htn = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;

    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<StationVisitorTraitorComponent, DamageChangedEvent>(OnDamage);
        SubscribeLocalEvent<StationVisitorTraitorComponent, NpcPlacePortalDoAfterEvent>(OnPortalPlaced);
        SubscribeLocalEvent<StationVisitorTraitorComponent, NpcSabotageDoAfterEvent>(OnSabotaged);
        SubscribeLocalEvent<StationVisitorTraitorComponent, PolymorphedEvent>(OnPolymorphed);
        SubscribeLocalEvent<EntityZombifiedEvent>(OnZombified);
    }

    public override void Update(float frameTime)
    {
        UpdateChangelings();
        var now = _timing.CurTime;
        if (now < _nextCheck)
            return;

        _nextCheck = now + CheckInterval;
        var ready = new List<Entity<StationVisitorTraitorComponent, StationVisitorComponent>>();
        var sick = new List<Entity<StationVisitorTraitorComponent, StationVisitorComponent>>();
        var landed = new List<Entity<StationVisitorTraitorComponent>>();
        var query = EntityQueryEnumerator<StationVisitorTraitorComponent, StationVisitorComponent>();
        while (query.MoveNext(out var uid, out var traitor, out var visitor))
        {
            if (traitor.TurnAt != null)
            {
                sick.Add((uid, traitor, visitor));
                continue;
            }

            if (IsLandingFor((uid, traitor)))
            {
                landed.Add((uid, traitor));
                continue;
            }

            // On the shuttle there is nobody to act against, and somebody who already leaves goes in peace.
            if (!traitor.Revealed &&
                now >= traitor.RevealAt &&
                !visitor.Leaving &&
                _mobState.IsAlive(uid) &&
                _stations.GetOwningStation(uid) != null)
                ready.Add((uid, traitor, visitor));
        }

        foreach (var ent in sick)
        {
            UpdateSickness(ent);
        }

        foreach (var ent in landed)
        {
            JoinLanding(ent);
        }

        foreach (var ent in ready)
        {
            Reveal(ent);
        }
    }

    /// <summary>
    /// True while the visitor acts out its role. Behind bars it lives like any other prisoner. A changeling between two hunts is a guest again and does not count.
    /// </summary>
    public bool IsRevealed(EntityUid uid)
    {
        return TryComp<StationVisitorTraitorComponent>(uid, out var traitor) && traitor is { Revealed: true, Hidden: false } && !_prison.IsPrisoner(uid);
    }

    /// <summary>
    /// True from the reveal on, whatever the visitor pretends to be. Such a visitor neither leaves nor shows up in the lists.
    /// </summary>
    public bool IsLost(EntityUid uid)
    {
        return TryComp<StationVisitorTraitorComponent>(uid, out var traitor) && traitor.Revealed;
    }

    /// <summary>
    /// Rolls the chance for a visitor that has just arrived.
    /// </summary>
    public void TryAssign(EntityUid uid, EntityUid? station)
    {
        var chance = Math.Clamp(_config.GetCVar(CitadelCCVars.VisitorTraitorChance), 0f, MaxChance);
        if (station == null || !_random.Prob(chance) || CountActive(station.Value) >= _config.GetCVar(CitadelCCVars.VisitorTraitorLimit))
            return;

        var roles = _proto.EnumeratePrototypes<NpcTraitorPrototype>()
            .Where(role => role.Weight > 0f && CanHave(uid, role))
            .ToDictionary(role => role, role => role.Weight);
        if (roles.Count > 0)
            Assign(uid, _random.Pick(roles));
    }

    public bool CanHave(EntityUid uid, NpcTraitorPrototype role)
    {
        return !_whitelist.IsWhitelistPass(role.Blacklist, uid) &&
               !(TryComp<HumanoidAppearanceComponent>(uid, out var looks) && role.BlacklistSpecies.Contains(looks.Species));
    }

    public void Assign(EntityUid uid, NpcTraitorPrototype role, TimeSpan? delay = null)
    {
        var traitor = EnsureComp<StationVisitorTraitorComponent>(uid);
        if (traitor.Revealed)
            return;

        var wait = delay ?? _random.Next(role.MinDelay, role.MaxDelay);
        traitor.Role = role.ID;
        traitor.RevealAt = _timing.CurTime + wait;
        _debug.LogAction(uid, "traitor-assign", extra: $"role={role.ID} delay={wait.TotalSeconds:0}s");
    }

    /// <summary>
    /// Hidden and revealed traitors of a station that can still act.
    /// </summary>
    private int CountActive(EntityUid station)
    {
        var count = 0;
        var query = EntityQueryEnumerator<StationVisitorTraitorComponent, StationVisitorComponent>();
        while (query.MoveNext(out var uid, out _, out var visitor))
        {
            if (visitor.Station == station && !visitor.Leaving && !_mobState.IsDead(uid))
                count++;
        }

        return count;
    }

    private void Reveal(Entity<StationVisitorTraitorComponent, StationVisitorComponent> ent)
    {
        if (!_proto.TryIndex(ent.Comp1.Role, out var role))
        {
            RemComp<StationVisitorTraitorComponent>(ent);
            return;
        }

        // An infected one does not know about it and stays a guest to the end.
        if (role.Infected)
        {
            StartSickness(ent, role);
            return;
        }

        // The order matters: the visitor's systems must end their business before they stop looking at it.
        _visitors.DropMask((ent.Owner, ent.Comp2));
        ent.Comp1.Revealed = true;
        ent.Comp1.HasGoal = role.SetsPortal || role.Changeling || role.Sabotages;
        Log.Info($"visitor {ToPrettyString(ent)} revealed itself as {role.ID}");
        _debug.LogAction(ent, "traitor-reveal", extra: $"role={role.ID} goal={ent.Comp1.HasGoal}");
        if (role.Changeling)
        {
            BecomeChangeling(ent);
            Hide((ent.Owner, ent.Comp1, Comp<StationVisitorChangelingComponent>(ent)), TimeSpan.Zero);
            return;
        }

        if (role.Sabotages)
        {
            BecomeSaboteur((ent.Owner, ent.Comp1));
            return;
        }

        if (!role.SetsPortal)
            Expose((ent.Owner, ent.Comp1));
    }

    /// <summary>
    /// Shows the weapon and the real side of a traitor.
    /// </summary>
    private void Expose(Entity<StationVisitorTraitorComponent> ent)
    {
        if (ent.Comp.Exposed || !_proto.TryIndex(ent.Comp.Role, out var role))
            return;

        ent.Comp.Exposed = true;
        EnsureComp<NpcFactionMemberComponent>(ent);
        _factions.ClearFactions(ent.Owner, dirty: false);
        _factions.AddFactions(ent.Owner, role.Factions);

        foreach (var item in role.Stored)
        {
            var spawned = SpawnNextToOrDrop(item, ent);
            if (!_inventory.TryStore(ent, spawned))
                QueueDel(spawned);
        }

        foreach (var item in role.Held)
        {
            _inventory.TryHold(ent, SpawnNextToOrDrop(item, ent));
        }

        // Counts as an enemy seen, so a changeling does not calm down before the fight starts.
        if (TryComp<StationVisitorChangelingComponent>(ent, out var ling))
        {
            StopHiding((ent.Owner, ent.Comp, ling));
            ling.LastEnemy = _timing.CurTime;
            _visitors.EndPlan(ent);
        }

        _debug.LogAction(ent, "traitor-expose", extra: $"role={role.ID}");
    }
}

using System.Linq;
using Content.Server._Citadel.NPC;
using Content.Server.Radio.EntitySystems;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Access.Components;
using Content.Shared.Cuffs.Components;
using Content.Shared.Examine;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.PDA;
using Content.Shared.Radio.Components;
using Content.Shared.Security.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Visitors under arrest. The crew puts a prison uniform and a prisoner card on them and locks them up, and the card counts
/// the term. Everything a prisoner does on its own stays inside the walls until there is a way out.
/// </summary>
public sealed partial class StationVisitorPrisonSystem : EntitySystem
{
    private const float ShoutRange = 9f;
    private const float GuardRange = 7f;
    private static readonly TimeSpan CheckTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StripPatience = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan SlipTime = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan GuardedTime = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan CallAgain = TimeSpan.FromSeconds(50);

    // What nobody does behind bars. The rest goes on, but only with what is inside.
    private static readonly HashSet<VisitorDrive> Forbidden =
    [
        VisitorDrive.Disembark, VisitorDrive.Treatment, VisitorDrive.Arrival, VisitorDrive.Escort, VisitorDrive.Desk,
        VisitorDrive.Errand, VisitorDrive.Visit, VisitorDrive.Clothes, VisitorDrive.HomeLife, VisitorDrive.Room,
        VisitorDrive.Wander, VisitorDrive.StepAside, VisitorDrive.Flee,
    ];

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly LodgerMonitorSystem _lodgers = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly PrisonMonitorSystem _monitors = default!;
    [Dependency] private readonly RadioSystem _radio = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorDriveSystem _drives = default!;
    [Dependency] private readonly StationVisitorOrderSystem _orders = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly StationVisitorSocialSystem _social = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly StationVisitorTraitorSystem _traitors = default!;

    private readonly HashSet<EntityUid> _cuffed = new();
    private TimeSpan _nextCheck;

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + CheckTime;
        NoteCuffs();
        var all = new List<Entity<PrisonerComponent, StationVisitorComponent>>();
        var query = EntityQueryEnumerator<PrisonerComponent, StationVisitorComponent>();
        while (query.MoveNext(out var uid, out var prisoner, out var visitor))
        {
            if (!_mobState.IsDead(uid))
                all.Add((uid, prisoner, visitor));
        }

        foreach (var ent in all)
        {
            Watch(ent);
        }
    }

    public bool IsPrisoner(EntityUid uid)
    {
        return HasComp<PrisonerComponent>(uid);
    }

    public bool IsCuffed(EntityUid uid)
    {
        return TryComp<CuffableComponent>(uid, out var cuffs) && cuffs.CuffedHandCount > 0;
    }

    /// <summary>
    /// In handcuffs or locked up. Such a visitor neither flies home nor disappears.
    /// </summary>
    public bool IsDetained(EntityUid uid)
    {
        return IsPrisoner(uid) || IsCuffed(uid);
    }

    /// <summary>
    /// Keeps to the walls of the cell or of the permanent brig.
    /// </summary>
    public bool IsConfined(EntityUid uid)
    {
        return TryComp<PrisonerComponent>(uid, out var prisoner) && !prisoner.Fugitive;
    }

    public bool MayDo(EntityUid uid, VisitorDrive drive)
    {
        return !IsConfined(uid) || !Forbidden.Contains(drive);
    }

    /// <summary>
    /// True when the visitor is free to use the thing, or when it is locked up together with it.
    /// </summary>
    public bool Allows(EntityUid uid, EntityUid thing)
    {
        return Allows(uid, Transform(thing).Coordinates, Transform(thing).Anchored);
    }

    /// <param name="near">A machine in the wall is used from inside.</param>
    public bool Allows(EntityUid uid, EntityCoordinates place, bool near = true)
    {
        if (!TryComp<PrisonerComponent>(uid, out var prisoner) || prisoner.Fugitive)
            return true;

        return _monitors.TryGetZone(prisoner.Monitor, out var zone) && IsInside(zone, place, near);
    }

    public List<Entity<PrisonerComponent>> Prisoners(EntityUid monitor)
    {
        var list = new List<Entity<PrisonerComponent>>();
        var query = EntityQueryEnumerator<PrisonerComponent>();
        while (query.MoveNext(out var uid, out var prisoner))
        {
            if (prisoner.Monitor == monitor)
                list.Add((uid, prisoner));
        }

        return list;
    }

    /// <summary>
    /// Everybody inside with a prison uniform and a prisoner card is a prisoner of that place.
    /// </summary>
    public void TakeIn(Dictionary<EntityUid, PrisonZone> zones)
    {
        if (zones.Count == 0)
            return;

        var found = new List<(Entity<StationVisitorComponent> Visitor, EntityUid Monitor, bool Perma)>();
        var query = EntityQueryEnumerator<StationVisitorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var visitor, out var xform))
        {
            if (_mobState.IsDead(uid))
                continue;

            var known = CompOrNull<PrisonerComponent>(uid);
            if (known is { Fugitive: false } && zones.TryGetValue(known.Monitor, out var own) && IsInside(own, xform.Coordinates, false))
                continue;

            // A single cell inside the permanent brig keeps its own people.
            var place = zones
                .Where(pair => IsInside(pair.Value, xform.Coordinates, false))
                .OrderBy(pair => pair.Value.Perma)
                .FirstOrNull();
            if (place is { } home && (known != null || HasUniform(uid) && TryGetCard(uid, out _)))
                found.Add(((uid, visitor), home.Key, home.Value.Perma));
        }

        foreach (var (visitor, monitor, perma) in found)
        {
            Jail(visitor, monitor, perma);
        }
    }

    private void Jail(Entity<StationVisitorComponent> ent, EntityUid monitor, bool perma)
    {
        var fresh = !HasComp<PrisonerComponent>(ent);
        var prisoner = EnsureComp<PrisonerComponent>(ent);
        var caught = prisoner.Fugitive;
        prisoner.Monitor = monitor;
        prisoner.Perma = perma;
        prisoner.Fugitive = false;
        prisoner.OutsideSince = null;
        prisoner.StrippedSince = null;
        prisoner.LostRoomSince = null;
        prisoner.ServedAt = null;
        prisoner.Opened.Clear();
        prisoner.NextEscape = _timing.CurTime + TimeSpan.FromSeconds(caught ? 60 : 5);
        _debug.LogAction(ent, "prison-in", monitor, $"perma={perma} fresh={fresh} caught={caught}");
        if (!fresh && !caught)
            return;

        if (fresh)
            prisoner.Since = _timing.CurTime;
        prisoner.NextLife = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(5f, 20f));
        prisoner.NextGrief = _timing.CurTime + TimeSpan.FromMinutes(3);

        // Whatever it was busy with as a guest is over.
        _visitors.CallBack(ent);
        _orders.Cancel(ent);
        _social.EndCompany(ent);
        _lodgers.HandleVisitorDeath(ent);
        _visitors.EndPlan(ent);
        _persona.Feel(ent, "jailed", -20, 15f);
        _speech.SayLater(ent, caught ? "jail-caught" : perma ? "jail-perma" : "jail-cell", _random.NextFloat(1f, 4f), urgent: true);
    }

    private void Watch(Entity<PrisonerComponent, StationVisitorComponent> ent)
    {
        var (uid, prisoner, visitor) = ent;
        var now = _timing.CurTime;
        if (!_monitors.TryGetZone(prisoner.Monitor, out var zone))
        {
            // The screen may only be relinked, so the walls do not vanish at once.
            prisoner.LostRoomSince ??= now;
            if (!prisoner.Fugitive && now - prisoner.LostRoomSince > TimeSpan.FromMinutes(1))
                Free(ent, false);
            return;
        }

        prisoner.LostRoomSince = null;
        if (prisoner.Fugitive)
            return;

        if (!IsInside(zone, Transform(uid).Coordinates, false))
        {
            WatchOutside(ent);
            return;
        }

        prisoner.OutsideSince = null;
        var card = TryGetCard(uid, out var found) ? found : (EntityUid?) null;
        if (card == null && !HasUniform(uid))
        {
            // Taken off for a wash, or the crew has changed its mind.
            prisoner.StrippedSince ??= now;
            if (now - prisoner.StrippedSince > StripPatience)
            {
                Free(ent, false);
                return;
            }
        }
        else
        {
            prisoner.StrippedSince = null;
        }

        if (!IsServed(prisoner, card))
            prisoner.ServedAt = null;
        else if (prisoner.ServedAt == null)
        {
            prisoner.ServedAt = now;
            prisoner.NextCall = now + TimeSpan.FromSeconds(6);
            prisoner.NextEscape = now + TimeSpan.FromSeconds(3);
            _speech.Answer(uid, "jail-served");
            _debug.LogAction(uid, "prison-served");
        }

        if (now >= prisoner.NextGrief)
            Grieve(ent, zone);

        if (zone.Hazard || zone.Breach && prisoner.Perma)
            _speech.Urgent(uid, zone.Hazard ? "jail-hazard" : "jail-breach");
        else if (prisoner.ServedAt != null && now >= prisoner.NextCall && prisoner.Escape != PrisonEscape.Push)
            CallGuard(ent);
    }

    /// <summary>
    /// Led by somebody, a prisoner goes along. Left alone outside, it is gone.
    /// </summary>
    private void WatchOutside(Entity<PrisonerComponent, StationVisitorComponent> ent)
    {
        var (uid, prisoner, visitor) = ent;
        if (prisoner.ServedAt != null || !HasUniform(uid) && !TryGetCard(uid, out _))
        {
            Free(ent, prisoner.ServedAt != null);
            return;
        }

        if (visitor.FollowTarget != null || IsCuffed(uid) || TryComp<PullableComponent>(uid, out var pull) && pull.BeingPulled)
        {
            prisoner.OutsideSince = null;
            return;
        }

        prisoner.OutsideSince ??= _timing.CurTime;
        if (_timing.CurTime - prisoner.OutsideSince > (IsGuarded(uid) ? GuardedTime : SlipTime))
            BreakOut(ent);
    }

    /// <summary>
    /// Out without leave. From now on the visitor only looks for a way off the station.
    /// </summary>
    private void BreakOut(Entity<PrisonerComponent, StationVisitorComponent> ent)
    {
        var (uid, prisoner, visitor) = ent;
        _debug.LogAction(uid, "prison-break", prisoner.Monitor, $"perma={prisoner.Perma}");
        _monitors.Alarm(prisoner.Monitor, Loc.GetString(prisoner.Perma ? "prison-alarm-escape-perma" : "prison-alarm-escape-cell", ("name", Name(uid))));
        EndEscape(uid, prisoner);

        // An agent has its own business on the station and does not run home.
        if (_traitors.IsLost(uid))
        {
            RemComp<PrisonerComponent>(uid);
            _visitors.EndPlan(uid);
            return;
        }

        prisoner.Fugitive = true;
        prisoner.OutsideSince = null;
        prisoner.NextEscape = TimeSpan.Zero;
        _visitors.RunAway((uid, visitor));
        _speech.SayLater(uid, "jail-run", _random.NextFloat(0.5f, 2f), urgent: true);
    }

    private void Free(Entity<PrisonerComponent, StationVisitorComponent> ent, bool served)
    {
        var (uid, prisoner, visitor) = ent;
        _debug.LogAction(uid, "prison-out", prisoner.Monitor, $"served={served}");
        EndEscape(uid, prisoner);
        RemComp<PrisonerComponent>(uid);
        _visitors.EndPlan(uid);
        _drives.Unblock(uid, VisitorDrive.Wander);

        // The time behind bars does not count as a visit.
        visitor.ArrivedAt = _timing.CurTime;
        if (!served)
            return;

        _persona.Feel(uid, "freed", 15, 10f);
        _speech.Answer(uid, "jail-freed");
        if (visitor.Completed || _persona.Level(uid) == VisitorMood.Bad)
            _visitors.EndStay((uid, visitor));
    }

    /// <summary>
    /// What spoils the mood behind bars. An unhappy permanent brig earns less.
    /// </summary>
    private void Grieve(Entity<PrisonerComponent, StationVisitorComponent> ent, PrisonZone zone)
    {
        var (uid, prisoner, _) = ent;
        prisoner.NextGrief = _timing.CurTime + TimeSpan.FromMinutes(3);
        if (Prisoners(prisoner.Monitor).Count > zone.Beds)
            _persona.Feel(uid, "crowded", -15, 5f);
        if (_lodgers.IsHungry(uid))
            _persona.Feel(uid, "jail-hungry", -20, 5f);
        if (prisoner.ServedAt is { } served && _timing.CurTime - served > TimeSpan.FromMinutes(2))
            _persona.Feel(uid, "overdue", -30, 10f);
    }

    /// <summary>
    /// The term is over and nobody opens. A headset reaches the guards, otherwise everybody in sight hears about it.
    /// </summary>
    private void CallGuard(Entity<PrisonerComponent, StationVisitorComponent> ent)
    {
        var (uid, prisoner, _) = ent;
        var now = _timing.CurTime;
        prisoner.NextCall = now + TimeSpan.FromSeconds(_random.NextFloat(4f, 8f));
        if (TryComp<WearingHeadsetComponent>(uid, out var worn)
            && TryComp<EncryptionKeyHolderComponent>(worn.Headset, out var keys)
            && keys.Channels.Count > 0)
        {
            var channel = keys.Channels.Contains("Security") ? "Security" : keys.Channels.Contains("Common") ? "Common" : keys.Channels.First();
            var text = Loc.GetString($"prison-radio-{_random.Next(1, 4)}", ("name", Name(uid)));
            _radio.SendRadioMessage(uid, text, channel, worn.Headset);
            _speech.AnswerText(uid, text);
            prisoner.NextCall = now + TimeSpan.FromMinutes(1.5);
            return;
        }

        var query = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (query.MoveNext(out var other, out _, out var xform))
        {
            if (!_mobState.IsAlive(other)
                || xform.MapID != Transform(uid).MapID
                || prisoner.Called.TryGetValue(other, out var last) && now - last < CallAgain
                || !_examine.InRangeUnOccluded(uid, other, ShoutRange))
                continue;

            prisoner.Called[other] = now;
            _speech.Answer(uid, "jail-release", other);
            return;
        }

        if (!prisoner.Called.TryGetValue(uid, out var alone) || now - alone >= CallAgain)
        {
            prisoner.Called[uid] = now;
            _speech.Answer(uid, "jail-anyone");
        }
    }

    /// <summary>
    /// The first moment in handcuffs: a fight or a chat ends, and the visitor says what it thinks of that.
    /// </summary>
    private void NoteCuffs()
    {
        _cuffed.RemoveWhere(uid => TerminatingOrDeleted(uid) || !IsCuffed(uid));
        var found = new List<EntityUid>();
        var query = EntityQueryEnumerator<StationVisitorComponent, CuffableComponent>();
        while (query.MoveNext(out var uid, out _, out var cuffs))
        {
            if (cuffs.CuffedHandCount > 0 && !_cuffed.Contains(uid))
                found.Add(uid);
        }

        foreach (var uid in found)
        {
            _cuffed.Add(uid);
            _debug.LogAction(uid, "prison-cuffed");
            if (_mobState.IsIncapacitated(uid) || _traitors.IsRevealed(uid))
                continue;

            _orders.Cancel(uid);
            _social.EndCompany(uid);
            if (IsPrisoner(uid))
                continue;

            _persona.Feel(uid, "arrested", -15, 10f);
            _speech.SayLater(uid, "arrested", _random.NextFloat(0.5f, 2f), urgent: true);
        }
    }

    public bool WantsCustody(EntityUid uid)
    {
        return IsCuffed(uid);
    }

    /// <summary>
    /// Stands still until the cuffs come off.
    /// </summary>
    public VisitorStep CustodyStep(EntityUid uid)
    {
        return IsCuffed(uid) ? VisitorStep.Running : VisitorStep.Done;
    }

    public string TermText(Entity<PrisonerComponent> ent)
    {
        var prisoner = ent.Comp;
        if (prisoner.Fugitive)
            return Loc.GetString("prison-monitor-fugitive");
        if (prisoner.Perma)
            return Loc.GetString("prison-monitor-life");
        if (prisoner.ServedAt != null)
            return Loc.GetString("prison-monitor-served");
        if (!TryGetCard(ent, out var card) || !TryComp<ExpireIdCardComponent>(card, out var term) || term.Permanent || term.ExpireTime == TimeSpan.Zero)
            return Loc.GetString("prison-monitor-no-term");

        var left = term.ExpireTime - _timing.CurTime;
        return Loc.GetString("prison-monitor-left", ("time", (left > TimeSpan.Zero ? left : TimeSpan.Zero).ToString(@"hh\:mm\:ss")));
    }

    public string CrimeText(EntityUid uid)
    {
        return TryGetCard(uid, out var card) ? CompOrNull<GenpopIdCardComponent>(card)?.Crime ?? string.Empty : string.Empty;
    }

    /// <summary>
    /// A card that was never given a term expires the moment it appears, and that is no release.
    /// </summary>
    private bool IsServed(PrisonerComponent prisoner, EntityUid? card)
    {
        return !prisoner.Perma
            && TryComp<ExpireIdCardComponent>(card, out var term)
            && term is { Expired: true, Permanent: false }
            && term.ExpireTime > TimeSpan.Zero;
    }

    private bool HasUniform(EntityUid uid)
    {
        return _inventory.TryGetSlotEntity(uid, "jumpsuit", out var suit)
            && MetaData(suit.Value).EntityPrototype?.ID.Contains("Prisoner", StringComparison.Ordinal) == true;
    }

    private bool TryGetCard(EntityUid uid, out EntityUid card)
    {
        card = default;
        if (!_inventory.TryGetSlotEntity(uid, "id", out var worn))
            return false;

        card = TryComp<PdaComponent>(worn, out var pda) && pda.ContainedId is { } inner ? inner : worn.Value;
        return HasComp<GenpopIdCardComponent>(card);
    }

    private bool IsGuarded(EntityUid uid)
    {
        var query = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (query.MoveNext(out var other, out _, out var xform))
        {
            if (xform.MapID == Transform(uid).MapID && _mobState.IsAlive(other) && _examine.InRangeUnOccluded(uid, other, GuardRange))
                return true;
        }

        return false;
    }

    private bool IsInside(PrisonZone zone, EntityCoordinates place, bool near)
    {
        if (_transform.GetGrid(place) != zone.Grid || !TryComp<MapGridComponent>(zone.Grid, out var grid))
            return false;

        var tile = _maps.TileIndicesFor(zone.Grid, grid, place);
        return zone.Tiles.Contains(tile)
            || near && (zone.Tiles.Contains(tile + new Vector2i(1, 0))
                || zone.Tiles.Contains(tile + new Vector2i(-1, 0))
                || zone.Tiles.Contains(tile + new Vector2i(0, 1))
                || zone.Tiles.Contains(tile + new Vector2i(0, -1)));
    }
}

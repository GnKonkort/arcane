using Content.Server.AlertLevel;
using Content.Server.Power.Components;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Access.Systems;
using Content.Shared.Atmos.Components;
using Content.Shared.Audio.Jukebox;
using Content.Shared.Bed.Sleep;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.CombatMode;
using Content.Shared.Damage.Components;
using Content.Shared.Drunk;
using Content.Shared.Examine;
using Content.Shared.Fluids.Components;
using Content.Shared.Humanoid;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Station;
using Content.Shared.StatusEffectNew;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Player;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// What a visitor could talk about now, the most specific and most important subject first.
/// This runs only when a line is due, never every tick.
/// </summary>
public sealed partial class StationVisitorSpeechSystem
{
    private const float ListenRange = 7f;
    private const float PlaceRange = 9f;
    private const float PowerRange = 5f;
    private const float BloodRange = 3f;
    private const int OutageDevices = 3;
    private const int NoticeableDamage = 20;
    private const int VisibleDamage = 40;
    private const int DislikedOpinion = -20;
    private const int FriendMeetings = 3;
    private static readonly TimeSpan FightMemory = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MovedInTime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// No conversation starts and an intimate scene ends when one of these applies.
    /// </summary>
    private static readonly HashSet<string> DangerContexts = ["fire", "air", "fight", "beast", "threat", "dead", "critical", "alert-red"];

    /// <summary>
    /// Lines of these subjects are said to the listener, so the speaker turns around.
    /// </summary>
    private static readonly HashSet<string> ListenerContexts =
    [
        "medic", "janitor", "stranger", "known", "friend", "disliked", "kin", "species", "guest", "visit",
        "crew-medical", "crew-security", "crew-engineering", "crew-science", "crew-cargo", "crew-service", "crew-command",
    ];

    // The listener's department decides which of these the visitor brings up.
    private static readonly (string Department, string Context)[] CrewContexts =
    [
        ("Command", "crew-command"),
        ("Security", "crew-security"),
        ("Medical", "crew-medical"),
        ("Engineering", "crew-engineering"),
        ("Science", "crew-science"),
        ("Cargo", "crew-cargo"),
        ("Civilian", "crew-service"),
    ];

    [Dependency] private readonly AlertLevelSystem _alerts = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly LodgerMonitorSystem _lodgers = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly SharedGunSystem _guns = default!;
    [Dependency] private readonly SharedIdCardSystem _idCard = default!;
    [Dependency] private readonly SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly StationVisitorBeaconSystem _beacons = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;
    [Dependency] private readonly StationVisitorOrderSystem _orders = default!;

    private List<string> ListContexts(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, EntityUid? listener)
    {
        var list = new List<string>();
        AddDanger(uid, visitor, list);
        if (visitor.Leaving)
        {
            list.Add("leaving");
            return list;
        }

        if (social.Hostile || _drives.IsEscaping(uid))
            return list;

        AddSurroundings(uid, visitor, listener, list);
        if (_prison.IsPrisoner(uid))
        {
            list.Add("jail");
            list.Add(General);
            return list;
        }

        AddBusiness(uid, visitor, list);
        AddHome(uid, visitor, list);
        AddPlace(uid, list);
        if (listener is { } other)
            AddListener(uid, social, other, list);
        list.Add(General);
        return list;
    }

    private void AddDanger(EntityUid uid, StationVisitorComponent visitor, List<string> list)
    {
        var fire = TryComp<FlammableComponent>(uid, out var self) && self.OnFire;
        var fight = false;
        var dead = false;
        var critical = false;
        foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(Transform(uid).Coordinates, ListenRange))
        {
            if (mob.Owner == uid || !_examine.InRangeUnOccluded(uid, mob.Owner, ListenRange))
                continue;

            fire |= TryComp<FlammableComponent>(mob, out var burning) && burning.OnFire;
            if (mob.Comp.CurrentState == MobState.Alive)
            {
                fight |= IsFighting(mob);
                continue;
            }

            // A dead mouse is no reason to call a medic.
            if (!HasComp<HumanoidAppearanceComponent>(mob))
                continue;

            dead |= mob.Comp.CurrentState == MobState.Dead;
            critical |= mob.Comp.CurrentState == MobState.Critical;
        }

        if (fire)
            list.Add("fire");
        if (_mind.HasBadAir(uid))
            list.Add("air");
        if (fight)
            list.Add("fight");
        if (critical)
            list.Add("critical");
        if (dead)
            list.Add("dead");
        if (Alert(uid, visitor) is "red" or "gamma" or "delta" or "epsilon")
            list.Add("alert-red");
    }

    private void AddSurroundings(EntityUid uid, StationVisitorComponent visitor, EntityUid? listener, List<string> list)
    {
        if (IsHurt(uid, NoticeableDamage))
        {
            if (listener is { } other && Department(other) == "crew-medical")
                list.Add("medic");
            list.Add("wounded");
        }

        foreach (var mob in _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(Transform(uid).Coordinates, ListenRange))
        {
            if (mob.Owner == uid || !_mobState.IsAlive(mob) || !IsHurt(mob, VisibleDamage) || !_examine.InRangeUnOccluded(uid, mob.Owner, ListenRange))
                continue;

            list.Add("injured");
            break;
        }

        if (SeesBlood(uid))
            list.Add("blood");
        if (Alert(uid, visitor) is not ("" or "green" or "red" or "gamma" or "delta" or "epsilon"))
            list.Add("alert");
        if (IsPowerOut(uid))
            list.Add("power");
    }

    private void AddBusiness(EntityUid uid, StationVisitorComponent visitor, List<string> list)
    {
        var drive = CompOrNull<StationVisitorDriveComponent>(uid)?.Current ?? VisitorDrive.None;
        TryComp<StationVisitorNeedsComponent>(uid, out var needs);
        if (drive == VisitorDrive.Meal && needs?.BoughtItem != null)
            list.Add("eating");
        if (_orders.HasOpen(uid, true))
            list.Add("wait-drink");
        if (_orders.HasOpen(uid, false))
            list.Add("wait-dish");
        if (_status.HasStatusEffect(uid, SharedDrunkSystem.Drunk))
            list.Add("drunk");
        if (_needs.WantsFood(uid))
            list.Add("hungry");
        if (_needs.WantsDrink(uid))
            list.Add("thirsty");
        if (drive == VisitorDrive.Rest)
            list.Add(_needs.IsResting(uid) ? "rest" : "tired");
        if (drive == VisitorDrive.Reading)
            list.Add("reading");
        if (drive == VisitorDrive.Errand)
            list.Add("need");
    }

    private void AddHome(EntityUid uid, StationVisitorComponent visitor, List<string> list)
    {
        if (_lodgers.RoomCompany(uid) is { } host)
            list.Add(host ? "guest" : "visit");

        if (!TryComp<LodgerComponent>(uid, out var lodger))
        {
            if (!visitor.Completed && !_orders.HasOpen(uid))
                list.Add("need");
            return;
        }

        if (_timing.CurTime - lodger.MovedIn < MovedInTime)
            list.Add("moved-in");
        if (_lodgers.IsHome(uid))
            list.Add("room");
        if (lodger.Tasks.Count > 0)
            list.Add("task");
    }

    private void AddPlace(EntityUid uid, List<string> list)
    {
        foreach (var jukebox in _lookup.GetEntitiesInRange<JukeboxComponent>(Transform(uid).Coordinates, PlaceRange))
        {
            if (!jukebox.Comp.Active || !jukebox.Comp.Playing)
                continue;

            list.Add("music");
            break;
        }

        var place = _lodgers.IsHome(uid)
            ? null
            : _beacons.PlaceAt(uid, PlaceRange) switch
            {
                StationVisitorBeaconPurpose.Bar => "bar",
                StationVisitorBeaconPurpose.Cafeteria => "cafeteria",
                StationVisitorBeaconPurpose.Library => "library",
                StationVisitorBeaconPurpose.Dorm => "dorm",
                StationVisitorBeaconPurpose.Medical => "medical",
                StationVisitorBeaconPurpose.Corridor => "corridor",
                _ => null,
            };
        if (place != null)
            list.Add(place);

        if (CompOrNull<StationVisitorDriveComponent>(uid)?.Current == VisitorDrive.Wander
            || TryComp<LodgerComponent>(uid, out var lodger) && lodger.AwayUntil > _timing.CurTime)
            list.Add("walk");
    }

    private void AddListener(EntityUid uid, StationVisitorSocialComponent social, EntityUid listener, List<string> list)
    {
        var opinion = _social.Opinion(uid, listener);
        var met = Speech(uid).Met.GetValueOrDefault(listener);
        if (social.Contacts.Contains(Name(listener)) || opinion >= StationVisitorReputation.Friend || met >= FriendMeetings)
            list.Add("friend");
        else if (opinion <= DislikedOpinion)
            list.Add("disliked");

        if (IsJanitor(listener))
            list.Add("janitor");
        else if (Department(listener) is { } crew)
            list.Add(crew);

        if (TryComp<HumanoidAppearanceComponent>(uid, out var own)
            && TryComp<HumanoidAppearanceComponent>(listener, out var other)
            && (own.Species != "Human" || other.Species != "Human"))
            list.Add(own.Species == other.Species ? "kin" : "species");

        if (!list.Contains("friend") && !list.Contains("disliked"))
            list.Add(opinion != null || met > 0 ? "known" : "stranger");
    }

    /// <summary>
    /// The nearest person who can hear a remark. A player comes before another visitor.
    /// </summary>
    private bool TryFindListener(EntityUid uid, out EntityUid listener)
    {
        listener = default;
        var xform = Transform(uid);
        var best = float.MaxValue;
        foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(xform.Coordinates, ListenRange))
        {
            var player = HasComp<ActorComponent>(mob);
            if (mob.Owner == uid
                || mob.Comp.CurrentState != MobState.Alive
                || !player && !HasComp<StationVisitorComponent>(mob)
                || HasComp<SleepingComponent>(mob)
                || !xform.Coordinates.TryDistance(EntityManager, Transform(mob).Coordinates, out var distance))
                continue;

            if (!player)
                distance += ListenRange;
            if (distance >= best || !_examine.InRangeUnOccluded(uid, mob.Owner, ListenRange))
                continue;

            best = distance;
            listener = mob;
        }

        return listener.IsValid();
    }

    /// <summary>
    /// The one has fired a gun within the last seconds.
    /// </summary>
    public bool IsShooting(EntityUid uid)
    {
        return _combat.IsInCombatMode(uid)
            && _guns.TryGetGun(uid, out var gun)
            && gun.Comp.NextFire > _timing.CurTime - FightMemory
            && gun.Comp.NextFire > TimeSpan.Zero;
    }

    public bool IsFighting(EntityUid uid)
    {
        if (!_combat.IsInCombatMode(uid))
            return false;

        var since = _timing.CurTime - FightMemory;
        return _melee.TryGetWeapon(uid, out _, out var melee) && melee.NextAttack > since && melee.NextAttack > TimeSpan.Zero
            || _guns.TryGetGun(uid, out var gun) && gun.Comp.NextFire > since && gun.Comp.NextFire > TimeSpan.Zero;
    }

    private bool IsHurt(EntityUid uid, int amount)
    {
        return TryComp<DamageableComponent>(uid, out var damage) && damage.TotalDamage > amount;
    }

    private bool SeesBlood(EntityUid uid)
    {
        foreach (var puddle in _lookup.GetEntitiesInRange<PuddleComponent>(Transform(uid).Coordinates, BloodRange))
        {
            if (!_solutions.TryGetSolution(puddle.Owner, puddle.Comp.SolutionName, out _, out var solution))
                continue;

            foreach (var (reagent, _) in solution.Contents)
            {
                if (_proto.TryIndex<ReagentPrototype>(reagent.Prototype, out var proto)
                    && proto.Group == "Biological"
                    && proto.ID.Contains("Blood", StringComparison.Ordinal))
                    return true;
            }
        }

        return false;
    }

    private bool IsPowerOut(EntityUid uid)
    {
        var off = 0;
        var on = 0;
        foreach (var device in _lookup.GetEntitiesInRange<ApcPowerReceiverComponent>(Transform(uid).Coordinates, PowerRange))
        {
            if (!device.Comp.NeedsPower || device.Comp.PowerDisabled)
                continue;

            if (device.Comp.Powered)
                on++;
            else
                off++;
        }

        return off >= OutageDevices && off > on;
    }

    private string Alert(EntityUid uid, StationVisitorComponent visitor)
    {
        return (visitor.Station ?? _stations.GetOwningStation(uid)) is { } station && TryComp<AlertLevelComponent>(station, out var alert)
            ? _alerts.GetLevel(station, alert)
            : string.Empty;
    }

    private string? Department(EntityUid uid)
    {
        if (!HasComp<ActorComponent>(uid) || !_idCard.TryFindIdCard(uid, out var card))
            return null;

        var departments = new List<string>();
        foreach (var department in card.Comp.JobDepartments)
            departments.Add(department);

        foreach (var (department, context) in CrewContexts)
        {
            if (departments.Contains(department))
                return context;
        }

        return null;
    }

    private bool IsJanitor(EntityUid uid)
    {
        return HasComp<ActorComponent>(uid) && _idCard.TryFindIdCard(uid, out var card) && card.Comp.JobPrototype == "Janitor";
    }
}

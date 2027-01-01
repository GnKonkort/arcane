using System.Linq;
using Content.Server.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Damage.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Requests of lodgers. Each one follows from a state: an empty stomach, a wound, a missing limb, a dark room, boredom.
/// It is done when the state is gone. The crew is paid when it helped, and nobody is paid when the lodger helped itself.
/// </summary>
public sealed partial class LodgerMonitorSystem
{
    private const int MaxTasks = 5;
    private const int WoundAmount = 15;
    private const int HealedAmount = 5;
    private const float TripChance = 0.35f;
    private static readonly TimeSpan TripAfter = TimeSpan.FromMinutes(20);
    private static readonly TimeSpan GloomLimit = TimeSpan.FromMinutes(7);
    private static readonly TimeSpan RentTime = TimeSpan.FromMinutes(10);
    private static readonly ProtoId<CargoAccountPrototype> RentAccount = "Cargo";

    [Dependency] private readonly CargoSystem _cargo = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;

    private void UpdateLodgers()
    {
        var all = new List<Entity<LodgerComponent, StationVisitorComponent>>();
        var query = EntityQueryEnumerator<LodgerComponent, StationVisitorComponent>();
        while (query.MoveNext(out var uid, out var lodger, out var visitor))
        {
            all.Add((uid, lodger, visitor));
        }

        foreach (var ent in all)
        {
            var (uid, lodger, visitor) = ent;
            if (visitor.Leaving || !TryComp<Content.Shared.Mobs.Components.MobStateComponent>(uid, out var state) || state.CurrentState == Content.Shared.Mobs.MobState.Dead)
            {
                Release(uid);
                continue;
            }

            UpdateTasks(ent);
            UpdateStay(ent);
            if (visitor.Leaving)
                continue;

            if (_timing.CurTime >= lodger.NextInvite)
            {
                lodger.NextInvite = _timing.CurTime + TimeSpan.FromMinutes(2);
                TryInvite(uid, lodger);
            }

            if (_timing.CurTime >= lodger.NextStore && _drives.IsFree(uid) && IsInRoom(uid, lodger.Monitor))
            {
                lodger.NextStore = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(20f, 50f));
                TryStore(uid, lodger.Monitor);
            }
        }
    }

    private void UpdateTasks(Entity<LodgerComponent, StationVisitorComponent> ent)
    {
        var (uid, lodger, visitor) = ent;
        foreach (var task in lodger.Tasks.ToArray())
        {
            if (IsStillNeeded(ent, task))
                continue;

            lodger.Tasks.Remove(task);

            // Nobody knows who fed it, so only what takes a helping hand is paid here. Food is paid on delivery.
            if (task.Key is not ("food" or "drink" or "fun" or "tool"))
                Reward(ent, task, task.Key is "heal" or "arm" or "leg" ? _social.RecentHelper(uid) : task.Key == "trip" ? visitor.FollowTarget : null);
        }

        if (!visitor.Completed)
            visitor.NeedKnown = true;

        foreach (var key in new[] { "heal", "arm", "leg", "food", "drink", "light", "clean", "seat", "decor", "fun", "trip", "tool" })
        {
            if (lodger.Tasks.Count + (visitor.Completed ? 0 : 1) >= MaxTasks)
                return;

            if (lodger.Tasks.Exists(task => task.Key == key) || lodger.TaskReady.TryGetValue(key, out var ready) && _timing.CurTime < ready)
                continue;

            if (CreateTask(ent, key) is { } created)
            {
                lodger.Tasks.Add(created);
                Log.Info($"lodger {ToPrettyString(uid)} asks for {key} {created.WantedPrototype}");
            }
        }
    }

    private LodgerTask? CreateTask(Entity<LodgerComponent, StationVisitorComponent> ent, string key)
    {
        var (uid, lodger, visitor) = ent;
        switch (key)
        {
            case "heal":
                return Damage(uid) > WoundAmount && !IsVisitTask(visitor, StationVisitorTask.Heal)
                    ? Simple(key, StationVisitorNeed.Medicine, StationVisitorTask.Heal)
                    : null;
            case "arm":
                return CountParts(uid, BodyPartType.Arm) < 2 && !IsVisitTask(visitor, StationVisitorTask.AttachArm)
                    ? Simple(key, StationVisitorNeed.Medicine, StationVisitorTask.AttachArm)
                    : null;
            case "leg":
                return TryComp<BodyComponent>(uid, out var body) && body.RequiredLegs > 0 && CountParts(uid, BodyPartType.Leg) < body.RequiredLegs
                    ? Simple(key, StationVisitorNeed.Medicine, StationVisitorTask.AttachArm)
                    : null;
            case "food":
                return _needs.WantsFood(uid) && !IsVisitTask(visitor, StationVisitorTask.Dish) ? Meal(uid, key, false) : null;
            case "drink":
                return _needs.WantsDrink(uid) && !IsVisitTask(visitor, StationVisitorTask.Drink) ? Meal(uid, key, true) : null;
            case "light" or "clean" or "seat" or "decor":
                return _timing.CurTime - lodger.MovedIn > TimeSpan.FromMinutes(1) && Lacks(lodger.Monitor, key) && !RoommateAsks(uid, lodger.Monitor, key)
                    ? Simple(key, StationVisitorNeed.Service, StationVisitorTask.FindItem)
                    : null;
            case "fun":
                // Bored people want something to do, happy ones already have it.
                Wait(lodger, key, 4f);
                if (_persona.Level(uid) == VisitorMood.Good || !_random.Prob(0.35f))
                    return null;

                var fun = Simple(key, StationVisitorNeed.Service, StationVisitorTask.FindItem);
                fun.FindKind = _random.Pick(Enum.GetValues<StationVisitorFindKind>());
                fun.Text = Loc.GetString($"lodger-task-fun-{fun.FindKind.ToString().ToLowerInvariant()}");
                return fun;
            case "trip":
                if (lodger.TripDecided || _timing.CurTime - lodger.MovedIn < TripAfter)
                    return null;

                lodger.TripDecided = true;
                return _random.Prob(TripChance) ? Simple(key, StationVisitorNeed.Transport, StationVisitorTask.Escort) : null;
            default:
                Wait(lodger, key, 8f);
                if (lodger.Tasks.Count > 0 || !_random.Prob(0.4f))
                    return null;

                var tool = Simple(key, StationVisitorNeed.Production, StationVisitorTask.Produce);
                if (!_proto.TryIndex<LodgerProductionListPrototype>("LodgerProductionTools", out var list) || list.Items.Count == 0)
                    return null;

                var picked = _random.Pick(list.Items);
                tool.WantedPrototype = picked;
                tool.WantedName = _proto.TryIndex(picked, out EntityPrototype? product) ? product.Name : picked;
                tool.Text = Loc.GetString("lodger-task-tool", ("item", tool.WantedName));
                return tool;
        }
    }

    private bool IsStillNeeded(Entity<LodgerComponent, StationVisitorComponent> ent, LodgerTask task)
    {
        var (uid, lodger, _) = ent;
        return task.Key switch
        {
            "heal" => Damage(uid) > HealedAmount,
            "arm" => CountParts(uid, BodyPartType.Arm) < 2,
            "leg" => TryComp<BodyComponent>(uid, out var body) && CountParts(uid, BodyPartType.Leg) < body.RequiredLegs,
            "food" => _needs.WantsFood(uid),
            "drink" => _needs.WantsDrink(uid),
            "light" or "clean" or "seat" or "decor" => Lacks(lodger.Monitor, task.Key),
            "trip" => Transform(uid).GridUid is not { } grid || !HasComp<TradeStationComponent>(grid),
            _ => true,
        };
    }

    /// <summary>
    /// Takes an item that one of the requests asks for. Meals are eaten at once.
    /// </summary>
    public bool TryHandIn(Entity<StationVisitorComponent> ent, EntityUid user, EntityUid used)
    {
        if (!TryComp<LodgerComponent>(ent, out var lodger))
            return false;

        var task = lodger.Tasks.Find(task => task.Key switch
        {
            "food" => _visitors.MatchesOrder(false, task.WantedPrototype, used),
            "drink" => _visitors.MatchesOrder(true, task.WantedPrototype, used),
            "fun" => _visitors.MatchesFind(task.FindKind, used),
            "tool" => MetaData(used).EntityPrototype?.ID == task.WantedPrototype,
            _ => false,
        });
        if (task == null || !_visitors.TryTakeItem(ent, user, used))
            return false;

        lodger.Tasks.Remove(task);
        Reward((ent.Owner, lodger, ent.Comp), task, user);
        return true;
    }

    private void Reward(Entity<LodgerComponent, StationVisitorComponent> ent, LodgerTask task, EntityUid? helper)
    {
        if (helper is { } user)
            _social.Thank((ent.Owner, ent.Comp2), user, StationVisitorReputation.Task, "task");
        Wait(ent.Comp1, task.Key, task.Key is "food" or "drink" ? 2f : 5f);
        _visitors.PayForTask((ent.Owner, ent.Comp2), task.Kind);
        _persona.Feel(ent, task.Key switch
        {
            "food" or "drink" => "fed",
            "heal" or "arm" or "leg" => "healed",
            _ => "helped",
        }, 20, 15f);
        Log.Info($"lodger {ToPrettyString(ent)} request {task.Key} done");
    }

    /// <summary>
    /// The dish or drink the lodger has asked for, so it orders the same thing when it gets to a monitor first.
    /// </summary>
    public bool TryGetWantedMeal(EntityUid uid, bool drink, out string item, out string name)
    {
        item = string.Empty;
        name = string.Empty;
        if (!TryComp<LodgerComponent>(uid, out var lodger)
            || lodger.Tasks.Find(task => task.Key == (drink ? "drink" : "food")) is not { WantedPrototype: { } wanted } task)
            return false;

        item = wanted;
        name = task.WantedName;
        return true;
    }

    /// <summary>
    /// Everything the lodger asks for now. The reason it came to the station goes first.
    /// </summary>
    public List<string> TaskTexts(EntityUid uid)
    {
        var lines = new List<string>();
        if (!TryComp<LodgerComponent>(uid, out var lodger) || !TryComp<StationVisitorComponent>(uid, out var visitor))
            return lines;

        if (!visitor.Completed)
            lines.Add(_visitors.NeedText((uid, visitor)));
        foreach (var task in lodger.Tasks)
        {
            lines.Add(task.Text);
        }

        return lines;
    }

    /// <summary>
    /// Rent, comfort, and the end of the stay. A lodger who feels bad for long moves out.
    /// </summary>
    private void UpdateStay(Entity<LodgerComponent, StationVisitorComponent> ent)
    {
        var (uid, lodger, visitor) = ent;
        var now = _timing.CurTime;
        var comfort = ComfortFor(lodger);
        if (now >= lodger.NextComfort && IsInRoom(uid, lodger.Monitor))
        {
            lodger.NextComfort = now + TimeSpan.FromMinutes(4);
            if (comfort >= CosyRoom)
                _persona.Feel(uid, "room-good", 15, 12f);
            else if (comfort < PoorRoom)
                _persona.Feel(uid, "room-bad", -15, 12f);
        }

        if (now >= lodger.NextRent)
        {
            lodger.NextRent = now + RentTime;
            PayRent(ent, comfort);
        }

        if (_persona.Gloom(uid) >= GloomLimit && now - lodger.MovedIn > GloomLimit)
        {
            _speech.Answer(uid, "moving-out-bad");
            Leave(ent, false);
        }
        else if (now >= lodger.StayUntil && visitor.Completed && _drives.IsFree(uid))
        {
            _speech.Answer(uid, "moving-out");
            Leave(ent, true);
        }
    }

    private void Leave(Entity<LodgerComponent, StationVisitorComponent> ent, bool happy)
    {
        Log.Info($"lodger {ToPrettyString(ent)} moves out, happy={happy}");
        _visitors.EndStay((ent.Owner, ent.Comp2));
        Release(ent);
    }

    private void PayRent(Entity<LodgerComponent, StationVisitorComponent> ent, int comfort)
    {
        var (uid, _, visitor) = ent;
        if (visitor.Station is not { } station || !TryComp<StationBankAccountComponent>(station, out var bank))
            return;

        var rent = StationVisitorEconomy.Rent(comfort, _persona.Mood(uid));
        _cargo.UpdateBankAccount((station, bank), rent, RentAccount);
        _visitors.GetRecord(station).TotalPaid += rent;
        if (_rooms.ContainsKey(ent.Comp1.Monitor))
            _rent[ent.Comp1.Monitor] = _rent.GetValueOrDefault(ent.Comp1.Monitor) + rent;
    }

    private LodgerTask Simple(string key, StationVisitorNeed kind, StationVisitorTask task)
    {
        var text = $"lodger-task-{key}";
        return new LodgerTask { Key = key, Kind = kind, Task = task, Text = Loc.HasString(text) ? Loc.GetString(text) : string.Empty };
    }

    private LodgerTask? Meal(EntityUid uid, string key, bool drink)
    {
        if (!_orders.TryPickFor(uid, drink, out var item, out var name))
            return null;

        var task = Simple(key, StationVisitorNeed.Service, drink ? StationVisitorTask.Drink : StationVisitorTask.Dish);
        task.WantedPrototype = item;
        task.WantedName = name;
        task.Text = Loc.GetString($"lodger-task-{key}", ("item", name));
        return task;
    }

    private void Wait(LodgerComponent lodger, string key, float minutes)
    {
        lodger.TaskReady[key] = _timing.CurTime + TimeSpan.FromMinutes(minutes * _random.NextFloat(0.8f, 1.4f));
    }

    private bool RoommateAsks(EntityUid uid, EntityUid monitor, string key)
    {
        var query = EntityQueryEnumerator<LodgerComponent>();
        while (query.MoveNext(out var other, out var lodger))
        {
            if (other != uid && lodger.Monitor == monitor && lodger.Tasks.Exists(task => task.Key == key))
                return true;
        }

        return false;
    }

    private static bool IsVisitTask(StationVisitorComponent visitor, StationVisitorTask task)
    {
        return !visitor.Completed && visitor.Task == task;
    }

    private float Damage(EntityUid uid)
    {
        return TryComp<DamageableComponent>(uid, out var damage) ? damage.TotalDamage.Float() : 0f;
    }

    private int CountParts(EntityUid uid, BodyPartType type)
    {
        return TryComp<BodyComponent>(uid, out var body) ? _body.GetBodyChildrenOfType(uid, type, body).Count() : 0;
    }
}

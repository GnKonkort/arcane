using System.Linq;
using Content.Server.Kitchen.Components;
using Content.Server.Kitchen.EntitySystems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Kitchen;
using Content.Shared.Kitchen.Components;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Temperature;
using Content.Shared.Temperature.Components;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Cooking: looks at the products and tools around, picks a dish that can be made of them, and does one piece of work after
/// another: cuts, rolls out, grinds, mixes, grills, and bakes. Every piece is chosen anew, so nothing breaks if somebody takes a product.
/// </summary>
public sealed partial class StationVisitorCraftSystem
{
    private const int MostTasks = 40;
    private const int MostBadDishes = 12;
    private const float GrillTime = 90f;
    private const float CutTime = 10f;
    private static readonly SoundSpecifier PourSound = new SoundPathSpecifier("/Audio/Effects/Fluids/slosh.ogg");

    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly MicrowaveSystem _microwaves = default!;
    [Dependency] private readonly OpenableSystem _openable = default!;
    [Dependency] private readonly RecipeManager _recipes = default!;
    [Dependency] private readonly SharedVerbSystem _verbs = default!;

    public bool WantsCook(EntityUid uid)
    {
        return TryComp<StationVisitorCraftComponent>(uid, out var craft)
            && (craft.Dish != null || _timing.CurTime >= craft.NextCook);
    }

    public bool FindCook(EntityUid uid)
    {
        if (!TryComp<StationVisitorCraftComponent>(uid, out var craft))
            return false;

        if (craft.Dish == null && !TryPlanDish(uid, craft))
        {
            // A hungry cook looks around more often.
            craft.NextCook = _needs.WantsFood(uid) ? Pause(uid, 1f, 2f) : Pause(uid, 3f, 6f);
            return false;
        }

        if (craft.Task == null && !TryNextTask(uid, craft) || craft.Task is not { } task)
            return false;

        if (Where(uid, task) is not { } goal)
            return true;

        if (TerminatingOrDeleted(goal))
            return false;

        _visitors.SetMoveTarget(uid, goal);
        return true;
    }

    public VisitorStep CookStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorCraftComponent>(uid, out var craft) || craft.Task is not { } task)
            return VisitorStep.Failed;

        return task.Kind switch
        {
            CookKind.Load => LoadStep(uid, craft, task),
            CookKind.Cut => CutStep(uid, craft, task),
            CookKind.Grill => GrillStep(uid, craft, task),
            CookKind.Grind => GrindStep(uid, craft, task),
            CookKind.Pour => PourStep(uid, craft, task),
            _ => BakeStep(uid, craft, task),
        };
    }

    public void StopCook(EntityUid uid, bool failed)
    {
        if (!TryComp<StationVisitorCraftComponent>(uid, out var craft))
            return;

        // Nobody else can use a microwave or a grinder full of somebody's forgotten products.
        if (craft.Oven is { } oven && TryComp<MicrowaveComponent>(oven, out var microwave) && !HasComp<ActiveMicrowaveComponent>(oven))
            _containers.EmptyContainer(microwave.Storage);
        if (craft.Grinder is { } grinder
            && !TerminatingOrDeleted(grinder)
            && !HasComp<ActiveReagentGrinderComponent>(grinder)
            && _containers.TryGetContainer(grinder, SharedReagentGrinder.InputContainerId, out var input))
            _containers.EmptyContainer(input);

        if (failed && craft.Dish is { } dish)
        {
            _debug.LogAction(uid, "visitor-cook-failed", craft.Oven, $"{dish} {craft.Task?.Kind}");
            craft.BadDishes.Add(craft.Recipe ?? dish);
        }

        ClearDish(uid, craft);
        if (failed)
            craft.NextCook = Pause(uid, 1f, 3f);
    }

    private void ClearDish(EntityUid uid, StationVisitorCraftComponent craft)
    {
        if (craft.Grill is { } grill)
            SetGrill(uid, grill, EntityHeaterSetting.Off);

        // A guest with a knife in the pocket is not what the security expects.
        foreach (var thing in craft.Borrowed)
        {
            if (!TerminatingOrDeleted(thing) && _inventory.IsWornOrCarried(uid, thing))
                LayDown(uid, thing);
        }

        craft.Borrowed.Clear();
        craft.Oven = null;
        craft.Recipe = null;
        craft.Dish = null;
        craft.Task = null;
        craft.TasksDone = 0;
        craft.Grill = null;
        craft.Grinder = null;
    }

    /// <summary>
    /// Where the next move of a task is. Null when it can be done on the spot.
    /// </summary>
    private EntityUid? Where(EntityUid uid, CookTask task)
    {
        switch (task.Kind)
        {
            case CookKind.Pour:
                if (task.Vessel is { } vessel && !_inventory.IsHolding(uid, vessel.Item))
                    return _pantry.Place(uid, vessel);
                if (task.Portions.Count == 0)
                    return null;
                return task.Portions[0].From is { } from ? _pantry.Place(uid, from) : task.Portions[0].Source;
            case CookKind.Cut:
                if (task.Items[0].Holder != null)
                    return _pantry.Place(uid, task.Items[0]);
                return task.Tool is { } tool && !_inventory.IsHolding(uid, tool.Item) ? _pantry.Place(uid, tool) : task.Items[0].Item;
            case CookKind.Grind when task.Vessel is { } beaker:
                return _inventory.IsHolding(uid, beaker.Item) ? task.Place : _pantry.Place(uid, beaker);
            case CookKind.Cook:
                return task.Place;
            default:
                return task.Started || task.Items.Count == 0 || _inventory.IsHolding(uid, task.Items[0].Item) ? task.Place : _pantry.Place(uid, task.Items[0]);
        }
    }

    private VisitorStep Take(EntityUid uid, StationVisitorCraftComponent craft, PantryItem item)
    {
        // The tools go out of the hands first when both are full.
        if (!_pantry.TryTake(uid, item))
            return VisitorStep.Failed;

        craft.Borrowed.Add(item.Item);
        return VisitorStep.Done;
    }

    /// <summary>
    /// A moment of work, with a gesture at its start.
    /// </summary>
    private bool IsBusy(EntityUid uid, CookTask task, float seconds, string? gesture = null)
    {
        if (task.Until is { } until)
        {
            if (_timing.CurTime < until)
                return true;

            task.Until = null;
            return false;
        }

        task.Until = _timing.CurTime + TimeSpan.FromSeconds(seconds);
        if (gesture != null)
            _persona.Gesture(uid, gesture);
        return true;
    }

    private VisitorStep EndTask(EntityUid uid, StationVisitorCraftComponent craft, CookTask task)
    {
        _debug.LogAction(uid, "visitor-cook-task", task.Place, $"{task.Kind} {task.Gives}");
        craft.Task = null;
        craft.TasksDone++;
        return craft.Recipe == null && task.Gives == craft.Dish ? EndDish(uid, craft) : VisitorStep.Done;
    }

    private VisitorStep EndDish(EntityUid uid, StationVisitorCraftComponent craft)
    {
        _debug.LogAction(uid, "visitor-cook", craft.Oven, craft.Recipe ?? craft.Dish ?? string.Empty);
        _persona.Feel(uid, "cooked", 15, 12f);
        craft.NextCook = Pause(uid, 8f, 16f);
        craft.BadDishes.Clear();
        ClearDish(uid, craft);
        return VisitorStep.Done;
    }

    private VisitorStep LoadStep(EntityUid uid, StationVisitorCraftComponent craft, CookTask task)
    {
        var item = task.Items[0];
        if (!_inventory.IsHolding(uid, item.Item))
            return Take(uid, craft, item);

        if (task.Place is not { } oven
            || !TryComp<MicrowaveComponent>(oven, out var microwave)
            || !_transform.InRange(uid, oven, WorkRange)
            || HasComp<ActiveMicrowaveComponent>(oven))
            return VisitorStep.Failed;

        if (IsBusy(uid, task, 0.7f))
            return VisitorStep.Running;

        _interaction.InteractUsing(uid, item.Item, oven, Transform(oven).Coordinates);
        return microwave.Storage.Contains(item.Item) ? EndTask(uid, craft, task) : VisitorStep.Failed;
    }

    /// <summary>
    /// A product is worked on where it lies, not in a fridge and not in a bag.
    /// </summary>
    private VisitorStep CutStep(EntityUid uid, StationVisitorCraftComponent craft, CookTask task)
    {
        var item = task.Items[0];
        if (!task.Started && item.Holder != null)
        {
            if (Take(uid, craft, item) == VisitorStep.Failed)
                return VisitorStep.Failed;

            LayDown(uid, item.Item);
            task.Items[0] = new PantryItem(item.Item, null);
            return VisitorStep.Done;
        }

        if (task.Started)
        {
            // The product turns into another one, and the old one is gone.
            if (TerminatingOrDeleted(item.Item))
                return EndTask(uid, craft, task);

            return IsBusy(uid, task, CutTime) ? VisitorStep.Running : VisitorStep.Failed;
        }

        if (task.Tool is not { } tool)
            return VisitorStep.Failed;

        if (!_inventory.IsHolding(uid, tool.Item))
            return Take(uid, craft, tool);

        if (!_needs.IsLoose(item.Item) || !_transform.InRange(uid, item.Item, WorkRange))
            return VisitorStep.Failed;

        task.Started = true;
        task.Until = _timing.CurTime + TimeSpan.FromSeconds(CutTime);
        _persona.Gesture(uid, HasComp<UtensilComponent>(tool.Item) ? "cook-slice" : "cook-roll");
        _interaction.InteractUsing(uid, tool.Item, item.Item, Transform(item.Item).Coordinates);
        return VisitorStep.Running;
    }

    private VisitorStep GrillStep(EntityUid uid, StationVisitorCraftComponent craft, CookTask task)
    {
        var item = task.Items[0];
        if (!task.Started && !_inventory.IsHolding(uid, item.Item))
            return Take(uid, craft, item);

        if (task.Place is not { } grill || TerminatingOrDeleted(grill) || !_transform.InRange(uid, grill, WorkRange) || !_power.IsPowered(grill))
            return VisitorStep.Failed;

        if (!task.Started)
        {
            _interaction.InteractUsing(uid, item.Item, grill, Transform(grill).Coordinates);
            if (_inventory.IsHolding(uid, item.Item))
                return VisitorStep.Failed;

            craft.Grill = grill;
            SetGrill(uid, grill, EntityHeaterSetting.High);
            task.Started = true;
            task.Until = _timing.CurTime + TimeSpan.FromSeconds(GrillTime);
            craft.NextStir = _timing.CurTime + TimeSpan.FromSeconds(3);
            return VisitorStep.Running;
        }

        if (TerminatingOrDeleted(item.Item))
        {
            SetGrill(uid, grill, EntityHeaterSetting.Off);
            craft.Grill = null;
            return EndTask(uid, craft, task);
        }

        Stir(uid, craft, "cook-grill");
        return IsBusy(uid, task, GrillTime) ? VisitorStep.Running : VisitorStep.Failed;
    }

    private void SetGrill(EntityUid uid, EntityUid grill, EntityHeaterSetting setting)
    {
        // The switch goes around in a circle, like for anybody else.
        for (var i = 0; i < 4 && TryComp<EntityHeaterComponent>(grill, out var heater) && heater.Setting != setting; i++)
        {
            var turned = false;
            foreach (var verb in _verbs.GetLocalVerbs(grill, uid, typeof(AlternativeVerb), true))
            {
                if (verb.Act == null || verb.Text != Loc.GetString("entity-heater-switch-setting", ("setting", (EntityHeaterSetting) (((int) heater.Setting + 1) % 4))))
                    continue;

                verb.Act();
                turned = true;
                break;
            }

            if (!turned)
                return;
        }
    }

    private VisitorStep GrindStep(EntityUid uid, StationVisitorCraftComponent craft, CookTask task)
    {
        if (!task.Started && task.Vessel is { } vessel && !_inventory.IsHolding(uid, vessel.Item))
            return Take(uid, craft, vessel);

        if (!task.Started && task.Vessel == null && task.Items.Count > 0 && !_inventory.IsHolding(uid, task.Items[0].Item))
            return Take(uid, craft, task.Items[0]);

        if (task.Place is not { } grinder || TerminatingOrDeleted(grinder) || !_transform.InRange(uid, grinder, WorkRange) || !_power.IsPowered(grinder))
            return VisitorStep.Failed;

        var active = HasComp<ActiveReagentGrinderComponent>(grinder);
        if (task.Started)
        {
            if (active)
                return VisitorStep.Running;

            // The powder stays in the vessel beside the machine.
            if (!_slots.TryEject(grinder, SharedReagentGrinder.BeakerSlotId, uid, out var full))
                return VisitorStep.Failed;

            if (!_inventory.IsWornOrCarried(uid, full.Value))
                _transform.SetCoordinates(full.Value, Transform(uid).Coordinates);
            craft.Grinder = null;
            return EndTask(uid, craft, task);
        }

        if (active)
            return VisitorStep.Failed;

        craft.Grinder = grinder;
        if (task.Vessel is { } beaker)
        {
            if (!_slots.TryInsert(grinder, SharedReagentGrinder.BeakerSlotId, beaker.Item, uid))
                return VisitorStep.Failed;

            task.Vessel = null;
            return VisitorStep.Done;
        }

        if (task.Items.Count > 0)
        {
            if (IsBusy(uid, task, 0.7f))
                return VisitorStep.Running;

            var item = task.Items[0].Item;
            _interaction.InteractUsing(uid, item, grinder, Transform(grinder).Coordinates);
            if (_inventory.IsHolding(uid, item))
                return VisitorStep.Failed;

            task.Items.RemoveAt(0);
            return VisitorStep.Done;
        }

        _persona.Gesture(uid, "cook-grind");
        RaiseLocalEvent(grinder, new ReagentGrinderStartMessage(task.Juice ? GrinderProgram.Juice : GrinderProgram.Grind));
        task.Started = HasComp<ActiveReagentGrinderComponent>(grinder);
        return task.Started ? VisitorStep.Running : VisitorStep.Failed;
    }

    private VisitorStep PourStep(EntityUid uid, StationVisitorCraftComponent craft, CookTask task)
    {
        if (task.Vessel is not { } vessel)
            return VisitorStep.Failed;

        if (!_inventory.IsHolding(uid, vessel.Item))
            return Take(uid, craft, vessel);

        if (task.Portions.Count == 0)
        {
            LayDown(uid, vessel.Item);
            return EndTask(uid, craft, task);
        }

        var portion = task.Portions[0];
        if (portion.From is { } from && !_pantry.Exists(uid, from)
            || Where(uid, task) is { } place && !_transform.InRange(uid, place, WorkRange))
            return VisitorStep.Failed;

        if (IsBusy(uid, task, 1.6f, "cook-mix"))
            return VisitorStep.Running;

        if (!TryPour(uid, portion, vessel.Item))
            return VisitorStep.Failed;

        task.Portions.RemoveAt(0);
        return VisitorStep.Done;
    }

    private bool TryPour(EntityUid uid, CookPortion portion, EntityUid vessel)
    {
        if (!TryGetContents(portion.Source, out var source, out _) || !_solutions.TryGetRefillableSolution(vessel, out var target, out var room))
            return false;

        if (TryComp<OpenableComponent>(portion.Source, out var lid) && !lid.Opened)
            _openable.TryOpen(portion.Source, lid, uid);

        // An egg goes in whole.
        var whole = HasComp<SolutionSpikerComponent>(portion.Source);
        var amount = FixedPoint2.Min(FixedPoint2.New(portion.Amount), room.AvailableVolume);
        var poured = _solutions.SplitSolution(source.Value, amount);
        if (poured.Volume <= 0 || !_solutions.TryAddSolution(target.Value, poured))
            return false;

        _audio.PlayPvs(PourSound, uid, AudioParams.Default.WithVolume(-4f).WithVariation(0.1f));
        if (!whole || source.Value.Comp.Solution.Volume > 1)
            return true;

        if (TryComp<EdibleComponent>(portion.Source, out var edible))
        {
            foreach (var trash in edible.Trash)
            {
                Spawn(trash, Transform(uid).Coordinates);
            }
        }

        QueueDel(portion.Source);
        return true;
    }

    private VisitorStep BakeStep(EntityUid uid, StationVisitorCraftComponent craft, CookTask task)
    {
        if (task.Place is not { } oven
            || !TryComp<MicrowaveComponent>(oven, out var microwave)
            || microwave.Broken
            || !_power.IsPowered(oven)
            || !_transform.InRange(uid, oven, WorkRange))
            return VisitorStep.Failed;

        if (!task.Started)
        {
            if (craft.Recipe == null || !_proto.TryIndex<FoodRecipePrototype>(craft.Recipe, out var recipe) || HasComp<ActiveMicrowaveComponent>(oven))
                return VisitorStep.Failed;

            microwave.CurrentCookTimerTime = recipe.CookTime;
            _microwaves.Wzhzhzh(oven, microwave, uid);
            task.Started = HasComp<ActiveMicrowaveComponent>(oven);
            craft.NextStir = _timing.CurTime + TimeSpan.FromSeconds(3);
            return task.Started ? VisitorStep.Running : VisitorStep.Failed;
        }

        if (HasComp<ActiveMicrowaveComponent>(oven))
        {
            Stir(uid, craft, "cook-wait");
            return VisitorStep.Running;
        }

        return EndDish(uid, craft);
    }

    private void Stir(EntityUid uid, StationVisitorCraftComponent craft, string gesture)
    {
        if (_timing.CurTime < craft.NextStir)
            return;

        craft.NextStir = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(8f, 14f));
        _persona.Gesture(uid, gesture);
    }
}

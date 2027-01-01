using System.Linq;
using Content.Server.Construction.Components;
using Content.Server.Kitchen.Components;
using Content.Server.NPC.Pathfinding;
using Content.Server.Nutrition.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Construction;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Construction.Steps;
using Content.Shared.EntityEffects.Effects.EntitySpawning;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Item;
using Content.Shared.Kitchen;
using Content.Shared.Kitchen.Components;
using Content.Shared.Nutrition.Components;
using Content.Shared.Stacks;
using Content.Shared.Tag;
using Content.Shared.Temperature.Components;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Thinks from the dish back to what lies around: a slice comes from a loaf, flat dough from dough, and dough from flour and water.
/// </summary>
public sealed partial class StationVisitorCraftSystem
{
    private const int MostProducts = 8;
    private const int MaxDepth = 5;
    private const int MostGround = 6;
    private static readonly ProtoId<TagPrototype> MetalTag = "Metal";
    private static readonly ProtoId<TagPrototype> PlasticTag = "Plastic";

    [Dependency] private readonly SharedItemSystem _items = default!;
    [Dependency] private readonly SharedToolSystem _tools = default!;
    [Dependency] private readonly TagSystem _tags = default!;

    /// <summary>
    /// What gives each product without a microwave. Built once from the prototypes.
    /// </summary>
    private Dictionary<string, List<FoodWay>>? _ways;

    private readonly record struct FoodWay(CookKind Kind, string From, int Count, string? Quality, ReactionPrototype? Mix);

    private sealed class Kitchen
    {
        public readonly Dictionary<string, List<PantryItem>> Items = new();
        public readonly List<(PantryItem Item, string Reagent, float Amount)> Reagents = new();
        public readonly List<(PantryItem Item, string Reagent, bool Juice, float Amount)> Ground = new();
        public readonly List<(PantryItem Item, float Room, bool Oven, bool Machine)> Vessels = new();
        public readonly List<PantryItem> Full = new();
        public readonly List<PantryItem> Tools = new();
        public EntityUid? Grill;
        public EntityUid? Grinder;
        public bool HasBeaker;
        public EntityUid? Sink;

        public readonly HashSet<EntityUid> Taken = new();
        public readonly Dictionary<EntityUid, float> Poured = new();
        public readonly Dictionary<string, int> Spare = new();
        public readonly List<CookTask> Tasks = new();
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        _ways = null;
    }

    private bool TryPlanDish(EntityUid uid, StationVisitorCraftComponent craft)
    {
        ClearDish(uid, craft);
        var place = Transform(uid).Coordinates;
        var ovens = _lookup.GetEntitiesInRange<MicrowaveComponent>(place, Range(uid));
        var grills = _lookup.GetEntitiesInRange<EntityHeaterComponent>(place, Range(uid));
        if (ovens.Count == 0 && grills.Count == 0 || _paths.GetReach(uid, ReachLimit) is not { } reach)
            return false;

        // A dish that failed a dozen dishes ago may work out by now.
        if (craft.BadDishes.Count > MostBadDishes)
            craft.BadDishes.Clear();

        var kitchen = LookAround(uid, reach);
        foreach (var oven in ovens)
        {
            if (oven.Comp.Broken
                || !_power.IsPowered(oven.Owner)
                || oven.Comp.Storage.Count > 0
                || HasComp<ActiveMicrowaveComponent>(oven)
                || IsTaken(uid, oven)
                || !IsReachable(uid, reach, oven))
                continue;

            var dishes = _recipes.Recipes.ToList();
            _random.Shuffle(dishes);
            foreach (var dish in dishes)
            {
                if (craft.BadDishes.Contains(dish.ID) || !IsDish(dish, oven.Comp) || !TryPlanRecipe(kitchen, oven, dish))
                    continue;

                craft.Oven = oven;
                craft.Recipe = dish.ID;
                craft.Dish = dish.Result;
                break;
            }

            if (craft.Dish != null)
                break;
        }

        // Meat on the grill is a dish of its own. Where both are possible, it is a matter of taste.
        if (kitchen.Grill != null && (craft.Dish == null || _random.Prob(0.3f)))
        {
            var grilled = new List<string>();
            foreach (var (id, ways) in Ways())
            {
                if (!craft.BadDishes.Contains(id) && IsEdible(id) && ways.Any(way => way.Kind == CookKind.Grill && kitchen.Items.ContainsKey(way.From)))
                    grilled.Add(id);
            }

            if (grilled.Count > 0)
            {
                craft.Oven = null;
                craft.Recipe = null;
                craft.Dish = _random.Pick(grilled);
            }
        }

        if (craft.Dish == null)
            return false;

        _debug.LogAction(uid, "visitor-cook-plan", craft.Oven ?? kitchen.Grill, craft.Recipe ?? craft.Dish);
        _persona.Gesture(uid, "cook-fridge");
        return true;
    }

    /// <summary>
    /// The first piece of work that is left. What is already in the microwave is not counted again.
    /// </summary>
    private bool TryNextTask(EntityUid uid, StationVisitorCraftComponent craft)
    {
        if (craft.TasksDone >= MostTasks || craft.Dish is not { } dish || _paths.GetReach(uid, ReachLimit) is not { } reach)
            return false;

        var kitchen = LookAround(uid, reach);
        if (craft.Recipe == null)
        {
            // The goal is one more piece, not one that somebody has already made.
            kitchen.Items.Remove(dish);
            if (!TryPick(kitchen, dish, 0, out _))
                return false;
        }
        else if (craft.Oven is not { } oven
            || TerminatingOrDeleted(oven)
            || !TryComp<MicrowaveComponent>(oven, out var microwave)
            || microwave.Broken
            || !_proto.TryIndex<FoodRecipePrototype>(craft.Recipe, out var recipe)
            || !TryPlanRecipe(kitchen, (oven, microwave), recipe))
        {
            return false;
        }

        craft.Task = kitchen.Tasks.Count > 0 ? kitchen.Tasks[0] : null;
        return craft.Task != null;
    }

    private bool TryPlanRecipe(Kitchen kitchen, Entity<MicrowaveComponent> oven, FoodRecipePrototype recipe)
    {
        Reset(kitchen);
        var inside = new Dictionary<string, int>();
        foreach (var item in oven.Comp.Storage.ContainedEntities)
        {
            if (MetaData(item).EntityPrototype?.ID is { } id)
                inside[id] = inside.GetValueOrDefault(id) + 1;
        }

        var loads = new List<CookTask>();
        var largest = _items.GetSizePrototype(oven.Comp.MaxItemSize);
        foreach (var (id, amount) in recipe.IngredientsSolids)
        {
            for (var left = amount.Int() - inside.GetValueOrDefault(id); left > 0; left--)
            {
                if (!TryPick(kitchen, id, 0, out var item))
                    return false;

                if (item == null)
                    continue;

                if (!TryComp<ItemComponent>(item.Value.Item, out var size) || _items.GetSizePrototype(size.Size) > largest)
                    return false;

                loads.Add(new CookTask { Kind = CookKind.Load, Items = { item.Value }, Place = oven, Gives = id });
            }
        }

        if (recipe.IngredientsReagents.Count > 0 && !oven.Comp.Storage.ContainedEntities.Any(item => Holds(item, recipe)))
        {
            var ready = kitchen.Full.Where(item => !kitchen.Taken.Contains(item.Item) && SuitsOven(item.Item, oven) && Holds(item.Item, recipe)).ToList();
            if (ready.Count > 0)
            {
                loads.Add(new CookTask { Kind = CookKind.Load, Items = { ready[0] }, Place = oven });
            }
            else
            {
                var portions = new Dictionary<string, float>();
                foreach (var (reagent, amount) in recipe.IngredientsReagents)
                {
                    portions[reagent] = amount.Float();
                }

                if (!TryMeasure(kitchen, portions, oven, null, 0))
                    return false;
            }
        }

        // First everything is prepared, and only then the products go in.
        kitchen.Tasks.AddRange(loads);
        kitchen.Tasks.Add(new CookTask { Kind = CookKind.Cook, Place = oven });
        return true;
    }

    /// <summary>
    /// Takes one product, or plans how to make it. The item is null when it has to be made first.
    /// </summary>
    private bool TryPick(Kitchen kitchen, string id, int depth, out PantryItem? item)
    {
        item = null;
        if (kitchen.Items.TryGetValue(id, out var list))
        {
            foreach (var option in list)
            {
                if (!kitchen.Taken.Add(option.Item))
                    continue;

                item = option;
                return true;
            }
        }

        if (kitchen.Spare.GetValueOrDefault(id) > 0)
        {
            kitchen.Spare[id]--;
            return true;
        }

        if (depth >= MaxDepth || !Ways().TryGetValue(id, out var ways))
            return false;

        foreach (var way in ways)
        {
            var taken = new HashSet<EntityUid>(kitchen.Taken);
            var poured = new Dictionary<EntityUid, float>(kitchen.Poured);
            var spare = new Dictionary<string, int>(kitchen.Spare);
            var tasks = kitchen.Tasks.Count;
            if (TryWay(kitchen, id, way, depth))
            {
                if (way.Count > 1)
                    kitchen.Spare[id] = kitchen.Spare.GetValueOrDefault(id) + way.Count - 1;
                return true;
            }

            Restore(kitchen, taken, poured, spare, tasks);
        }

        return false;
    }

    private bool TryWay(Kitchen kitchen, string id, FoodWay way, int depth)
    {
        if (way.Mix is { } mix)
        {
            var portions = new Dictionary<string, float>();
            foreach (var (reagent, reactant) in mix.Reactants)
            {
                portions[reagent] = reactant.Amount.Float();
            }

            return TryMeasure(kitchen, portions, null, id, depth);
        }

        PantryItem? tool = null;
        if (way.Kind == CookKind.Cut)
        {
            foreach (var option in kitchen.Tools)
            {
                if (way.Quality == null
                        ? !TryComp<UtensilComponent>(option.Item, out var utensil) || (utensil.Types & UtensilType.Knife) == 0
                        : !_tools.HasQuality(option.Item, way.Quality))
                    continue;

                tool = option;
                break;
            }

            if (tool == null)
                return false;
        }
        else if (kitchen.Grill == null)
        {
            return false;
        }

        if (!TryPick(kitchen, way.From, depth + 1, out var from))
            return false;

        var task = new CookTask { Kind = way.Kind, Tool = tool, Place = way.Kind == CookKind.Grill ? kitchen.Grill : null, Gives = id };
        if (from != null)
            task.Items.Add(from.Value);
        kitchen.Tasks.Add(task);
        return true;
    }

    /// <summary>
    /// Plans to pour these amounts into one clean vessel, and to grind what is missing.
    /// </summary>
    private bool TryMeasure(Kitchen kitchen, Dictionary<string, float> amounts, Entity<MicrowaveComponent>? oven, string? gives, int depth)
    {
        var task = new CookTask { Kind = CookKind.Pour, Gives = gives };
        foreach (var (reagent, amount) in amounts)
        {
            var left = amount;
            foreach (var (item, name, volume) in kitchen.Reagents)
            {
                if (left <= 0f)
                    break;

                var rest = volume - kitchen.Poured.GetValueOrDefault(item.Item);
                if (name != reagent || rest <= 0f || kitchen.Taken.Contains(item.Item))
                    continue;

                // An egg cannot be used in part.
                var whole = HasComp<SolutionSpikerComponent>(item.Item);
                var portion = whole ? rest : Math.Min(rest, left);
                if (whole)
                    kitchen.Taken.Add(item.Item);
                kitchen.Poured[item.Item] = kitchen.Poured.GetValueOrDefault(item.Item) + portion;
                task.Portions.Add(new CookPortion(item, item.Item, reagent, portion));
                left -= portion;
            }

            if (left <= 0.01f)
                continue;

            if (reagent == "Water" && kitchen.Sink is { } sink)
            {
                task.Portions.Add(new CookPortion(null, sink, reagent, left));
                continue;
            }

            if (!TryGrind(kitchen, reagent, left))
                return false;
        }

        var total = amounts.Values.Sum() + 6f;
        foreach (var (vessel, room, suits, _) in kitchen.Vessels)
        {
            if (room < total || kitchen.Taken.Contains(vessel.Item) || oven != null && (!suits || !SuitsOven(vessel.Item, oven.Value)))
                continue;

            kitchen.Taken.Add(vessel.Item);
            task.Vessel = vessel;
            kitchen.Tasks.Add(task);
            return true;
        }

        return false;
    }

    private bool TryGrind(Kitchen kitchen, string reagent, float amount)
    {
        if (kitchen.Grinder is not { } grinder)
            return false;

        var task = new CookTask { Kind = CookKind.Grind, Place = grinder, Gives = reagent };
        foreach (var (item, name, juice, volume) in kitchen.Ground)
        {
            if (amount <= 0f || task.Items.Count >= MostGround)
                break;

            if (name != reagent || kitchen.Taken.Contains(item.Item) || task.Items.Count > 0 && juice != task.Juice)
                continue;

            task.Juice = juice;
            task.Items.Add(item);
            kitchen.Taken.Add(item.Item);
            amount -= volume;
        }

        if (amount > 0.01f)
            return false;

        if (!kitchen.HasBeaker)
        {
            foreach (var (vessel, _, _, machine) in kitchen.Vessels)
            {
                if (!machine || !kitchen.Taken.Add(vessel.Item))
                    continue;

                task.Vessel = vessel;
                break;
            }

            if (task.Vessel == null)
                return false;
        }

        kitchen.Tasks.Add(task);
        return true;
    }

    private static void Reset(Kitchen kitchen)
    {
        kitchen.Taken.Clear();
        kitchen.Poured.Clear();
        kitchen.Spare.Clear();
        kitchen.Tasks.Clear();
    }

    private static void Restore(Kitchen kitchen, HashSet<EntityUid> taken, Dictionary<EntityUid, float> poured, Dictionary<string, int> spare, int tasks)
    {
        kitchen.Taken.Clear();
        kitchen.Taken.UnionWith(taken);
        kitchen.Poured.Clear();
        foreach (var (item, amount) in poured)
        {
            kitchen.Poured[item] = amount;
        }

        kitchen.Spare.Clear();
        foreach (var (id, count) in spare)
        {
            kitchen.Spare[id] = count;
        }

        kitchen.Tasks.RemoveRange(tasks, kitchen.Tasks.Count - tasks);
    }

    private Kitchen LookAround(EntityUid uid, PathReach reach)
    {
        var kitchen = new Kitchen();
        foreach (var item in _pantry.Look(uid, reach, Range(uid), item => !HasComp<StackComponent>(item), true))
        {
            if (MetaData(item.Item).EntityPrototype?.ID is not { } id)
                continue;

            if (!kitchen.Items.TryGetValue(id, out var list))
                kitchen.Items[id] = list = new List<PantryItem>();
            list.Add(item);

            if (HasComp<ToolComponent>(item.Item) || TryComp<UtensilComponent>(item.Item, out var utensil) && (utensil.Types & UtensilType.Knife) != 0)
                kitchen.Tools.Add(item);

            if (TryGetContents(item.Item, out _, out var contents) && contents.Volume > 0)
            {
                if (contents.Contents.Count == 1)
                    kitchen.Reagents.Add((item, contents.Contents[0].Reagent.Prototype, contents.Volume.Float()));
                if (HasComp<RefillableSolutionComponent>(item.Item))
                    kitchen.Full.Add(item);
            }
            else if (_solutions.TryGetRefillableSolution(item.Item, out _, out var room)
                && room.Volume <= 0
                && !_openable.IsClosed(item.Item))
            {
                var suits = HasComp<DrainableSolutionComponent>(item.Item) && !_tags.HasTag(item.Item, MetalTag) && !_tags.HasTag(item.Item, PlasticTag);
                kitchen.Vessels.Add((item, room.AvailableVolume.Float(), suits, HasComp<FitsInDispenserComponent>(item.Item)));
            }

            if (!TryComp<ExtractableComponent>(item.Item, out var extract))
                continue;

            if (extract.GrindableSolution is { } name
                && _solutions.TryGetSolution(item.Item, name, out _, out var powder)
                && powder.Contents.Count == 1)
                kitchen.Ground.Add((item, powder.Contents[0].Reagent.Prototype, false, powder.Volume.Float()));
            if (extract.JuiceSolution is { Contents.Count: 1 } juice)
                kitchen.Ground.Add((item, juice.Contents[0].Reagent.Prototype, true, juice.Volume.Float()));
        }

        var place = Transform(uid).Coordinates;
        foreach (var grill in _lookup.GetEntitiesInRange<EntityHeaterComponent>(place, Range(uid)))
        {
            if (!HasComp<Content.Shared.Placeable.PlaceableSurfaceComponent>(grill) || !_power.IsPowered(grill.Owner) || IsTaken(uid, grill) || !IsReachable(uid, reach, grill))
                continue;

            kitchen.Grill = grill;
            break;
        }

        foreach (var grinder in _lookup.GetEntitiesInRange<ReagentGrinderComponent>(place, Range(uid)))
        {
            if (!_power.IsPowered(grinder.Owner)
                || HasComp<ActiveReagentGrinderComponent>(grinder)
                || IsTaken(uid, grinder)
                || !IsReachable(uid, reach, grinder)
                || _containers.TryGetContainer(grinder, SharedReagentGrinder.InputContainerId, out var input) && input.ContainedEntities.Count > 0)
                continue;

            // A vessel with something else in it would spoil the flour.
            var beaker = _slots.GetItemOrNull(grinder, SharedReagentGrinder.BeakerSlotId);
            if (beaker is { } full && (!_solutions.TryGetFitsInDispenser(full, out _, out var rest) || rest.Volume > 0))
                continue;

            kitchen.Grinder = grinder;
            kitchen.HasBeaker = beaker != null;
            break;
        }

        kitchen.Sink = _pantry.FindSink(uid, reach, Range(uid));
        return kitchen;
    }

    /// <summary>
    /// What can be poured out of a thing, or the inside of an egg.
    /// </summary>
    private bool TryGetContents(EntityUid uid, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Entity<SolutionComponent>? source, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Solution? contents)
    {
        if (TryComp<SolutionSpikerComponent>(uid, out var spiker))
            return _solutions.TryGetSolution(uid, spiker.SourceSolution, out source, out contents);

        return _solutions.TryGetDrainableSolution(uid, out source, out contents);
    }

    private bool Holds(EntityUid item, FoodRecipePrototype recipe)
    {
        return _solutions.TryGetDrainableSolution(item, out _, out var contents)
            && recipe.IngredientsReagents.All(pair => contents.GetTotalPrototypeQuantity(pair.Key) >= pair.Value);
    }

    private bool SuitsOven(EntityUid item, Entity<MicrowaveComponent> oven)
    {
        return TryComp<ItemComponent>(item, out var size)
            && _items.GetSizePrototype(size.Size) <= _items.GetSizePrototype(oven.Comp.MaxItemSize)
            && !_tags.HasTag(item, MetalTag)
            && !_tags.HasTag(item, PlasticTag);
    }

    private bool IsDish(FoodRecipePrototype recipe, MicrowaveComponent oven)
    {
        var count = recipe.IngredientsSolids.Values.Sum(amount => amount.Int());
        return !recipe.SecretRecipe
            && count > 0
            && recipe.IngredientsSolids.Values.All(amount => amount.Int() > 0)
            && count + (recipe.IngredientsReagents.Count > 0 ? 1 : 0) <= Math.Min(MostProducts, oven.Capacity)
            && IsEdible(recipe.Result);
    }

    private bool IsEdible(string id)
    {
        return _proto.TryIndex<EntityPrototype>(id, out var result)
            && result.Components.ContainsKey("Edible")
            && !result.Components.ContainsKey("BadFood");
    }

    private Dictionary<string, List<FoodWay>> Ways()
    {
        if (_ways != null)
            return _ways;

        _ways = new Dictionary<string, List<FoodWay>>();
        foreach (var proto in _proto.EnumeratePrototypes<EntityPrototype>())
        {
            if (proto.Abstract || !proto.Components.ContainsKey("Edible") || !proto.Components.ContainsKey("Item"))
                continue;

            if (proto.TryComp(out SliceableFoodComponent? whole, _factory) && whole.Slice is { } slice && whole.TotalCount > 0)
                AddWay(slice, new FoodWay(CookKind.Cut, proto.ID, whole.TotalCount, null, null));

            if (!proto.TryComp(out ConstructionComponent? build, _factory)
                || !_proto.TryIndex(build.Graph, out ConstructionGraphPrototype? graph)
                || !graph.Nodes.TryGetValue(build.Node, out var node))
                continue;

            foreach (var edge in node.Edges)
            {
                if (edge.Steps.Count != 1
                    || !graph.Nodes.TryGetValue(edge.Target, out var end)
                    || end.Entity.GetId(null, null, new GraphNodeEntityArgs(EntityManager)) is not { } result)
                    continue;

                switch (edge.Steps[0])
                {
                    case ToolConstructionGraphStep tool:
                        AddWay(result, new FoodWay(CookKind.Cut, proto.ID, 1, tool.Tool, null));
                        break;
                    case TemperatureConstructionGraphStep { MinTemperature: not null }:
                        AddWay(result, new FoodWay(CookKind.Grill, proto.ID, 1, null, null));
                        break;
                }
            }
        }

        foreach (var reaction in _proto.EnumeratePrototypes<ReactionPrototype>())
        {
            // Only what forms by itself at room temperature.
            if (reaction.MixingCategories != null || reaction.MinimumTemperature > 293f || reaction.MaximumTemperature < 293f)
                continue;

            foreach (var effect in reaction.Effects)
            {
                if (effect is SpawnEntity spawn && IsEdible(spawn.Entity))
                    AddWay(spawn.Entity, new FoodWay(CookKind.Pour, string.Empty, spawn.Number, null, reaction));
            }
        }

        return _ways;
    }

    private void AddWay(string id, FoodWay way)
    {
        if (!_ways!.TryGetValue(id, out var list))
            _ways[id] = list = new List<FoodWay>();
        list.Add(way);
    }
}

using System.Diagnostics.CodeAnalysis;
using System.Text;
using Content.Goobstation.Maths.FixedPoint;
using Content.Server.Body.Components;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.EntityConditions.Conditions;
using Content.Shared.EntityConditions.Conditions.Body;
using Content.Shared.EntityEffects;
using Content.Shared.EntityEffects.Effects.Damage;
using Content.Shared.EntityEffects.Effects.Solution;
using Content.Shared.Kitchen;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Tag;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The menu: every dish and drink the crew can make, what a particular visitor can have of it, and the printed recipes.
/// </summary>
public sealed partial class StationVisitorOrderSystem
{
    private const float AlcoholChance = 0.3f;

    // Damage that only starts above this amount of a reagent is an overdose and not a bad drink.
    private const float OverdoseAmount = 12f;

    // Made by the recipes as a by-product, but not something to order at a bar.
    private static readonly HashSet<string> NotDrinks = ["Water", "Ethanol"];

    // A recipe that needs any of these is out of reach for a bartender.
    private static readonly HashSet<string> RareGroups = ["Toxins", "Narcotics", "Pyrotechnic", "Biological", "Botanical"];
    private static readonly HashSet<string> RareReagents = ["Nothing", "Uranium", "Plasma"];

    private Dictionary<string, ReactionPrototype>? _drinks;
    private Dictionary<string, FoodRecipePrototype>? _dishes;

    private Dictionary<string, ReactionPrototype> Drinks => _drinks ??= CollectDrinks();
    private Dictionary<string, FoodRecipePrototype> Dishes => _dishes ??= CollectDishes();

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        _drinks = null;
        _dishes = null;
    }

    /// <summary>
    /// Any item of the menu, for a request that is not tied to a visitor yet.
    /// </summary>
    public bool TryPickAny(bool drink, [NotNullWhen(true)] out string? item, out string name)
    {
        item = null;
        name = string.Empty;
        var menu = drink ? new List<string>(Drinks.Keys) : new List<string>(Dishes.Keys);
        if (menu.Count == 0)
            return false;

        item = _random.Pick(menu);
        name = ItemName(drink, item);
        return true;
    }

    /// <summary>
    /// An item this visitor can safely have. Most visitors only sometimes want alcohol, an alcoholic always does.
    /// </summary>
    public bool TryPickFor(EntityUid uid, bool drink, [NotNullWhen(true)] out string? item, out string name)
    {
        item = null;
        name = string.Empty;
        if (!_body.TryGetBodyOrganEntityComps<StomachComponent>(uid, out var organs) || organs.Count == 0)
            return false;

        var stomachs = new List<StomachComponent>();
        foreach (var organ in organs)
            stomachs.Add(organ.Comp1);

        var types = MetabolizerTypes(uid);
        var menu = drink ? new List<string>(Drinks.Keys) : new List<string>(Dishes.Keys);
        _random.Shuffle(menu);

        var alcohol = TryComp<StationVisitorSocialComponent>(uid, out var social) && StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Alcoholic)
            || _random.Prob(AlcoholChance);
        foreach (var candidate in menu)
        {
            if (drink ? !SuitsDrink(candidate, types) : !SuitsDish(candidate, stomachs, types))
                continue;

            item ??= candidate;
            if (drink && IsAlcohol(candidate) != alcohol)
                continue;

            item = candidate;
            break;
        }

        if (item == null)
            return false;

        name = ItemName(drink, item);
        return true;
    }

    private string ItemName(bool drink, string item)
    {
        if (drink)
            return _proto.TryIndex(item, out ReagentPrototype? reagent) ? reagent.LocalizedName : item;

        return _proto.TryIndex(item, out EntityPrototype? dish) ? dish.Name : item;
    }

    private Dictionary<string, ReactionPrototype> CollectDrinks()
    {
        var drinks = new Dictionary<string, ReactionPrototype>();
        foreach (var reaction in _proto.EnumeratePrototypes<ReactionPrototype>())
        {
            if (reaction.Source || !CanMix(reaction))
                continue;

            foreach (var product in reaction.Products.Keys)
            {
                if (NotDrinks.Contains(product) || !_proto.TryIndex(product, out ReagentPrototype? reagent) || reagent.Abstract || !IsDrinkReagent(reagent))
                    continue;

                if (!drinks.TryGetValue(product, out var known) || reaction.Reactants.Count < known.Reactants.Count)
                    drinks[product] = reaction;
            }
        }

        return drinks;
    }

    private bool CanMix(ReactionPrototype reaction)
    {
        foreach (var reactant in reaction.Reactants.Keys)
        {
            if (RareReagents.Contains(reactant) || !_proto.TryIndex(reactant, out ReagentPrototype? reagent) || RareGroups.Contains(reagent.Group))
                return false;
        }

        return true;
    }

    private Dictionary<string, FoodRecipePrototype> CollectDishes()
    {
        var dishes = new Dictionary<string, FoodRecipePrototype>();
        foreach (var recipe in _proto.EnumeratePrototypes<FoodRecipePrototype>())
        {
            if (recipe.SecretRecipe || dishes.ContainsKey(recipe.Result) || !_proto.TryIndex(recipe.Result, out EntityPrototype? dish))
                continue;

            if (dish.TryComp<EdibleComponent>(out var edible, EntityManager.ComponentFactory) && edible.Edible == IngestionSystem.Food && !edible.UtensilRequired)
                dishes[recipe.Result] = recipe;
        }

        return dishes;
    }

    private bool IsDrinkReagent(ReagentPrototype reagent)
    {
        if (reagent.Group.Contains("Drink", StringComparison.OrdinalIgnoreCase)
            || reagent.Group.Contains("Alcohol", StringComparison.OrdinalIgnoreCase))
            return true;

        return HasReagentParent(reagent, "BaseDrink") || HasReagentParent(reagent, "BaseAlcohol");
    }

    private bool HasReagentParent(ReagentPrototype reagent, string parent)
    {
        if (reagent.ID == parent)
            return true;

        if (reagent.Parents == null)
            return false;

        foreach (var id in reagent.Parents)
        {
            if (id == parent)
                return true;

            if (_proto.TryIndex(id, out ReagentPrototype? next) && HasReagentParent(next, parent))
                return true;
        }

        return false;
    }

    private bool IsAlcohol(string drink)
    {
        return _proto.TryIndex(drink, out ReagentPrototype? reagent) && reagent.Group.StartsWith("Alcohol", StringComparison.OrdinalIgnoreCase);
    }

    private HashSet<string> MetabolizerTypes(EntityUid uid)
    {
        var types = new HashSet<string>();
        if (!_body.TryGetBodyOrganEntityComps<MetabolizerComponent>(uid, out var organs))
            return types;

        foreach (var organ in organs)
        {
            if (organ.Comp1.MetabolizerTypes == null)
                continue;

            foreach (var type in organ.Comp1.MetabolizerTypes)
                types.Add(type);
        }

        return types;
    }

    private bool SuitsDrink(string drink, HashSet<string> types)
    {
        return !IsHarmful(drink, types);
    }

    private bool SuitsDish(string item, List<StomachComponent> stomachs, HashSet<string> types)
    {
        if (!_proto.TryIndex(item, out EntityPrototype? dish)
            || !dish.TryComp<EdibleComponent>(out var edible, EntityManager.ComponentFactory)
            || !CanDigest(dish, edible, stomachs))
            return false;

        if (!dish.TryComp<SolutionContainerManagerComponent>(out var solutions, EntityManager.ComponentFactory) || solutions.Solutions == null)
            return true;

        foreach (var solution in solutions.Solutions.Values)
        {
            foreach (var reagent in solution.Contents)
            {
                if (IsHarmful(reagent.Reagent.Prototype, types))
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The same rule the ingestion system applies to a real item, read from the prototype.
    /// </summary>
    private bool CanDigest(EntityPrototype dish, EdibleComponent edible, List<StomachComponent> stomachs)
    {
        foreach (var stomach in stomachs)
        {
            if (!edible.RequiresSpecialDigestion && (stomach.SpecialDigestible == null || !stomach.IsSpecialDigestibleExclusive))
                return true;

            if (stomach.SpecialDigestible is { } diet && InDiet(dish, diet))
                return true;
        }

        return false;
    }

    private bool InDiet(EntityPrototype dish, EntityWhitelist diet)
    {
        dish.TryComp<TagComponent>(out var tags, EntityManager.ComponentFactory);
        var checks = 0;
        var passed = 0;
        foreach (var component in diet.Components ?? [])
        {
            checks++;
            if (dish.Components.ContainsKey(component))
                passed++;
        }

        foreach (var tag in diet.Tags ?? [])
        {
            checks++;
            if (tags != null && _tags.HasTag(tags, tag))
                passed++;
        }

        return diet.RequireAll ? checks > 0 && passed == checks : passed > 0;
    }

    /// <summary>
    /// True when an ordinary portion of this reagent hurts a body with these metabolizer types.
    /// </summary>
    private bool IsHarmful(string reagentId, HashSet<string> types, bool follow = true)
    {
        if (!_proto.TryIndex(reagentId, out ReagentPrototype? reagent) || reagent.Metabolisms == null)
            return false;

        foreach (var entry in reagent.Metabolisms.Values)
        {
            foreach (var effect in entry.Effects)
            {
                if (!CanHappen(effect, reagentId, types))
                    continue;

                if (effect is HealthChange change && Hurts(change))
                    return true;

                // A drink can turn into something bad inside, such as theobromine.
                if (follow && effect is AdjustReagent adjust && adjust.Amount > 0 && IsHarmful(adjust.Reagent, types, false))
                    return true;
            }
        }

        return false;
    }

    private static bool Hurts(HealthChange change)
    {
        foreach (var amount in change.Damage.DamageDict.Values)
        {
            if (amount > 0)
                return true;
        }

        return false;
    }

    private static bool CanHappen(EntityEffect effect, string reagentId, HashSet<string> types)
    {
        foreach (var condition in effect.Conditions ?? [])
        {
            switch (condition)
            {
                case MetabolizerTypeCondition organ:
                    var matches = false;
                    foreach (var type in organ.Type)
                        matches |= types.Contains(type);
                    if (matches == organ.Inverted)
                        return false;
                    break;
                case ReagentCondition amount:
                    if (!amount.Inverted && (amount.Reagent != reagentId || amount.Min > OverdoseAmount))
                        return false;
                    break;
            }
        }

        return true;
    }

    private string RecipeText(VisitorOrder order)
    {
        var text = new StringBuilder();
        text.AppendLine(Loc.GetString("visitor-order-recipe-title", ("item", FormattedMessage.EscapeText(order.Name))));
        text.AppendLine(Loc.GetString("visitor-order-recipe-ingredients"));
        if (order.Drink && Drinks.TryGetValue(order.Item, out var reaction))
            AppendDrink(text, order.Item, reaction);
        else if (!order.Drink && Dishes.TryGetValue(order.Item, out var recipe))
            AppendDish(text, recipe);

        return text.ToString().TrimEnd();
    }

    private void AppendDish(StringBuilder text, FoodRecipePrototype recipe)
    {
        foreach (var (solid, amount) in recipe.IngredientsSolids)
            text.AppendLine(Loc.GetString("visitor-order-recipe-solid", ("name", FormattedMessage.EscapeText(ItemName(false, solid))), ("amount", amount.ToString())));

        foreach (var (reagent, amount) in recipe.IngredientsReagents)
            AppendReagent(text, reagent, amount);

        text.AppendLine();
        text.AppendLine(Loc.GetString("visitor-order-recipe-cook", ("time", recipe.CookTime)));
    }

    private void AppendDrink(StringBuilder text, string drink, ReactionPrototype reaction)
    {
        foreach (var (reagent, reactant) in reaction.Reactants)
            AppendReagent(text, reagent, reactant.Amount, reactant.Catalyst);

        text.AppendLine();
        var steps = new List<string>();
        foreach (var category in reaction.MixingCategories ?? [])
        {
            if (_proto.TryIndex(category, out var mixing))
                steps.Add(Loc.GetString(mixing.VerbText));
        }

        text.AppendLine(steps.Count > 0
            ? Loc.GetString("visitor-order-recipe-step", ("step", string.Join(", ", steps)))
            : Loc.GetString("visitor-order-recipe-mix"));

        if (reaction.MinimumTemperature > 0f)
            text.AppendLine(Loc.GetString("visitor-order-recipe-min-temp", ("temp", (int) MathF.Ceiling(reaction.MinimumTemperature))));
        if (float.IsFinite(reaction.MaximumTemperature))
            text.AppendLine(Loc.GetString("visitor-order-recipe-max-temp", ("temp", (int) MathF.Floor(reaction.MaximumTemperature))));

        if (reaction.Products.TryGetValue(drink, out var amount))
            text.AppendLine(Loc.GetString("visitor-order-recipe-output", ("amount", amount.ToString())));
        text.AppendLine(Loc.GetString("visitor-order-recipe-glass"));
    }

    private void AppendReagent(StringBuilder text, string reagent, FixedPoint2 amount, bool catalyst = false)
    {
        text.AppendLine(Loc.GetString(catalyst ? "visitor-order-recipe-catalyst" : "visitor-order-recipe-reagent",
            ("name", FormattedMessage.EscapeText(ItemName(true, reagent))),
            ("amount", amount.ToString())));
    }
}

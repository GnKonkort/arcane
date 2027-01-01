namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Work in a garden or at a stove that the visitor does for pleasure.
/// </summary>
[RegisterComponent, Access(typeof(StationVisitorCraftSystem))]
public sealed partial class StationVisitorCraftComponent : Component
{
    public TimeSpan NextGarden;
    public int GardenJobs;

    /// <summary>
    /// What has to be done at <see cref="Tray"/>. None while nothing is planned.
    /// </summary>
    public GardenJob Job;
    public EntityUid? Tray;

    /// <summary>
    /// A seed packet taken to the tray, or a fruit taken to the seed extractor.
    /// </summary>
    public PantryItem? Tool;

    /// <summary>
    /// A seed machine or a seed extractor to visit first.
    /// </summary>
    public EntityUid? Source;
    public string? WantedSeed;
    public TimeSpan? GardenUntil;

    /// <summary>
    /// The kind of plant this gardener worked with last and wants to grow again.
    /// </summary>
    public string? Favourite;

    /// <summary>
    /// Fruits to put away, and a crate or a fridge for them.
    /// </summary>
    public List<EntityUid> Crop = new();
    public EntityUid? Store;
    public TimeSpan NextStore;

    public TimeSpan NextCook;
    public EntityUid? Oven;
    public string? Recipe;

    /// <summary>
    /// The dish itself. Without a recipe it is made on the grill.
    /// </summary>
    public string? Dish;
    public CookTask? Task;
    public int TasksDone;
    public HashSet<string> BadDishes = new();

    /// <summary>
    /// A grill this cook has turned on, a grinder it has filled, and tools it has to put back.
    /// </summary>
    public EntityUid? Grill;
    public EntityUid? Grinder;
    public HashSet<EntityUid> Borrowed = new();
    public TimeSpan NextStir;
}

public enum GardenJob : byte
{
    None,
    Harvest,
    Clear,
    Weed,
    Water,
    Feed,
    Store,
    Plant,
}

public enum CookKind : byte
{
    /// <summary>
    /// Takes a thing to the microwave.
    /// </summary>
    Load,

    /// <summary>
    /// Works on a thing with a knife or a rolling pin.
    /// </summary>
    Cut,
    Grill,
    Grind,

    /// <summary>
    /// Pours measured portions into one vessel. Dough forms by itself.
    /// </summary>
    Pour,
    Cook,
}

/// <summary>
/// One piece of work in the kitchen. The next one is chosen anew after it, from what lies around by then.
/// </summary>
public sealed class CookTask
{
    public CookKind Kind;

    /// <summary>
    /// The things to work on. Empty while the plan counts on something that is not made yet.
    /// </summary>
    public List<PantryItem> Items = new();
    public PantryItem? Tool;
    public PantryItem? Vessel;
    public List<CookPortion> Portions = new();

    /// <summary>
    /// The machine the work is done at.
    /// </summary>
    public EntityUid? Place;
    public bool Juice;
    public string? Gives;
    public bool Started;
    public TimeSpan? Until;
}

/// <summary>
/// An amount of one reagent. Without a holder it comes from the sink in <paramref name="Source"/>.
/// </summary>
public readonly record struct CookPortion(PantryItem? From, EntityUid Source, string Reagent, float Amount);

using Content.Server.NPC.Pathfinding;
using Content.Shared._Citadel.Calls;
using Content.Shared._Citadel.Shower;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Fluids.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Item;
using Content.Shared.Nutrition.Components;
using Content.Shared.Shuttles.Components;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Tag;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Handing out pizza and presents, cleaning, and talking to players about either.
/// </summary>
public sealed partial class CallWorkerSystem
{
    private const float GuestRange = 25f;
    private const float DirtRange = 18f;
    private const float SweepRange = 1.6f;
    private const int ClientThanks = 30;
    private static readonly TimeSpan ClientTime = TimeSpan.FromMinutes(4);
    private static readonly EntProtoId PizzaBox = "FoodBoxPizzaFilled";
    private static readonly EntProtoId Cola = "DrinkColaCan";
    private static readonly EntProtoId Present = "PresentRandom";
    private static readonly EntProtoId NewBag = "TrashBagBlue";
    private static readonly EntProtoId Sparkle = "PuddleSparkle";
    private static readonly ProtoId<TagPrototype> TrashTag = "Trash";
    private static readonly ProtoId<TagPrototype> BagTag = "TrashBag";
    private static readonly SoundSpecifier MopSound = new SoundPathSpecifier("/Audio/Effects/Fluids/watersplash.ogg");

    /// <summary>
    /// Washed and used again, so it is not litter even when it is dirty.
    /// </summary>
    private static readonly string[] Dishes = ["FoodBowl", "FoodPlate", "DrinkGlass", "DrinkMug", "DrinkShotGlass", "DrinkJar", "FoodTin", "FoodTray"];

    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;
    [Dependency] private readonly StationVisitorTreatSystem _treats = default!;
    [Dependency] private readonly TagSystem _tags = default!;

    private bool FindGuest(EntityUid uid, CallWorkerComponent worker, PathReach reach)
    {
        EntityUid? best = null;
        var near = float.MaxValue;
        var place = Transform(uid).Coordinates;
        foreach (var guest in _lookup.GetEntitiesInRange<StationVisitorComponent>(place, GuestRange))
        {
            if (guest.Comp.Leaving
                || worker.Served.Contains(guest)
                || IsSkipped(worker, guest)
                || IsWorker(guest)
                || !_mobState.IsAlive(guest)
                || _social.IsOccupied(guest)
                || _treats.IsTreated(guest)
                || _prison.IsPrisoner(guest)
                || IsTaken(uid, guest)
                || !place.TryDistance(EntityManager, Transform(guest).Coordinates, out var distance)
                || distance >= near
                || !IsReachable(reach, guest))
                continue;

            near = distance;
            best = guest;
        }

        if (best is not { } chosen)
            return false;

        worker.Stage = WorkStage.Deliver;
        worker.Target = chosen;
        _visitors.SetMoveTarget(uid, chosen);
        return true;
    }

    private VisitorStep DeliverStep(EntityUid uid, CallWorkerComponent worker)
    {
        if (worker.Target is not { } guest || TerminatingOrDeleted(guest) || !_transform.InRange(uid, guest, WorkReach + 0.5f))
            return VisitorStep.Failed;

        Face(uid, guest);
        var santa = worker.Role == StationCallRole.Santa;
        if (IsBusy(uid, worker, 1.5f, santa ? "work-present" : "work-pizza"))
            return VisitorStep.Running;

        _speech.Answer(uid, santa ? "work-give-santa" : "work-give-pizza", guest);
        worker.Served.Add(guest);
        if (santa)
            _treats.GivePresent(guest, Spawn(Present, Transform(guest).Coordinates));
        else
            _treats.GivePizza(guest, Spawn(PizzaBox, Transform(guest).Coordinates), Spawn(Cola, Transform(guest).Coordinates));
        _debug.LogAction(uid, "worker-deliver", guest, $"{worker.Role} served={worker.Served.Count}");
        Finish(uid);
        return VisitorStep.Done;
    }

    private bool FindDirt(EntityUid uid, CallWorkerComponent worker, PathReach reach)
    {
        var place = Transform(uid).Coordinates;
        EntityUid? best = null;
        var near = float.MaxValue;
        var stage = WorkStage.None;
        foreach (var item in _lookup.GetEntitiesInRange<ItemComponent>(place, DirtRange, LookupFlags.Uncontained))
        {
            if (IsLitter(item))
                Consider(item, WorkStage.Pick, 0f);
        }

        // Litter first: it takes a second, and a puddle may dry up by itself.
        foreach (var puddle in _lookup.GetEntitiesInRange<PuddleComponent>(place, DirtRange))
        {
            if (!IsUnderShower(puddle))
                Consider(puddle, WorkStage.Mop, 2f);
        }

        if (best is not { } chosen)
            return false;

        worker.Stage = stage;
        worker.Target = chosen;
        _visitors.SetMoveTarget(uid, chosen);
        return true;

        void Consider(EntityUid dirt, WorkStage work, float extra)
        {
            if (!place.TryDistance(EntityManager, Transform(dirt).Coordinates, out var distance)
                || distance + extra >= near
                || IsSkipped(worker, dirt)
                || IsTaken(uid, dirt)
                || !IsReachable(reach, dirt))
                return;

            near = distance + extra;
            best = dirt;
            stage = work;
        }
    }

    private bool IsLitter(EntityUid item)
    {
        if (!HasComp<SpaceGarbageComponent>(item) && !_tags.HasTag(item, TrashTag) || !_needs.IsLoose(item) || HasComp<StorageComponent>(item))
            return false;

        var id = MetaData(item).EntityPrototype?.ID ?? string.Empty;
        foreach (var dish in Dishes)
        {
            if (id.StartsWith(dish, StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    private bool IsUnderShower(EntityUid puddle)
    {
        foreach (var shower in _lookup.GetEntitiesInRange<ShowerComponent>(Transform(puddle).Coordinates, 1f))
        {
            if (shower.Comp.On)
                return true;
        }

        return false;
    }

    private VisitorStep PickStep(EntityUid uid, CallWorkerComponent worker)
    {
        if (worker.Target is not { } litter)
            return VisitorStep.Failed;

        // Somebody else was faster.
        if (TerminatingOrDeleted(litter) || !_needs.IsLoose(litter))
        {
            Finish(uid);
            return VisitorStep.Done;
        }

        if (!_transform.InRange(uid, litter, WorkReach))
            return VisitorStep.Failed;

        Face(uid, litter);
        if (IsBusy(uid, worker, 0.8f))
            return VisitorStep.Running;

        var bag = TrashBag(uid);
        var picked = 0;
        foreach (var item in _lookup.GetEntitiesInRange<ItemComponent>(Transform(litter).Coordinates, SweepRange, LookupFlags.Uncontained))
        {
            if (!IsLitter(item) || !_transform.InRange(uid, item.Owner, WorkReach + 1f))
                continue;

            if (!_storage.Insert(bag, item, out _, playSound: picked == 0))
            {
                // A full bag is tied up, and a new one is opened. Nobody wants the old one back.
                EmptyBag(bag);
                if (!_storage.Insert(bag, item, out _, playSound: picked == 0))
                    continue;
            }

            picked++;
        }

        if (picked == 0)
            return VisitorStep.Failed;

        _persona.Gesture(uid, "work-clean");
        _debug.LogAction(uid, "worker-clean", bag, $"picked={picked}");
        Finish(uid);
        return VisitorStep.Done;
    }

    private EntityUid TrashBag(EntityUid uid)
    {
        if (_inventory.TryFind(uid, item => _tags.HasTag(item, BagTag), out var bag))
            return bag;

        bag = Spawn(NewBag, Transform(uid).Coordinates);
        _inventory.TryHold(uid, bag);
        return bag;
    }

    private void EmptyBag(EntityUid bag)
    {
        if (!TryComp<StorageComponent>(bag, out var storage))
            return;

        foreach (var item in new List<EntityUid>(storage.Container.ContainedEntities))
        {
            QueueDel(item);
            _containers.Remove(item, storage.Container, force: true);
        }
    }

    private VisitorStep MopStep(EntityUid uid, CallWorkerComponent worker)
    {
        if (worker.Target is not { } puddle)
            return VisitorStep.Failed;

        if (TerminatingOrDeleted(puddle))
        {
            Finish(uid);
            return VisitorStep.Done;
        }

        if (!_transform.InRange(uid, puddle, WorkReach))
            return VisitorStep.Failed;

        Face(uid, puddle);
        if (IsBusy(uid, worker, 1.8f, "work-mop"))
            return VisitorStep.Running;

        var spot = Transform(puddle).Coordinates;
        _audio.PlayPvs(MopSound, spot, AudioParams.Default.WithVolume(-5f).WithVariation(0.15f));
        Spawn(Sparkle, spot);
        QueueDel(puddle);
        Finish(uid);
        return VisitorStep.Done;
    }

    /// <summary>
    /// The lines a player can say to a worker. Everything a guest is asked about has no place here.
    /// </summary>
    public List<string> ListOptions(EntityUid uid, EntityUid user)
    {
        var list = new List<string> { "work-about" };
        if (!TryComp<CallWorkerComponent>(uid, out var worker))
            return list;

        switch (worker.Role)
        {
            case StationCallRole.Pizza when !worker.Served.Contains(user):
                list.Add("work-pizza");
                break;
            case StationCallRole.Santa when !worker.Served.Contains(user):
                list.Add("work-present");
                break;
            case StationCallRole.Maid:
                list.Add(worker.Client == user ? "work-enough" : "work-intimate");
                break;
        }

        list.Add("bye");
        return list;
    }

    public string Greeting(EntityUid uid)
    {
        return $"work-hello-{(CompOrNull<CallWorkerComponent>(uid)?.Role ?? StationCallRole.Janitor).ToString().ToLowerInvariant()}";
    }

    /// <returns>True when the talk is over after that.</returns>
    public bool Act(Entity<StationVisitorComponent> ent, EntityUid user, string action)
    {
        if (!TryComp<CallWorkerComponent>(ent, out var worker))
            return true;

        switch (action)
        {
            case "work-about":
                _speech.Answer(ent, $"work-about-{worker.Role.ToString().ToLowerInvariant()}", user);
                return false;
            case "work-pizza" or "work-present":
                GiveToPlayer(ent, worker, user);
                return false;
            case "work-intimate":
                return TakeClient(ent, worker, user);
            case "work-enough":
                _speech.Answer(ent, "work-client-bye", user);
                DropClient(ent, worker);
                return true;
            default:
                _speech.Answer(ent, "work-bye", user);
                return true;
        }
    }

    private void GiveToPlayer(EntityUid uid, CallWorkerComponent worker, EntityUid user)
    {
        if (!worker.Served.Add(user))
        {
            _speech.Answer(uid, "work-only-once", user);
            return;
        }

        var place = Transform(user).Coordinates;
        if (worker.Role == StationCallRole.Santa)
        {
            _hands.PickupOrDrop(user, Spawn(Present, place));
            _speech.Answer(uid, "work-give-santa", user);
        }
        else
        {
            _hands.PickupOrDrop(user, Spawn(PizzaBox, place));
            _hands.PickupOrDrop(user, Spawn(Cola, place));
            _speech.Answer(uid, "work-give-pizza", user);
        }

        _debug.LogAction(uid, "worker-deliver", user, $"{worker.Role} player");
    }

    /// <summary>
    /// The maid agrees only when both sides are open to it, by the same rule as everywhere else. Then she follows the client,
    /// and the usual interaction window does the rest.
    /// </summary>
    private bool TakeClient(Entity<StationVisitorComponent> ent, CallWorkerComponent worker, EntityUid user)
    {
        if (!_social.CanTakePartInSex(ent) || !_social.CanTakePartInSex(user))
        {
            _speech.Answer(ent, "work-client-no", user);
            return false;
        }

        if (worker.Client != null)
        {
            _speech.Answer(ent, "work-client-busy", user);
            return false;
        }

        Finish(ent);
        worker.Client = user;
        worker.ClientUntil = _timing.CurTime + ClientTime;
        _social.Thank(ent, user, ClientThanks, "talk");
        ent.Comp.FollowTarget = user;
        ent.Comp.TravelTarget = null;
        _visitors.SyncVisitor(ent);
        _speech.Answer(ent, "work-client-yes", user);
        _debug.LogAction(ent, "worker-client", user);
        return true;
    }

    private void UpdateClient(Entity<StationVisitorComponent> ent, CallWorkerComponent worker)
    {
        if (worker.Client is not { } client)
            return;

        // Nobody is sent away in the middle.
        if (_social.IsHeld(ent) || !TerminatingOrDeleted(client) && _mobState.IsAlive(client) && _timing.CurTime < worker.ClientUntil && ent.Comp.FollowTarget == client)
            return;

        DropClient(ent, worker);
    }

    private void DropClient(Entity<StationVisitorComponent> ent, CallWorkerComponent worker)
    {
        worker.Client = null;
        ent.Comp.FollowTarget = null;
        _visitors.SyncVisitor(ent);
    }
}

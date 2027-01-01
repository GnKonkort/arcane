using Content.Server._Citadel.NPC;
using Content.Server.Nutrition.Components;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Nutrition.Components;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Containers;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// What a visitor does with a gift: opens the box, cuts the pizza with the knife from it, eats a slice or two, drinks the
/// cola, and puts the rest back. A present is unwrapped and put away.
/// </summary>
public sealed class StationVisitorTreatSystem : EntitySystem
{
    private const int MostSlices = 2;
    private const float Around = 2.5f;
    private const float CutTime = 8f;

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;
    [Dependency] private readonly StationVisitorPersonaSystem _persona = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;

    public bool IsTreated(EntityUid uid)
    {
        return HasComp<StationVisitorTreatComponent>(uid);
    }

    public void GivePizza(EntityUid uid, EntityUid box, EntityUid drink)
    {
        var treat = EnsureComp<StationVisitorTreatComponent>(uid);
        treat.Stage = TreatStage.Open;
        treat.Box = box;
        treat.Drink = drink;
        _inventory.TryPickupLoose(uid, drink);
        _inventory.TryPickupLoose(uid, box);
        Thank(uid, "treat-thanks");
    }

    public void GivePresent(EntityUid uid, EntityUid present)
    {
        var treat = EnsureComp<StationVisitorTreatComponent>(uid);
        treat.Stage = TreatStage.Unwrap;
        treat.Present = present;
        _inventory.TryPickupLoose(uid, present);
        Thank(uid, "treat-thanks");
    }

    private void Thank(EntityUid uid, string context)
    {
        _speech.SayLater(uid, context, _random.NextFloat(1.5f, 3f), urgent: true);
        _persona.Feel(uid, "treated", 15, 15f);
    }

    public bool WantsTreat(EntityUid uid)
    {
        return HasComp<StationVisitorTreatComponent>(uid);
    }

    /// <summary>
    /// Everything is done on the spot.
    /// </summary>
    public bool FindTreat(EntityUid uid)
    {
        return HasComp<StationVisitorTreatComponent>(uid);
    }

    public VisitorStep TreatStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorTreatComponent>(uid, out var treat))
            return VisitorStep.Done;

        switch (treat.Stage)
        {
            case TreatStage.Unwrap:
                return Unwrap(uid, treat);
            case TreatStage.Open:
                return Open(uid, treat);
            case TreatStage.Cut:
                return Cut(uid, treat);
            case TreatStage.Eat:
                return Eat(uid, treat);
            case TreatStage.Drink:
                treat.Stage = TreatStage.Tidy;
                if (treat.Drink is { } drink && !TerminatingOrDeleted(drink) && IsNear(uid, drink))
                    _needs.Serve(uid, drink);
                return VisitorStep.Done;
            default:
                return Tidy(uid, treat);
        }
    }

    /// <summary>
    /// Something more important came up. The gift stays with the visitor, and the slices stay where they are.
    /// </summary>
    public void StopTreat(EntityUid uid, bool failed)
    {
        if (!TryComp<StationVisitorTreatComponent>(uid, out var treat))
            return;

        treat.Until = null;
        if (!failed)
            return;

        _debug.LogAction(uid, "treat-failed", treat.Box ?? treat.Present, $"{treat.Stage}");
        DropKnife(uid, treat);
        RemCompDeferred<StationVisitorTreatComponent>(uid);
    }

    private VisitorStep Unwrap(EntityUid uid, StationVisitorTreatComponent treat)
    {
        if (treat.Present is not { } present || TerminatingOrDeleted(present) || !IsNear(uid, present))
            return VisitorStep.Failed;

        if (IsBusy(uid, treat, 3f, "treat-unwrap"))
            return VisitorStep.Running;

        if (!_inventory.TryBringToHand(uid, present))
            return VisitorStep.Failed;

        _interaction.UseInHandInteraction(uid, present, checkCanUse: false, checkCanInteract: false);
        _inventory.StowHeldItems(uid);
        _persona.Sound(uid, "Laugh");
        _debug.LogAction(uid, "treat-present");
        RemCompDeferred<StationVisitorTreatComponent>(uid);
        return VisitorStep.Done;
    }

    private VisitorStep Open(EntityUid uid, StationVisitorTreatComponent treat)
    {
        if (treat.Box is not { } box || TerminatingOrDeleted(box) || !IsNear(uid, box) || !TryComp<StorageComponent>(box, out var storage))
            return VisitorStep.Failed;

        if (IsBusy(uid, treat, 2f, "treat-open"))
            return VisitorStep.Running;

        LayDown(uid, box);
        foreach (var item in new List<EntityUid>(storage.Container.ContainedEntities))
        {
            if (HasComp<SliceableFoodComponent>(item) && treat.Pizza == null)
                treat.Pizza = item;
            else if (HasComp<UtensilComponent>(item) && treat.Knife == null)
                treat.Knife = item;
            else
                continue;

            _containers.Remove(item, storage.Container, force: true);
            _transform.SetCoordinates(item, Transform(uid).Coordinates);
        }

        if (treat.Pizza is not { } pizza || treat.Knife is not { } knife || !TryComp<SliceableFoodComponent>(pizza, out var whole) || whole.Slice is not { } slice)
            return VisitorStep.Failed;

        treat.Slice = slice;
        if (!_inventory.TryPickupLoose(uid, knife) || !_inventory.TryBringToHand(uid, knife))
            return VisitorStep.Failed;

        treat.Stage = TreatStage.Cut;
        treat.Until = null;
        return VisitorStep.Done;
    }

    private VisitorStep Cut(EntityUid uid, StationVisitorTreatComponent treat)
    {
        if (treat.Pizza is not { } pizza || TerminatingOrDeleted(pizza))
        {
            DropKnife(uid, treat);
            treat.Until = null;
            treat.Stage = TreatStage.Eat;
            return VisitorStep.Done;
        }

        if (treat.Until is { } until)
            return _timing.CurTime < until ? VisitorStep.Running : VisitorStep.Failed;

        if (treat.Knife is not { } knife || !_inventory.IsHolding(uid, knife) || !IsNear(uid, pizza))
            return VisitorStep.Failed;

        treat.Until = _timing.CurTime + TimeSpan.FromSeconds(CutTime);
        _persona.Gesture(uid, "treat-cut");
        _interaction.InteractUsing(uid, knife, pizza, Transform(pizza).Coordinates);
        return VisitorStep.Running;
    }

    /// <summary>
    /// The meal itself is the usual one, so a slice that the visitor cannot eat is put away as always.
    /// </summary>
    private VisitorStep Eat(EntityUid uid, StationVisitorTreatComponent treat)
    {
        // The slices still roll over the floor.
        if (IsBusy(uid, treat, 1f))
            return VisitorStep.Running;

        if (treat.Eaten >= MostSlices || FindSlice(uid, treat) is not { } slice || !_inventory.TryPickupLoose(uid, slice) || !_needs.Serve(uid, slice))
        {
            treat.Stage = TreatStage.Drink;
            return VisitorStep.Done;
        }

        treat.Eaten++;
        return VisitorStep.Done;
    }

    private VisitorStep Tidy(EntityUid uid, StationVisitorTreatComponent treat)
    {
        if (treat.Box is { } box && !TerminatingOrDeleted(box) && IsNear(uid, box))
        {
            while (FindSlice(uid, treat) is { } slice && _storage.Insert(box, slice, out _, playSound: false))
            {
            }

            if (treat.Knife is { } knife && !TerminatingOrDeleted(knife) && IsNear(uid, knife))
                _storage.Insert(box, knife, out _, playSound: false);
        }

        _debug.LogAction(uid, "treat-pizza", treat.Box, $"slices={treat.Eaten}");
        RemCompDeferred<StationVisitorTreatComponent>(uid);
        return VisitorStep.Done;
    }

    private EntityUid? FindSlice(EntityUid uid, StationVisitorTreatComponent treat)
    {
        foreach (var item in _lookup.GetEntitiesInRange<ItemComponent>(Transform(uid).Coordinates, Around, LookupFlags.Uncontained))
        {
            if (MetaData(item).EntityPrototype?.ID == treat.Slice && _needs.IsLoose(item))
                return item;
        }

        return null;
    }

    private bool IsNear(EntityUid uid, EntityUid item)
    {
        return _inventory.IsWornOrCarried(uid, item) || _needs.IsLoose(item) && _transform.InRange(uid, item, Around);
    }

    private void DropKnife(EntityUid uid, StationVisitorTreatComponent treat)
    {
        if (treat.Knife is { } knife && !TerminatingOrDeleted(knife) && _inventory.IsWornOrCarried(uid, knife))
            LayDown(uid, knife);
    }

    private void LayDown(EntityUid uid, EntityUid item)
    {
        if (_inventory.TryPutDown(uid, item))
            return;

        _inventory.Free(item);
        _transform.SetCoordinates(item, Transform(uid).Coordinates);
    }

    private bool IsBusy(EntityUid uid, StationVisitorTreatComponent treat, float seconds, string? gesture = null)
    {
        if (treat.Until is { } until)
        {
            if (_timing.CurTime < until)
                return true;

            treat.Until = null;
            return false;
        }

        treat.Until = _timing.CurTime + TimeSpan.FromSeconds(seconds);
        if (gesture != null)
            _persona.Gesture(uid, gesture);
        return true;
    }
}

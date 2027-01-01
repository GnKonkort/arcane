using Content.Shared._Arcane.Body.Part;
using Content.Shared._Arcane.ERP;
using Content.Shared._Arcane.ERP.Clothing;
using Content.Shared._Arcane.ERP.OrgansAppearance;
using Content.Shared._Arcane.ErpPanel.Requirements;
using Content.Shared._Citadel.ERP;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Atmos.Components;
using Content.Shared.Clothing.Components;
using Content.Shared.Foldable;
using Content.Shared.Humanoid;
using Content.Shared.Tag;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Visitors undress by the rules players have: an open fly and no underwear for the groin, a jacket pulled down and no bra for the chest.
/// </summary>
public sealed partial class StationVisitorSocialSystem
{
    private const string RideResponse = "CockSelfFuck";

    private static readonly string[] SexActions =
    [
        "HugShoulders", "KissLips", "PussyFingering", "PussyLicking", "TargetCockFap", "CockBlowjob", "CockPussyFuck", "BoobsMassage", "BoobsSqueeze",
    ];

    private static readonly ExposedBodyPartRequirement GroinExposed = new() { Part = ErpBodyPartType.Groin };
    private static readonly ExposedBodyPartRequirement ChestExposed = new() { Part = ErpBodyPartType.Chest };

    [Dependency] private readonly FoldableSystem _foldable = default!;
    [Dependency] private readonly TagSystem _tags = default!;

    public bool HasBreasts(EntityUid uid)
    {
        return ErpJumpsuitDisplacement.TryGetBreastSize(CompOrNull<ErpOrganVisualsComponent>(uid), out _);
    }

    /// <summary>
    /// Takes off one piece that covers the part. Done means that nothing covers it, and Failed that the visitor cannot bare it.
    /// </summary>
    public VisitorStep Uncover(EntityUid uid, StationVisitorSocialComponent social, ErpBodyPartType part)
    {
        var exposed = part == ErpBodyPartType.Chest ? ChestExposed : GroinExposed;
        if (exposed.IsAvailable(uid, EntityManager))
            return VisitorStep.Done;

        if ((part == ErpBodyPartType.Chest ? BareChest(uid, social) : BareGroin(uid, social)) is not { } piece)
            return VisitorStep.Failed;

        _persona.Gesture(uid, "undress-" + piece);
        return VisitorStep.Running;
    }

    /// <summary>
    /// The next piece of clothing in the way of a partner. False when there is none left.
    /// </summary>
    private bool UncoverFor(EntityUid uid, StationVisitorSocialComponent social)
    {
        return Uncover(uid, social, ErpBodyPartType.Groin) == VisitorStep.Running
            || HasBreasts(uid) && Uncover(uid, social, ErpBodyPartType.Chest) == VisitorStep.Running;
    }

    /// <summary>
    /// Puts everything back in order.
    /// </summary>
    public void CoverUp(EntityUid uid, StationVisitorSocialComponent social)
    {
        if (social.StoredClothes.Count > 0)
            RestoreClothes(uid, social);
        else
            FastenSuit(uid, social);
    }

    private string? BareGroin(EntityUid uid, StationVisitorSocialComponent social)
    {
        if (_inventory.TryGetSlotEntity(uid, "outerClothing", out var outer) && ErpOuterClothing.BlocksGroinErp(outer.Value, EntityManager, _proto, _tags))
            return TakeOff(uid, social, "outerClothing") ? "outer" : null;

        if (_inventory.TryGetSlotEntity(uid, "jumpsuit", out var suit) && _fly.TrySetOpen(suit.Value, true))
        {
            social.OpenedFly = true;
            return "fly";
        }

        if (TakeOff(uid, social, "underwear"))
            return "underwear";

        if (TakeOff(uid, social, "groin"))
            return "underwear";

        return TakeOff(uid, social, "jumpsuit") ? "suit" : null;
    }

    private string? BareChest(EntityUid uid, StationVisitorSocialComponent social)
    {
        if (_inventory.TryGetSlotEntity(uid, "outerClothing", out _))
            return TakeOff(uid, social, "outerClothing") ? "outer" : null;

        if (_inventory.TryGetSlotEntity(uid, "jumpsuit", out var suit) && !ErpJumpsuitDisplacement.IsPulledToWaist(suit.Value, EntityManager))
        {
            if (HasComp<FoldableClothingComponent>(suit) && TryComp<FoldableComponent>(suit, out var fold) && _foldable.TrySetFolded(suit.Value, fold, true, uid))
            {
                social.PulledDown = true;
                return "jacket";
            }

            return TakeOff(uid, social, "jumpsuit") ? "suit" : null;
        }

        return TakeOff(uid, social, "undershirt") ? "bra" : null;
    }

    private bool TakeOff(EntityUid uid, StationVisitorSocialComponent social, string slot)
    {
        if (!_inventory.TryGetSlotEntity(uid, slot, out var item) || HasComp<CondomComponent>(item))
            return false;

        // A plasmaman burns without its suit, and a tank on a coat is somebody's air.
        if (slot is "jumpsuit" or "outerClothing" && CompOrNull<HumanoidAppearanceComponent>(uid)?.Species == "Plasmaman")
            return false;

        if (slot == "outerClothing" && _inventory.TryGetSlotEntity(uid, "suitstorage", out var tank) && HasComp<GasTankComponent>(tank))
            return false;

        UnequipSlot(uid, social, slot);
        return !_inventory.TryGetSlotEntity(uid, slot, out _);
    }

    private void FastenSuit(EntityUid uid, StationVisitorSocialComponent social)
    {
        if (_inventory.TryGetSlotEntity(uid, "jumpsuit", out var suit))
        {
            if (social.OpenedFly)
                _fly.TrySetOpen(suit.Value, false);
            if (social.PulledDown && TryComp<FoldableComponent>(suit, out var fold) && fold.IsFolded)
                _foldable.TrySetFolded(suit.Value, fold, false, uid);
        }

        social.OpenedFly = false;
        social.PulledDown = false;
    }
}

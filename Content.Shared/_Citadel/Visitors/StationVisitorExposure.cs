using Content.Shared._Arcane.ERP.Clothing;
using Content.Shared._Arcane.ERP.OrgansAppearance;
using Content.Shared._Arcane.ERP.Preferences;
using Content.Shared._Arcane.ErpPanel.Requirements;
using Content.Shared._Arcane.Body.Part;

namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Whether another person can see genitals or breasts through clothing.
/// An open fly uncovers the groin. A missing bra or undershirt uncovers breasts once the jacket is off.
/// </summary>
public static class StationVisitorExposure
{
    public static bool GenitalsVisible(EntityUid uid, IEntityManager entities)
    {
        var groin = new ExposedBodyPartRequirement { Part = ErpBodyPartType.Groin };
        return groin.IsAvailable(uid, entities) && HasGenitals(uid, entities);
    }

    public static bool BreastsVisible(EntityUid uid, IEntityManager entities)
    {
        if (!entities.TryGetComponent(uid, out ErpOrganVisualsComponent? visuals)
            || !ErpJumpsuitDisplacement.TryGetBreastSize(visuals, out _))
            return false;

        var chest = new ExposedBodyPartRequirement { Part = ErpBodyPartType.Chest };
        return chest.IsAvailable(uid, entities);
    }

    public static bool IntimateVisible(EntityUid uid, IEntityManager entities)
    {
        return GenitalsVisible(uid, entities) || BreastsVisible(uid, entities);
    }

    private static bool HasGenitals(EntityUid uid, IEntityManager entities)
    {
        if (!entities.TryGetComponent(uid, out ErpOrganVisualsComponent? visuals))
            return true;

        return visuals.Organs.ContainsKey(ErpOrganSlots.Penis)
            || visuals.Organs.ContainsKey(ErpOrganSlots.Vagina);
    }
}

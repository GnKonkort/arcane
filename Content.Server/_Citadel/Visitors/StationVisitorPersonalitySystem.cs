using System.Linq;
using Content.Server._Citadel.NPC;
using Content.Server.Decals;
using Content.Shared._Arcane.ErpPanel;
using Content.Shared._Arcane.ERP;
using Content.Shared._Arcane.ERP.OrgansAppearance;
using Content.Shared._Arcane.ERP.Preferences;
using Content.Shared._Citadel.ERP;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Examine;
using Content.Shared.Ghost;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Paper;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using System.Numerics;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Visitor character, traits, exposure reactions, and personal item use.
/// </summary>
public sealed partial class StationVisitorPersonalitySystem : EntitySystem
{
    private static readonly string[] Graffiti = ["Blasto", "Clandestine", "Cyber", "Diablo", "Donk", "Gene"];
    private const float PrivacyRange = 10f;

    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly DecalSystem _decals = default!;
    [Dependency] private readonly NpcInventorySystem _inventory = default!;
    [Dependency] private readonly InventorySystem _worn = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly StomachSystem _stomach = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly SharedErpPanelSystem _erp = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly StationVisitorMindSystem _mind = default!;

    public void InitializeVisitor(EntityUid uid, string jobId)
    {
        var social = EnsureComp<StationVisitorSocialComponent>(uid);
        social.Character = PickCharacter(jobId);
        social.Traits = PickTraits(jobId);
        social.Horny = StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Horny);
        social.NextPersonality = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(6f, 14f));
    }

    public void Restore(EntityUid uid, StationVisitorArchiveEntry entry)
    {
        var social = EnsureComp<StationVisitorSocialComponent>(uid);
        social.Character = entry.Character;
        social.Traits = entry.Traits;
        social.Horny = entry.Horny || StationVisitorPersonality.Has(entry.Traits, StationVisitorTrait.Horny);
        social.NextPersonality = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(6f, 14f));
    }

    public bool IsBusy(EntityUid uid)
    {
        return TryComp<StationVisitorSocialComponent>(uid, out var social)
            && (social.FleeUntil > _timing.CurTime || social.PersonalityTarget != null);
    }

    public string[] PreferredBeacons(EntityUid uid, StationVisitorSocialComponent social)
    {
        if (TryComp<HumanoidAppearanceComponent>(uid, out var humanoid))
        {
            if (humanoid.Species == "Diona")
                return ["station-beacon-botany"];
            if (humanoid.Species == "Vox")
                return ["station-beacon-service", "station-beacon-library"];
            if (humanoid.Species == "Reptilian")
                return ["station-beacon-bar", "station-beacon-dorms"];
        }

        if (StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Alcoholic))
            return ["station-beacon-bar"];
        if (StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Bookworm) || social.Character == StationVisitorCharacter.Shy)
            return ["station-beacon-library", "station-beacon-chapel"];
        if (social.Character == StationVisitorCharacter.Lively)
            return ["station-beacon-theater", "station-beacon-bar", "station-beacon-service"];
        if (social.Character == StationVisitorCharacter.Aggressive)
            return ["station-beacon-bar", "station-beacon-theater"];
        if (social.Character == StationVisitorCharacter.Calm)
            return ["station-beacon-chapel", "station-beacon-library", "station-beacon-dorms"];
        if (social.Character == StationVisitorCharacter.Curious)
            return ["station-beacon-library", "station-beacon-botany", "station-beacon-service"];
        return ["station-beacon-bar", "station-beacon-kitchen", "station-beacon-service"];
    }

    public string Line(StationVisitorSocialComponent social, string kind, int variants = 2)
    {
        var pick = variants <= 1 ? 1 : _random.Next(1, variants + 1);
        return Loc.GetString($"station-visitor-{StationVisitorPersonality.Key(social.Character)}-{kind}-{pick}");
    }

    public string ExposureLine(StationVisitorSocialComponent social, bool genitals)
    {
        if (social.Horny)
            return Loc.GetString(genitals ? "station-visitor-horny-genitals" : "station-visitor-horny-breasts");

        return Line(social, genitals ? "genitals" : "breasts");
    }

    public float Interest(EntityUid item, StationVisitorSocialComponent social)
    {
        if (IsAlcohol(item))
            return StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Alcoholic) ? 1f : 0.15f;

        if (HasComp<PaperComponent>(item))
            return StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Bookworm) || social.Character == StationVisitorCharacter.Shy
                ? 0.9f
                : 0.25f;

        if (social.Character == StationVisitorCharacter.Curious)
            return 0.55f;

        if (social.Character == StationVisitorCharacter.Cheerful && HasComp<EdibleComponent>(item))
            return 0.4f;

        return social.Character == StationVisitorCharacter.Shy ? 0.05f : 0.12f;
    }

    private StationVisitorCharacter PickCharacter(string jobId)
    {
        if (jobId == "Librarian")
            return StationVisitorCharacter.Shy;

        var values = Enum.GetValues<StationVisitorCharacter>();
        return values[_random.Next(values.Length)];
    }

    private StationVisitorTrait PickTraits(string jobId)
    {
        var traits = StationVisitorTrait.None;
        if (_random.Prob(0.18f))
            traits |= StationVisitorTrait.Horny;
        if (_random.Prob(0.12f))
            traits |= StationVisitorTrait.Alcoholic;
        if (jobId == "Librarian" || _random.Prob(0.1f))
            traits |= StationVisitorTrait.Bookworm;
        return traits;
    }

    private bool TryFleeExposure(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (social.Character != StationVisitorCharacter.Shy || social.Horny)
            return social.FleeUntil > _timing.CurTime && visitor.TravelTarget != null;

        if (social.FleeUntil > _timing.CurTime)
            return visitor.TravelTarget != null;

        foreach (var other in _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(xform.Coordinates, 7f))
        {
            if (other.Owner == uid || !_mobState.IsAlive(other))
                continue;
            if (!CanSee(uid, xform, other.Owner))
                continue;
            if (!StationVisitorExposure.IntimateVisible(other.Owner, EntityManager))
                continue;

            var away = xform.Coordinates.Offset(_random.NextVector2(4f, 7f));
            visitor.TravelTarget = away;
            social.FleeUntil = _timing.CurTime + TimeSpan.FromSeconds(16);
            _mind.TryAmbientSpeak(uid, Line(social, "flee"));
            return true;
        }

        return false;
    }

    private bool ContinuePending(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, EntityUid target)
    {
        if (!_transform.InRange(uid, target, 1.6f))
        {
            visitor.TravelTarget = Transform(target).Coordinates;
            return true;
        }

        visitor.TravelTarget = null;
        social.PersonalityTarget = null;
        if (_inventory.TryPickupLoose(uid, target))
        {
            if (IsAlcohol(target) && StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Alcoholic))
                TryDrink(uid, target);
            else
                _inventory.TryStow(uid, target);
        }

        return true;
    }

    private bool TryGraffiti(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform)
    {
        var decal = _random.Pick(Graffiti);
        var spot = xform.Coordinates.Offset(new Vector2(-0.5f, -0.5f));
        if (!_decals.TryAddDecal(decal, spot, out _, Color.FromHex("#3a3a3a"), cleanable: true))
            return false;

        visitor.TravelTarget = null;
        return true;
    }

    private void TryCollectItems(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (!_inventory.HasFreeCarry(uid))
            return;

        EntityUid? best = null;
        var bestScore = 0.2f;
        foreach (var item in _lookup.GetEntitiesInRange(xform.Coordinates, 4f, LookupFlags.Uncontained))
        {
            if (!HasComp<Content.Shared.Item.ItemComponent>(item) || item == uid)
                continue;

            var score = Interest(item, social);
            if (score <= bestScore)
                continue;

            bestScore = score;
            best = item;
        }

        if (best == null || !_random.Prob(Math.Clamp(bestScore, 0.15f, 0.85f)))
            return;

        social.PersonalityTarget = best;
        visitor.TravelTarget = Transform(best.Value).Coordinates;
    }

    private bool TryAlcohol(EntityUid uid, StationVisitorComponent visitor, StationVisitorSocialComponent social, TransformComponent xform)
    {
        TryComp<StationVisitorNeedsComponent>(uid, out var needs);
        if (_inventory.TryFind(uid, item => IsAlcohol(item) && (needs == null || !needs.RefusedItems.Contains(item)), out var held))
        {
            if (_inventory.TryBringToHand(uid, held) && TryDrink(uid, held))
                return true;

            needs?.RefusedItems.Add(held);
            if (_inventory.IsHolding(uid, held))
                _inventory.TryStow(uid, held);
            return false;
        }

        foreach (var item in _lookup.GetEntitiesInRange(xform.Coordinates, 8f, LookupFlags.Uncontained))
        {
            if (!IsAlcohol(item))
                continue;

            social.PersonalityTarget = item;
            visitor.TravelTarget = Transform(item).Coordinates;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Deliberate reaction of a horny witness to an intimate act nearby, so this skips the privacy check.
    /// </summary>
    public bool TryWatchMasturbate(EntityUid uid, StationVisitorComponent visitor)
    {
        return TryMasturbate(uid, visitor);
    }

    /// <summary>
    /// True when no player, other visitor, or other person stands nearby with a clear line of sight to this visitor.
    /// </summary>
    private bool IsAlone(EntityUid uid, TransformComponent xform)
    {
        return IsPrivate(uid, _transform.GetMapCoordinates(uid, xform));
    }

    /// <summary>
    /// True when nobody other than the visitor and their partner can see the given place.
    /// </summary>
    public bool IsPrivate(EntityUid uid, MapCoordinates here, EntityUid? partner = null)
    {
        var actors = EntityQueryEnumerator<ActorComponent, TransformComponent>();
        while (actors.MoveNext(out var other, out _, out var otherXform))
        {
            if (other != partner && Watches(uid, here, other, otherXform))
                return false;
        }

        var visitors = EntityQueryEnumerator<StationVisitorComponent, TransformComponent>();
        while (visitors.MoveNext(out var other, out _, out var otherXform))
        {
            if (other != partner && Watches(uid, here, other, otherXform))
                return false;
        }

        foreach (var other in _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(here, PrivacyRange, LookupFlags.Uncontained))
        {
            if (other.Owner != partner && Watches(uid, here, other.Owner, Transform(other.Owner)))
                return false;
        }

        return true;
    }

    private bool Watches(EntityUid uid, MapCoordinates here, EntityUid other, TransformComponent otherXform)
    {
        if (other == uid || otherXform.MapID != here.MapId || HasComp<GhostComponent>(other))
            return false;

        if (TryComp<MobStateComponent>(other, out var mob))
        {
            if (!_mobState.IsAlive(other, mob))
                return false;
        }
        else if (!HasComp<ActorComponent>(other))
        {
            return false;
        }

        var there = _transform.GetMapCoordinates(other, otherXform);
        return _examine.InRangeUnOccluded(there, here, PrivacyRange, null);
    }

    private bool TryMasturbate(EntityUid uid, StationVisitorComponent visitor)
    {
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) || humanoid.Age < 21)
            return false;

        if (TryComp<ErpStatusComponent>(uid, out var status) && status.Preference == ErpPreference.No)
            return false;

        if (_worn.TryGetSlotEntity(uid, "jumpsuit", out var suit) && TryComp<ErpJumpsuitFlyComponent>(suit, out var fly) && !fly.Open)
        {
            fly.Open = true;
            Dirty(suit.Value, fly);
        }

        if (!StationVisitorExposure.GenitalsVisible(uid, EntityManager))
            return false;

        var action = "CockFap";
        if (TryComp<ErpOrganVisualsComponent>(uid, out var organs) && organs.Organs.ContainsKey(ErpOrganSlots.Vagina) && !organs.Organs.ContainsKey(ErpOrganSlots.Penis))
            action = "PussyFingering";

        if (!_erp.TryProccessForcedInteraction(uid, uid, action))
            return false;

        visitor.TravelTarget = null;
        return true;
    }

    private bool TryDrink(EntityUid uid, EntityUid drink)
    {
        if (!TryComp<EdibleComponent>(drink, out var edible) || edible.Edible != IngestionSystem.Drink)
            return false;

        if (!_solutions.TryGetSolution(drink, edible.Solution, out var soln, out var solution) || solution.Volume <= 0)
            return false;

        var taken = _solutions.SplitSolution(soln.Value, solution.Volume);
        if (!_body.TryGetBodyOrganEntityComps<StomachComponent>(uid, out var stomachs))
        {
            _solutions.TryAddSolution(soln.Value, taken);
            return false;
        }

        foreach (var stomach in stomachs)
        {
            if (_stomach.TryTransferSolution(stomach.Owner, taken, stomach.Comp1))
                return true;
        }

        _solutions.TryAddSolution(soln.Value, taken);
        return false;
    }

    public bool IsAlcohol(EntityUid item)
    {
        if (!TryComp<EdibleComponent>(item, out var edible) || edible.Edible != IngestionSystem.Drink)
            return false;

        if (!_solutions.TryGetSolution(item, edible.Solution, out _, out var solution))
            return false;

        foreach (var reagent in solution.Contents)
        {
            if (_proto.TryIndex<ReagentPrototype>(reagent.Reagent.Prototype, out var proto) && proto.Group == "AlcoholicDrinks")
                return true;
        }

        return false;
    }

    private bool CanSee(EntityUid viewer, TransformComponent viewerXform, EntityUid target)
    {
        var targetXform = Transform(target);
        if (viewerXform.MapID != targetXform.MapID)
            return false;

        return _examine.InRangeUnOccluded(viewer, target, 7f);
    }
}

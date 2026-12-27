using System.Numerics;
using Content.Client.Inventory;
using Content.Shared._Arcane.ERP;
using Content.Shared._Arcane.ERP.Clothing;
using Content.Shared._Arcane.ERP.Organs;
using Content.Shared._Arcane.ERP.OrgansAppearance;
using Content.Shared._Arcane.ERP.Preferences;
using Content.Shared.Clothing.Components;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Tag;
using Content.Shared._Citadel.ERP;
using Robust.Client.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._Arcane.ERP.OrgansAppearance;

public sealed class ErpOrganVisualsSystem : EntitySystem
{
    private const string BreastLayerKey = "erp_breasts";
    private const string BreastLeftLayerKey = "erp_breasts_L";
    private const string BreastRightLayerKey = "erp_breasts_R";

    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IComponentFactory _componentFactory = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly TagSystem _tag = default!;

    private readonly Dictionary<(string slot, string species), ErpOrganVisualPrototype> _speciesLookup = new();
    private readonly Dictionary<string, ErpOrganVisualPrototype> _fallbackLookup = new();
    private readonly Dictionary<string, string> _slotToLayerKey = new();
    private readonly Dictionary<string, int> _slotDrawOrder = new();
    private readonly List<string> _orderedSlots = new();
    private readonly Dictionary<EntityUid, ErpOrganPreferences> _previewPrefs = new();
    // модифицированно Citadel
    private readonly Dictionary<EntityUid, (ArousalPhase Phase, bool ForceErect)> _shownErection = new();
    private ArousalSystem _arousal = default!;

    public override void Initialize()
    {
        base.Initialize();

        BuildLookupTables();
        _proto.PrototypesReloaded += _ => BuildLookupTables();

        SubscribeLocalEvent<ErpOrganVisualsComponent, AfterAutoHandleStateEvent>(OnOrganState);
        SubscribeLocalEvent<ErpOrganVisualsComponent, ComponentShutdown>(OnOrganShutdown);
        SubscribeLocalEvent<HumanoidAppearanceComponent, HumanoidProfileLoadedEvent>(OnPreviewProfileLoaded);
        SubscribeLocalEvent<HumanoidAppearanceComponent, ErpUniformFoldedEvent>(OnPreviewUniformFolded);
        SubscribeLocalEvent<HumanoidAppearanceComponent, ErpJumpsuitFlyChangedEvent>(OnPreviewFlyChanged);
        // модифицированно Citadel
        _arousal = EntityManager.System<ArousalSystem>();
    }

    // модифицированно Citadel
    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<ErpOrganVisualsComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var visuals, out var sprite))
        {
            if (_previewPrefs.ContainsKey(uid) || !visuals.Organs.ContainsKey(ErpOrganSlots.Penis))
                continue;

            var phase = ResolveLivePhase(uid, visuals);
            var shown = (phase, visuals.ForceErect);
            if (_shownErection.TryGetValue(uid, out var last) && last == shown)
                continue;

            _shownErection[uid] = shown;
            ApplyOrganLayers((uid, visuals), CompOrNull<HumanoidAppearanceComponent>(uid), sprite);
            EntityManager.System<Content.Client._Arcane.DirectionalLayering.DirectionalLayeringSystem>()
                .ReapplyAfterOrganLayers(uid);
        }
    }

    private void BuildLookupTables()
    {
        _speciesLookup.Clear();
        _fallbackLookup.Clear();
        _slotToLayerKey.Clear();
        _slotDrawOrder.Clear();
        _orderedSlots.Clear();

        foreach (var proto in _proto.EnumeratePrototypes<ErpOrganVisualPrototype>())
        {
            _slotToLayerKey.TryAdd(proto.Slot, proto.LayerKey);
            _slotDrawOrder.TryAdd(proto.Slot, proto.DrawOrder);
            if (!_orderedSlots.Contains(proto.Slot))
                _orderedSlots.Add(proto.Slot);

            if (proto.Species.Count == 0)
                _fallbackLookup[proto.Slot] = proto;
            else
            {
                foreach (var species in proto.Species)
                    _speciesLookup[(proto.Slot, species)] = proto;
            }
        }

        _orderedSlots.Sort(CompareSlotsByDrawOrder);
    }

    private ErpOrganVisualPrototype? GetProto(string slot, string species)
    {
        if (_speciesLookup.TryGetValue((slot, species), out var proto))
            return proto;

        _fallbackLookup.TryGetValue(slot, out var fallback);
        return fallback;
    }

    public void RefreshPreview(EntityUid uid, ErpOrganPreferences prefs, ArousalPhase phase = ArousalPhase.Calm)
    {
        if (!IsClientSide(uid))
            return;

        if (!TryComp<SpriteComponent>(uid, out var sprite))
            return;

        _previewPrefs[uid] = prefs;

        var humanoid = CompOrNull<HumanoidAppearanceComponent>(uid);
        var visuals = EnsureComp<ErpOrganVisualsComponent>(uid);
        visuals.Organs = ErpOrganVisualsHelpers.BuildOrgansFromPrefs(
            prefs,
            humanoid?.Species,
            humanoid?.Sex ?? Sex.Male,
            _proto,
            _componentFactory);
        visuals.BreastBounce = BreastBouncePreferences.Normalize(prefs.BreastBounce);
        visuals.CoveredSlots = GetPreviewCoveredSlots(uid);
        visuals.HideWhenFlaccid = GetPreviewHideWhenFlaccid(uid);

        ApplyOrganLayers((uid, visuals), humanoid, sprite, phase);
        EntityManager.System<Content.Client._Arcane.ERP.Clothing.ErpJumpsuitBreastStretchSystem>()
            .TryApply(uid);
        EntityManager.System<Content.Client._Arcane.DirectionalLayering.DirectionalLayeringSystem>()
            .ReapplyAfterOrganLayers(uid);
        ApplyOrganLayers((uid, visuals), humanoid, sprite, phase);
    }

    private void OnPreviewProfileLoaded(Entity<HumanoidAppearanceComponent> ent, ref HumanoidProfileLoadedEvent args)
    {
        if (!IsClientSide(ent))
            return;

        // Editor definitions come from SpeciesPrototype.Prototype (playable mob), not the doll.
        var organPrefs = _previewPrefs.GetValueOrDefault(ent, args.Profile.ErpOrgans);
        var visuals = EnsureComp<ErpOrganVisualsComponent>(ent);
        visuals.Organs = ErpOrganVisualsHelpers.BuildOrgansFromPrefs(
            organPrefs,
            ent.Comp.Species,
            ent.Comp.Sex,
            _proto,
            _componentFactory);
        visuals.BreastBounce = BreastBouncePreferences.Normalize(organPrefs.BreastBounce);
        visuals.CoveredSlots = GetPreviewCoveredSlots(ent);
        visuals.HideWhenFlaccid = GetPreviewHideWhenFlaccid(ent);

        if (TryComp<SpriteComponent>(ent, out var sprite))
        {
            ApplyOrganLayers((ent, visuals), ent.Comp, sprite);
            EntityManager.System<Content.Client._Arcane.DirectionalLayering.DirectionalLayeringSystem>()
                .ReapplyAfterOrganLayers(ent.Owner);
        }
    }

    private HashSet<string> GetPreviewHideWhenFlaccid(EntityUid uid)
        => TryComp<EroticOrgansComponent>(uid, out var organs) ? new HashSet<string>(organs.HideWhenFlaccid) : [];

    private HashSet<string> GetPreviewCoveredSlots(EntityUid uid)
    {
        var coveredLayers = new HashSet<HumanoidVisualLayers>();
        var enumerator = _inventory.GetSlotEnumerator(uid);
        while (enumerator.NextItem(out var item))
        {
            if (!TryComp<HideLayerClothingComponent>(item, out var hideLayer) ||
                !TryComp<ClothingComponent>(item, out var clothing))
            {
                continue;
            }

            var itemLayers = new HashSet<HumanoidVisualLayers>();
            ErpOrganVisualsHelpers.CollectCoveredLayersFromClothing(
                hideLayer,
                clothing,
                IsHideLayerEnabled(item, hideLayer),
                itemLayers);

            // модифицированно Citadel
            ErpOrganVisualsHelpers.AdjustCoverageForWornClothing(item, itemLayers, EntityManager, _tag);

            coveredLayers.UnionWith(itemLayers);
        }

        return ErpOrganVisualsHelpers.GetCoveredSlotsFromLayers(coveredLayers);
    }

    private bool IsHideLayerEnabled(EntityUid uid, HideLayerClothingComponent hideLayer)
    {
        if (!hideLayer.HideOnToggle)
            return true;

        if (!TryComp<MaskComponent>(uid, out var mask))
            return true;

        return !mask.IsToggled;
    }

    private void OnPreviewUniformFolded(Entity<HumanoidAppearanceComponent> ent, ref ErpUniformFoldedEvent args)
    {
        // One directed handler owns this event. Stretch refresh has to ride along here.
        EntityManager.System<Content.Client._Arcane.ERP.Clothing.ErpJumpsuitBreastStretchSystem>()
            .TryApply(ent.Owner);

        if (!IsClientSide(ent) ||
            !_previewPrefs.ContainsKey(ent) ||
            !TryComp<ErpOrganVisualsComponent>(ent, out var visuals) ||
            !TryComp<SpriteComponent>(ent, out var sprite))
        {
            return;
        }

        visuals.CoveredSlots = GetPreviewCoveredSlots(ent);
        ApplyOrganLayers((ent, visuals), ent.Comp, sprite);
        EntityManager.System<Content.Client._Arcane.DirectionalLayering.DirectionalLayeringSystem>()
            .ReapplyAfterOrganLayers(ent.Owner);
    }

    private void OnPreviewFlyChanged(Entity<HumanoidAppearanceComponent> ent, ref ErpJumpsuitFlyChangedEvent args)
        => RefreshPreviewCoverage(ent);

    private void RefreshPreviewCoverage(Entity<HumanoidAppearanceComponent> ent)
    {
        if (!IsClientSide(ent) ||
            !_previewPrefs.ContainsKey(ent) ||
            !TryComp<ErpOrganVisualsComponent>(ent, out var visuals) ||
            !TryComp<SpriteComponent>(ent, out var sprite))
        {
            return;
        }

        visuals.CoveredSlots = GetPreviewCoveredSlots(ent);
        ApplyOrganLayers((ent, visuals), ent.Comp, sprite);
        EntityManager.System<Content.Client._Arcane.DirectionalLayering.DirectionalLayeringSystem>()
            .ReapplyAfterOrganLayers(ent.Owner);
    }

    private void OnOrganState(Entity<ErpOrganVisualsComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (!TryComp<SpriteComponent>(ent, out var sprite))
            return;

        ApplyOrganLayers(ent, CompOrNull<HumanoidAppearanceComponent>(ent), sprite);
        EntityManager.System<Content.Client._Arcane.DirectionalLayering.DirectionalLayeringSystem>()
            .ReapplyAfterOrganLayers(ent.Owner);
    }

    /// <summary>
    /// Re-applies organ layers after a humanoid sprite rebuild.
    /// Called from directional layering, which already owns the appearance-updated subscription.
    /// </summary>
    public void RefreshAfterHumanoidUpdate(EntityUid uid, HumanoidAppearanceComponent component)
    {
        if (!TryComp<ErpOrganVisualsComponent>(uid, out var visuals))
            return;

        if (!TryComp<SpriteComponent>(uid, out var sprite))
            return;

        ApplyOrganLayers((uid, visuals), component, sprite);
    }

    private void OnOrganShutdown(Entity<ErpOrganVisualsComponent> ent, ref ComponentShutdown args)
    {
        _previewPrefs.Remove(ent);
        _shownErection.Remove(ent);

        if (!TryComp<SpriteComponent>(ent, out var sprite))
            return;

        RemoveOrganLayers(ent, sprite);
    }

    private void ApplyOrganLayers(
        Entity<ErpOrganVisualsComponent> ent,
        HumanoidAppearanceComponent? humanoid,
        SpriteComponent sprite,
        ArousalPhase? phaseOverride = null)
    {
        // модифицированно Citadel: live bodies follow arousal and the panel erection toggle.
        var phase = phaseOverride ?? ResolveLivePhase(ent.Owner, ent.Comp);
        var species = humanoid?.Species.Id ?? string.Empty;

        if (!OrganLayerOrderMatches(ent, sprite))
            RemoveOrganLayers(ent, sprite);

        foreach (var slotId in _orderedSlots)
        {
            if (!_slotToLayerKey.TryGetValue(slotId, out var layerKey))
                continue;

            var proto = GetProto(slotId, species);
            if (proto == null)
            {
                if (_sprite.LayerMapTryGet((ent, sprite), layerKey, out var staleIdx, false))
                {
                    _sprite.LayerSetVisible((ent, sprite), staleIdx, false);
                    _sprite.LayerMapRemove((ent, sprite), layerKey);
                    _sprite.RemoveLayer((ent, sprite), staleIdx);
                }

                continue;
            }

            if (!ent.Comp.Organs.TryGetValue(slotId, out var cfg))
            {
                if (_sprite.LayerMapTryGet((ent, sprite), layerKey, out var hiddenIdx, false))
                    _sprite.LayerSetVisible((ent, sprite), hiddenIdx, false);
                continue;
            }

            var rsiPath = proto.Rsi;
            var stateName = ResolveStateName(proto, cfg, phase);
            var covered = ent.Comp.CoveredSlots.Contains(slotId);
            if (slotId == ErpOrganSlots.Breasts &&
                covered &&
                EntityManager.System<Content.Client._Arcane.ERP.Clothing.ErpJumpsuitBreastStretchSystem>()
                    .ShowsBreastsUnderCover(ent.Owner))
            {
                covered = false;
            }

            var visible = !covered
                          && (!ent.Comp.HideWhenFlaccid.Contains(slotId) || phase >= ArousalPhase.Interested);
            var color = cfg.Color ?? humanoid?.SkinColor ?? Color.FromHex("#C0967F");

            if (slotId == ErpOrganSlots.Breasts)
            {
                ApplyBreastLayers(ent, sprite, slotId, rsiPath, stateName, visible, color);
                continue;
            }

            if (!_sprite.LayerMapTryGet((ent, sprite), layerKey, out var index, false))
            {
                index = _sprite.AddLayer(
                    (ent, sprite),
                    new SpriteSpecifier.Rsi(new ResPath(rsiPath), stateName),
                    GetOrganLayerInsertIndex(ent, sprite, slotId));
                _sprite.LayerMapSet((ent, sprite), layerKey, index);
            }

            _sprite.LayerSetRsi((ent, sprite), index, new ResPath(rsiPath), stateName);
            _sprite.LayerSetColor((ent, sprite), index, color);
            _sprite.LayerSetVisible((ent, sprite), index, visible);
        }

        // модифицированно Citadel: an open fly draws the genitals over the jumpsuit.
        RaiseExposedGenitals(ent, sprite);

        var updated = new ErpOrganVisualsUpdatedEvent();
        RaiseLocalEvent(ent.Owner, ref updated);
    }

    private void ApplyBreastLayers(
        Entity<ErpOrganVisualsComponent> ent,
        SpriteComponent sprite,
        string slotId,
        string rsiPath,
        string stateName,
        bool visible,
        Color color)
    {
        // Combined sprite stays the authored source. Bounce may hide it on the front
        // view and draw runtime left/right halves with their own physics.
        EnsureMappedLayer(ent, sprite, slotId, BreastLayerKey, new ResPath(rsiPath), stateName, color, visible, null);
        if (!visible)
        {
            if (_sprite.LayerMapTryGet((ent, sprite), BreastLeftLayerKey, out var leftIdx, false))
                _sprite.LayerSetVisible((ent, sprite), leftIdx, false);
            if (_sprite.LayerMapTryGet((ent, sprite), BreastRightLayerKey, out var rightIdx, false))
                _sprite.LayerSetVisible((ent, sprite), rightIdx, false);
            return;
        }

        var splitVisible =
            (_sprite.LayerMapTryGet((ent, sprite), BreastLeftLayerKey, out var splitLeft, false) && sprite[splitLeft].Visible) ||
            (_sprite.LayerMapTryGet((ent, sprite), BreastRightLayerKey, out var splitRight, false) && sprite[splitRight].Visible);
        if (splitVisible &&
            _sprite.LayerMapTryGet((ent, sprite), BreastLayerKey, out var combinedIdx, false))
        {
            _sprite.LayerSetVisible((ent, sprite), combinedIdx, false);
        }
    }

    private void RemoveMappedLayer(Entity<ErpOrganVisualsComponent> ent, SpriteComponent sprite, string layerKey)
    {
        if (!_sprite.LayerMapTryGet((ent, sprite), layerKey, out var idx, false))
            return;

        _sprite.LayerSetVisible((ent, sprite), idx, false);
        _sprite.LayerMapRemove((ent, sprite), layerKey);
        _sprite.RemoveLayer((ent, sprite), idx);
    }

    private void EnsureMappedLayer(
        Entity<ErpOrganVisualsComponent> ent,
        SpriteComponent sprite,
        string slotId,
        string layerKey,
        ResPath rsiPath,
        string stateName,
        Color color,
        bool visible,
        int? forcedInsertIndex)
    {
        if (!_sprite.LayerMapTryGet((ent, sprite), layerKey, out var index, false))
        {
            var insert = forcedInsertIndex ?? GetOrganLayerInsertIndex(ent, sprite, slotId);
            index = _sprite.AddLayer(
                (ent, sprite),
                new SpriteSpecifier.Rsi(rsiPath, stateName),
                insert);
            _sprite.LayerMapSet((ent, sprite), layerKey, index);
        }

        var layer = sprite[index];
        // A warped breast frame has no RSI state. Reapplying the RSI here wiped the nude mesh
        // on every appearance refresh, so the breasts snapped back and stopped moving.
        var keepWarp = slotId == ErpOrganSlots.Breasts &&
                       visible &&
                       !layer.RsiState.IsValid &&
                       layer.Texture != null;
        if (!keepWarp)
            _sprite.LayerSetRsi((ent, sprite), index, rsiPath, stateName);

        _sprite.LayerSetColor((ent, sprite), index, color);
        _sprite.LayerSetVisible((ent, sprite), index, visible);
    }

    private int? GetOrganLayerInsertIndex(Entity<ErpOrganVisualsComponent> ent, SpriteComponent sprite, string slotId)
    {
        var insertIdx = GetFirstEquipmentLayerIndex(ent.Owner, sprite);

        var reachedSlot = false;
        foreach (var otherSlot in _orderedSlots)
        {
            if (otherSlot == slotId)
            {
                reachedSlot = true;
                continue;
            }

            if (!_slotToLayerKey.TryGetValue(otherSlot, out var otherLayerKey))
                continue;

            if (!_sprite.LayerMapTryGet((ent, sprite), otherLayerKey, out var otherIdx, false))
                continue;

            if (!reachedSlot)
            {
                insertIdx = otherIdx + 1;
                continue;
            }

            return insertIdx.HasValue
                ? Math.Min(insertIdx.Value, otherIdx)
                : otherIdx;
        }

        return insertIdx;
    }

    private bool OrganLayerOrderMatches(Entity<ErpOrganVisualsComponent> ent, SpriteComponent sprite)
    {
        var previousIdx = -1;
        var clothingLayer = GetFirstEquipmentLayerIndex(ent.Owner, sprite);

        foreach (var slotId in _orderedSlots)
        {
            if (!_slotToLayerKey.TryGetValue(slotId, out var layerKey))
                continue;

            if (!_sprite.LayerMapTryGet((ent, sprite), layerKey, out var index, false))
                continue;

            var raised = ShouldRaiseGenitals(ent) && IsGenitalSlot(slotId) && sprite[index].Visible;
            if (clothingLayer != null && index >= clothingLayer && !raised)
                return false;

            if (raised && clothingLayer != null && index < clothingLayer)
                return false;

            if (index < previousIdx)
                return false;

            previousIdx = index;
        }

        return true;
    }

    private void RemoveOrganLayers(Entity<ErpOrganVisualsComponent> ent, SpriteComponent sprite)
    {
        var toRemove = new List<(string Key, int Index)>();
        foreach (var layerKey in _slotToLayerKey.Values)
        {
            if (_sprite.LayerMapTryGet((ent, sprite), layerKey, out var index, false))
                toRemove.Add((layerKey, index));
        }

        // Legacy split breast layers from earlier dual-physics work.
        foreach (var splitKey in new[] { BreastLeftLayerKey, BreastRightLayerKey })
        {
            if (_sprite.LayerMapTryGet((ent, sprite), splitKey, out var splitIdx, false))
                toRemove.Add((splitKey, splitIdx));
        }

        toRemove.Sort(static (a, b) => b.Index.CompareTo(a.Index));
        foreach (var (key, index) in toRemove)
        {
            _sprite.LayerSetVisible((ent, sprite), index, false);
            _sprite.LayerMapRemove((ent, sprite), key);
            _sprite.RemoveLayer((ent, sprite), index);
        }
    }

    // модифицированно Citadel
    private static bool IsGenitalSlot(string slotId)
    {
        return slotId is ErpOrganSlots.Penis or ErpOrganSlots.Testicles or ErpOrganSlots.Vagina;
    }

    private bool ShouldRaiseGenitals(Entity<ErpOrganVisualsComponent> ent)
    {
        if (!_inventory.TryGetSlotEntity(ent.Owner, "jumpsuit", out var suit))
            return false;

        if (!EntityManager.System<ErpJumpsuitFlySystem>().IsFlyOpen(suit.Value))
            return false;

        foreach (var slotId in new[] { ErpOrganSlots.Penis, ErpOrganSlots.Testicles, ErpOrganSlots.Vagina })
        {
            if (ent.Comp.Organs.ContainsKey(slotId) && !ent.Comp.CoveredSlots.Contains(slotId))
                return true;
        }

        return false;
    }

    private void RaiseExposedGenitals(Entity<ErpOrganVisualsComponent> ent, SpriteComponent sprite)
    {
        if (!ShouldRaiseGenitals(ent))
            return;

        var moving = new List<(string Key, int Index)>();
        foreach (var slotId in _orderedSlots)
        {
            if (!IsGenitalSlot(slotId) || !_slotToLayerKey.TryGetValue(slotId, out var layerKey))
                continue;

            if (!_sprite.LayerMapTryGet((ent, sprite), layerKey, out var index, false) || !sprite[index].Visible)
                continue;

            moving.Add((layerKey, index));
        }

        moving.Sort(static (a, b) => b.Index.CompareTo(a.Index));
        var layers = new List<(string Key, Robust.Client.GameObjects.SpriteComponent.Layer Layer)>();
        foreach (var (key, index) in moving)
        {
            if (!_sprite.RemoveLayer((ent, sprite), index, out var layer, false) || layer == null)
                continue;

            layers.Add((key, layer));
        }

        layers.Reverse();
        foreach (var (key, layer) in layers)
        {
            var index = _sprite.AddLayer((ent, sprite), layer);
            _sprite.LayerMapSet((ent, sprite), key, index);
        }
    }

    private int? GetFirstEquipmentLayerIndex(EntityUid uid, SpriteComponent sprite)
    {
        if (!TryComp<InventorySlotsComponent>(uid, out var inventorySlots))
            return null;

        int? firstIdx = null;
        foreach (var layerKeys in inventorySlots.VisualLayerKeys.Values)
        {
            foreach (var layerKey in layerKeys)
            {
                if (!_sprite.LayerMapTryGet((uid, sprite), layerKey, out var idx, false))
                    continue;

                firstIdx = firstIdx.HasValue ? Math.Min(firstIdx.Value, idx) : idx;
            }
        }

        return firstIdx;
    }

    private int CompareSlotsByDrawOrder(string left, string right)
    {
        var orderCompare = GetDrawOrder(left).CompareTo(GetDrawOrder(right));
        return orderCompare != 0
            ? orderCompare
            : string.CompareOrdinal(left, right);
    }

    private int GetDrawOrder(string slotId)
        => _slotDrawOrder.TryGetValue(slotId, out var order) ? order : 0;

    private static string ResolveStateName(ErpOrganVisualPrototype proto, ErpOrganConfig cfg, ArousalPhase phase)
    {
        return proto.StateMode switch
        {
            ErpStateMode.Fixed => proto.FixedState,

            ErpStateMode.SizeString => Math.Clamp(cfg.Size, 1, 99).ToString(),

            ErpStateMode.SizeIndexed when proto.SizeStates.Count > 0 =>
                proto.SizeStates[Math.Clamp(cfg.Size - 1, 0, proto.SizeStates.Count - 1)],

            ErpStateMode.Arousal =>
                phase >= ArousalPhase.Interested
                    ? ResolveArousedState(proto, phase)
                    : proto.FlaccidState,

            ErpStateMode.Variant =>
                proto.VariantAliases.TryGetValue(cfg.Variant, out var alias) ? alias : cfg.Variant,

            ErpStateMode.SizeIndexedArousal when proto.SizeStates.Count > 0 =>
                phase >= ArousalPhase.Interested
                    ? proto.SizeStates[Math.Clamp(cfg.Size - 1, 0, proto.SizeStates.Count - 1)]
                    : proto.FlaccidState,

            _ => cfg.Variant,
        };
    }

    // модифицированно Citadel
    private ArousalPhase ResolveLivePhase(EntityUid uid, ErpOrganVisualsComponent visuals)
    {
        var phase = ArousalPhase.Calm;
        if (TryComp<ArousalComponent>(uid, out var arousal))
            phase = arousal.ComputePhase(_arousal.GetArousal(arousal));

        if (visuals.ForceErect && phase < ArousalPhase.Interested)
            return ArousalPhase.Interested;

        return phase;
    }

    // модифицированно Citadel
    private static string ResolveArousedState(ErpOrganVisualPrototype proto, ArousalPhase phase)
    {
        if (proto.ArousalStates.TryGetValue(phase.ToString(), out var exact))
            return exact;

        if (proto.ArousalStates.TryGetValue(nameof(ArousalPhase.Aroused), out var aroused))
            return aroused;

        return proto.FlaccidState;
    }
}

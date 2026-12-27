using System.IO;
using System.Numerics;
using System.Text;
using Content.Client.Inventory;
using Content.Shared._Arcane.ERP.Clothing;
using Content.Shared._Arcane.ERP.OrgansAppearance;
using Content.Shared._Arcane.ERP.Preferences;
using Content.Shared.Clothing.Components;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Client.Utility;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._Arcane.ERP.Clothing;

/// <summary>
/// Expands jumpsuit into body + breast cloth as TWO Dir4 states so bounce can move
/// only the breast overlay without jiggling arms/legs.
/// </summary>
public sealed class ErpJumpsuitBreastStretchSystem : EntitySystem
{
    private static readonly string[] SizeStates = ["aa", "b", "c", "d"];

    private static readonly HumanoidVisualLayers[] BodyLayersUnderJumpsuit =
    [
        HumanoidVisualLayers.Chest,
        HumanoidVisualLayers.LArm,
        HumanoidVisualLayers.RArm,
        HumanoidVisualLayers.LHand,
        HumanoidVisualLayers.RHand,
        HumanoidVisualLayers.LLeg,
        HumanoidVisualLayers.RLeg,
        HumanoidVisualLayers.LFoot,
        HumanoidVisualLayers.RFoot,
    ];

    private static readonly HumanoidVisualLayers[] LegLayersUnderJumpsuit =
    [
        HumanoidVisualLayers.LLeg,
        HumanoidVisualLayers.RLeg,
        HumanoidVisualLayers.LFoot,
        HumanoidVisualLayers.RFoot,
    ];

    private const string BodyStateName = "equipped";
    private const string BreastStateName = "breast";
    private const byte AlphaThreshold = 40;
    private const byte SolidClothAlpha = 200;

    [Dependency] private readonly IResourceCache _cache = default!;
    [Dependency] private readonly IResourceManager _resources = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;

    private readonly MemoryContentRoot _memoryRoot = new();
    private bool _rootMounted;

    private const int StretchGenVersion = 21;
    private readonly Dictionary<(string rsi, string state, string breastRsi, int size, string species, Sex sex, int gen), ResPath> _rsiCache = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ErpJumpsuitStretchComponent, ComponentShutdown>(OnShutdown);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _memoryRoot.Clear();
    }

    private void OnShutdown(Entity<ErpJumpsuitStretchComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
        {
            RemoveMappedLayer(ent, sprite, ErpJumpsuitStretchComponent.BounceLayerKey);
            RemoveClothSplitLayers(ent, sprite);
        }

        ent.Comp.LayerKeys.Clear();
        ent.Comp.BounceLayerKeyActive = null;
        ent.Comp.GeneratedRsiPath = null;
        ent.Comp.SheerBreastCover = false;
    }

    public void Clear(EntityUid uid)
    {
        if (TryComp<SpriteComponent>(uid, out var sprite))
        {
            if (TryComp<ErpJumpsuitStretchComponent>(uid, out var stretch))
                RestoreSourceLayer(uid, sprite, stretch);

            RemoveMappedLayer(uid, sprite, ErpJumpsuitStretchComponent.BounceLayerKey);
            RemoveClothSplitLayers(uid, sprite);
        }

        if (HasComp<ErpJumpsuitStretchComponent>(uid))
            RemComp<ErpJumpsuitStretchComponent>(uid);
    }

    public void TryApply(EntityUid uid)
    {
        if (!TryComp<SpriteComponent>(uid, out var sprite) ||
            !TryComp<InventorySlotsComponent>(uid, out var slots) ||
            !TryComp<ErpOrganVisualsComponent>(uid, out var visuals) ||
            !ErpJumpsuitDisplacement.TryGetBreastSize(visuals, out var breastSize))
        {
            Clear(uid);
            return;
        }

        if (!TryGetStretchSlot(uid, slots, out var slot, out var layerKeys))
        {
            Clear(uid);
            return;
        }

        string? rsiPath = null;
        string? state = null;
        string? primaryKey = null;
        var generatedOnLayer = false;

        foreach (var key in layerKeys)
        {
            if (key.EndsWith("-displacement", StringComparison.Ordinal))
                continue;

            if (!_sprite.LayerMapTryGet((uid, sprite), key, out var idx, false))
                continue;

            var layer = sprite[idx];
            primaryKey = key;
            if (layer.ActualRsi != null && layer.RsiState.Name != null)
            {
                rsiPath = layer.ActualRsi.Path.ToString();
                state = layer.RsiState.Name;
                generatedOnLayer = rsiPath.Contains("jumpsuit-stretch", StringComparison.OrdinalIgnoreCase)
                                   || state == BodyStateName;
            }
            else
            {
                // Bounce may have replaced the suit RSI with a warped texture.
                generatedOnLayer = true;
            }

            break;
        }

        // Clothing refresh can re-read the layer we already replaced. Rebuild from
        // the original jumpsuit, not from the generated suit sheet.
        if (generatedOnLayer &&
            TryComp<ErpJumpsuitStretchComponent>(uid, out var existing) &&
            !string.IsNullOrEmpty(existing.SourceRsiPath) &&
            !string.IsNullOrEmpty(existing.SourceState))
        {
            rsiPath = existing.SourceRsiPath;
            state = existing.SourceState;
        }

        if (rsiPath == null || state == null || primaryKey == null)
        {
            Clear(uid);
            return;
        }

        var humanoid = CompOrNull<HumanoidAppearanceComponent>(uid);
        var species = humanoid?.Species.Id ?? "Human";
        var sex = humanoid?.Sex ?? Sex.Female;
        var breastRsi = ResolveBreastRsi(species);
        var breastOnly = slot == ErpJumpsuitDisplacement.UndershirtSlot;
        // модифицированно Citadel: outer coats keep their authored holes, including an open front.
        var outer = slot == "outerClothing";
        var cacheKey = (rsiPath, state, breastRsi, breastSize, species, sex, StretchGenVersion + (breastOnly ? 1000 : 0) + (outer ? 2000 : 0));
        if (!_rsiCache.TryGetValue(cacheKey, out var generatedPath))
        {
            if (!TryBuildGeneratedRsi(rsiPath, state, breastRsi, breastSize, species, sex, breastOnly, outer, out generatedPath))
                return;

            _rsiCache[cacheKey] = generatedPath;
        }

        if (TryComp<ErpJumpsuitStretchComponent>(uid, out var previous) &&
            previous.LayerKeys.Count > 0 &&
            previous.LayerKeys[0] != primaryKey)
        {
            RestoreSourceLayer(uid, sprite, previous);
            RemoveMappedLayer(uid, sprite, ErpJumpsuitStretchComponent.BounceLayerKey);
            RemoveClothSplitLayers(uid, sprite);
        }

        var stretch = EnsureComp<ErpJumpsuitStretchComponent>(uid);
        var sameSheet = stretch.GeneratedRsiPath == generatedPath;
        stretch.BreastSize = breastSize;
        stretch.SourceSlot = slot;
        stretch.SourceRsiPath = rsiPath;
        stretch.SourceState = state;
        stretch.GeneratedRsiPath = generatedPath;
        stretch.SheerBreastCover = breastOnly && SourceBreastCoverIsSheer(rsiPath, state, breastRsi, breastSize);
        stretch.LayerKeys.Clear();
        stretch.LayerKeys.Add(primaryKey);

        // Body stays on the jumpsuit layer. Breast cloth is a sibling overlay that
        // bounce can sway and deform without moving the arms or the torso.
        if (_sprite.LayerMapTryGet((uid, sprite), primaryKey, out var primaryIdx, false))
            _sprite.LayerSetRsi((uid, sprite), primaryIdx, generatedPath, BodyStateName);

        EnsureBounceLayer(uid, sprite, primaryKey, generatedPath, sameSheet);
        StripFemaleDisplacement(uid, sprite, slots, primaryKey);
        stretch.BounceLayerKeyActive = ErpJumpsuitStretchComponent.BounceLayerKey;
    }

    private void EnsureBounceLayer(
        EntityUid uid,
        SpriteComponent sprite,
        string primaryKey,
        ResPath generatedPath,
        bool sameSheet)
    {
        var primaryColor = Robust.Shared.Maths.Color.White;
        var insertAfter = (int?) null;
        if (_sprite.LayerMapTryGet((uid, sprite), primaryKey, out var primaryIdx, false))
        {
            insertAfter = primaryIdx + 1;
            primaryColor = sprite[primaryIdx].Color;
        }

        if (!_sprite.LayerMapTryGet((uid, sprite), ErpJumpsuitStretchComponent.BounceLayerKey, out var bounceIdx, false))
        {
            bounceIdx = _sprite.AddLayer(
                (uid, sprite),
                new SpriteSpecifier.Rsi(generatedPath, BreastStateName),
                insertAfter);
            _sprite.LayerMapSet((uid, sprite), ErpJumpsuitStretchComponent.BounceLayerKey, bounceIdx);
        }

        var layer = sprite[bounceIdx];
        var keepWarp = sameSheet && !layer.RsiState.IsValid && layer.Texture != null;
        if (!keepWarp)
            _sprite.LayerSetRsi((uid, sprite), bounceIdx, generatedPath, BreastStateName);

        _sprite.LayerSetColor((uid, sprite), bounceIdx, primaryColor);
        var splitOn =
            (_sprite.LayerMapTryGet((uid, sprite), "erp_jumpsuit_breasts_L", out var leftIdx, false) && sprite[leftIdx].Visible) ||
            (_sprite.LayerMapTryGet((uid, sprite), "erp_jumpsuit_breasts_R", out var rightIdx, false) && sprite[rightIdx].Visible);
        _sprite.LayerSetVisible((uid, sprite), bounceIdx, !splitOn);
        if (!keepWarp)
        {
            _sprite.LayerSetOffset((uid, sprite), bounceIdx, Vector2.Zero);
            _sprite.LayerSetScale((uid, sprite), bounceIdx, Vector2.One);
            _sprite.LayerSetRotation((uid, sprite), bounceIdx, Angle.Zero);
        }
    }

    /// <summary>
    /// Female jumpsuit displacement punches the chest pixels at the sides of the torso.
    /// Those pixels sit outside the female torso, so the hole shows the black background.
    /// Breast stretch already reshapes the suit, so the displacement must stay off.
    /// </summary>
    public void StripFemaleDisplacement(EntityUid uid)
    {
        if (!TryComp<SpriteComponent>(uid, out var sprite) ||
            !TryComp<InventorySlotsComponent>(uid, out var slots) ||
            !TryComp<ErpJumpsuitStretchComponent>(uid, out var stretch) ||
            stretch.LayerKeys.Count == 0)
        {
            return;
        }

        StripFemaleDisplacement(uid, sprite, slots, stretch.LayerKeys[0]);
    }

    private void StripFemaleDisplacement(
        EntityUid uid,
        SpriteComponent sprite,
        InventorySlotsComponent slots,
        string primaryKey)
    {
        var displacementKey = primaryKey + "-displacement";
        if (_sprite.LayerMapTryGet((uid, sprite), displacementKey, out _, false))
            _sprite.RemoveLayer((uid, sprite), displacementKey, false);

        var slot = GetStretchSlot(uid);
        if (slots.VisualLayerKeys.TryGetValue(slot, out var layerKeys))
            layerKeys.Remove(displacementKey);

        if (_sprite.LayerMapTryGet((uid, sprite), primaryKey, out var primaryIdx, false))
            sprite.LayerSetShader(primaryIdx, null, null);
    }

    private bool TryGetStretchSlot(
        EntityUid uid,
        InventorySlotsComponent slots,
        out string slot,
        out HashSet<string> layerKeys)
    {
        // модифицированно Citadel: a coat, jacket, or suit whose name is not armor
        // or a hardsuit is the visible chest layer and stretches with the breasts.
        if (_inventory.TryGetSlotEntity(uid, "outerClothing", out var outer) &&
            Content.Shared._Citadel.ERP.ErpOuterClothing.AllowsBreastMotion(outer.Value, EntityManager, _proto) &&
            slots.VisualLayerKeys.TryGetValue("outerClothing", out layerKeys!) &&
            layerKeys.Count > 0)
        {
            slot = "outerClothing";
            return true;
        }

        // Folded uniforms only cover the waist and legs. Stretching that cloth
        // would paint suit pixels back onto the bare chest.
        if (!IsJumpsuitPulledToWaist(uid) &&
            !JumpsuitSpriteIsFolded(uid, slots) &&
            slots.VisualLayerKeys.TryGetValue(ErpJumpsuitDisplacement.Slot, out layerKeys!) &&
            layerKeys.Count > 0)
        {
            slot = ErpJumpsuitDisplacement.Slot;
            return true;
        }

        if (slots.VisualLayerKeys.TryGetValue(ErpJumpsuitDisplacement.UndershirtSlot, out layerKeys!) &&
            layerKeys.Count > 0)
        {
            slot = ErpJumpsuitDisplacement.UndershirtSlot;
            return true;
        }

        slot = ErpJumpsuitDisplacement.Slot;
        layerKeys = null!;
        return false;
    }

    private bool IsJumpsuitPulledToWaist(EntityUid uid)
    {
        return _inventory.TryGetSlotEntity(uid, ErpJumpsuitDisplacement.Slot, out var item) &&
               ErpJumpsuitDisplacement.IsPulledToWaist(item.Value, EntityManager);
    }

    private bool JumpsuitSpriteIsFolded(EntityUid uid, InventorySlotsComponent slots)
    {
        if (!_inventory.TryGetSlotEntity(uid, ErpJumpsuitDisplacement.Slot, out var item) ||
            !TryComp<FoldableClothingComponent>(item.Value, out var foldable) ||
            string.IsNullOrEmpty(foldable.FoldedEquippedPrefix) ||
            !TryComp<SpriteComponent>(uid, out var sprite) ||
            !slots.VisualLayerKeys.TryGetValue(ErpJumpsuitDisplacement.Slot, out var layerKeys))
        {
            return false;
        }

        var foldedState = foldable.FoldedEquippedPrefix + "-equipped-";
        foreach (var key in layerKeys)
        {
            if (key.EndsWith("-displacement", StringComparison.Ordinal))
                continue;

            if (!_sprite.LayerMapTryGet((uid, sprite), key, out var idx, false))
                continue;

            var state = sprite[idx].RsiState.Name;
            return state != null && state.StartsWith(foldedState, StringComparison.Ordinal);
        }

        return false;
    }

    private string GetStretchSlot(EntityUid uid)
    {
        if (TryComp<ErpJumpsuitStretchComponent>(uid, out var stretch) &&
            !string.IsNullOrEmpty(stretch.SourceSlot))
            return stretch.SourceSlot;

        return ErpJumpsuitDisplacement.Slot;
    }

    private void RestoreSourceLayer(EntityUid uid, SpriteComponent sprite, ErpJumpsuitStretchComponent stretch)
    {
        if (stretch.LayerKeys.Count == 0 ||
            string.IsNullOrEmpty(stretch.SourceRsiPath) ||
            string.IsNullOrEmpty(stretch.SourceState))
            return;

        var key = stretch.LayerKeys[0];
        if (!_sprite.LayerMapTryGet((uid, sprite), key, out var idx, false))
            return;

        // Folding already replaced the generated sheet with the waist-down sprite.
        // Putting the unfolded source back would cover the chest again.
        var layer = sprite[idx];
        var generated = layer.ActualRsi == null ||
                        layer.ActualRsi.Path.ToString().Contains("jumpsuit-stretch", StringComparison.OrdinalIgnoreCase) ||
                        layer.RsiState.Name == BodyStateName;
        if (!generated)
            return;

        _sprite.LayerSetRsi((uid, sprite), idx, new ResPath(stretch.SourceRsiPath), stretch.SourceState);
    }

    private void RemoveClothSplitLayers(EntityUid uid, SpriteComponent sprite)
    {
        RemoveMappedLayer(uid, sprite, "erp_jumpsuit_breasts_L");
        RemoveMappedLayer(uid, sprite, "erp_jumpsuit_breasts_R");
    }

    private void RemoveMappedLayer(EntityUid uid, SpriteComponent sprite, string layerKey)
    {
        if (!_sprite.LayerMapTryGet((uid, sprite), layerKey, out var idx, false))
            return;

        _sprite.LayerSetVisible((uid, sprite), idx, false);
        _sprite.LayerMapRemove((uid, sprite), layerKey);
        _sprite.RemoveLayer((uid, sprite), idx);
    }

    public bool ShowsBreastsUnderCover(EntityUid uid)
    {
        return TryComp<ErpJumpsuitStretchComponent>(uid, out var stretch) && stretch.SheerBreastCover;
    }

    private bool SourceBreastCoverIsSheer(string rsiPath, string state, string breastRsiPath, int size)
    {
        var sizeState = SizeStates[Math.Clamp(size, 1, 4) - 1];
        var clothingPath = NormalizeTexturePath(rsiPath) / $"{state}.png";
        var breastPath = NormalizeTexturePath(breastRsiPath) / $"{sizeState}.png";
        if (!_resources.TryContentFileRead(clothingPath, out var clothStream) ||
            !_resources.TryContentFileRead(breastPath, out var breastStream))
        {
            return false;
        }

        using var clothing = Image.Load<Rgba32>(clothStream);
        using var breast = Image.Load<Rgba32>(breastStream);
        clothStream.Dispose();
        breastStream.Dispose();
        return BreastCoverIsSheer(clothing, breast);
    }

    /// <summary>
    /// True when the cloth sitting on the breast is mostly translucent.
    /// </summary>
    private static bool BreastCoverIsSheer(Image<Rgba32> clothing, Image<Rgba32> breast)
    {
        var w = Math.Min(clothing.Width, breast.Width);
        var h = Math.Min(clothing.Height, breast.Height);
        var cloth = clothing.GetPixelSpan();
        var mask = breast.GetPixelSpan();
        var sheer = 0;
        var solid = 0;

        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (mask[y * breast.Width + x].A < AlphaThreshold)
                continue;

            var alpha = cloth[y * clothing.Width + x].A;
            if (alpha < AlphaThreshold)
                continue;

            if (alpha < SolidClothAlpha)
                sheer++;
            else
                solid++;
        }

        return sheer > solid;
    }

    private string ResolveBreastRsi(string species)
    {
        ErpOrganVisualPrototype? fallback = null;

        foreach (var proto in _proto.EnumeratePrototypes<ErpOrganVisualPrototype>())
        {
            if (proto.Slot != ErpOrganSlots.Breasts)
                continue;

            if (proto.Species.Count == 0)
            {
                fallback = proto;
                continue;
            }

            if (proto.Species.Contains(species))
                return proto.Rsi.TrimStart('/');
        }

        return fallback?.Rsi.TrimStart('/') ?? "Textures/_Arcane/ERP/Mobs/Breasts/human.rsi";
    }

    private bool TryBuildGeneratedRsi(
        string rsiPath,
        string state,
        string breastRsiPath,
        int size,
        string species,
        Sex sex,
        bool breastOnly,
        bool outer,
        out ResPath generatedRsiPath)
    {
        generatedRsiPath = default;
        EnsureMemoryRoot();

        var sizeState = SizeStates[Math.Clamp(size, 1, 4) - 1];
        var clothingPath = NormalizeTexturePath(rsiPath) / $"{state}.png";
        var breastPath = NormalizeTexturePath(breastRsiPath) / $"{sizeState}.png";

        if (!_resources.TryContentFileRead(clothingPath, out var clothStream) ||
            !_resources.TryContentFileRead(breastPath, out var breastStream))
            return false;

        using var clothingSource = Image.Load<Rgba32>(clothStream);
        using var breast = Image.Load<Rgba32>(breastStream);
        clothStream.Dispose();
        breastStream.Dispose();

        if (clothingSource.Width < 32 || clothingSource.Height < 32 || breast.Width < 32 || breast.Height < 32)
            return false;

        // Undershirts and bras cover the chest only. Expanding them over arms and
        // legs would paint underwear onto the rest of the body.
        using var bodySilhouette = breastOnly
            ? breast.Clone()
            : BuildBodySilhouette(clothingSource.Width, clothingSource.Height, species, sex, BodyLayersUnderJumpsuit);

        // A jumpskirt leaves the legs bare. Stretching the suit over the whole
        // body silhouette would paint those legs in the uniform colour.
        if (!breastOnly)
            KeepBareLegsUncovered(bodySilhouette, clothingSource, species, sex);

        // A coat does not cover the whole body. Filling those holes paints the coat
        // into an open front and onto bare arms, the same way a jumpskirt used to
        // paint uniform colour onto bare legs.
        if (outer)
            KeepOriginalCoverageOnly(bodySilhouette, clothingSource);

        using var bodyClothing = clothingSource.Clone();
        ExpandClothingOverSilhouette(bodyClothing, bodySilhouette, breast: null);

        using var fullClothing = clothingSource.Clone();
        using var fullSilhouette = bodySilhouette.Clone();
        // An open coat must keep the chest opening. Adding the breast mask would
        // paint coat colour into that hole.
        if (!outer)
            OrAlphaInto(fullSilhouette, breast);
        // Bras already draw their own cups. Moving a jumpsuit outline onto the
        // breast would flatten those cups into a solid plate.
        ExpandClothingOverSilhouette(fullClothing, fullSilhouette, breastOnly || outer ? null : breast);

        // Breast cloth lives on the overlay. The body sheet keeps the torso cloth so a
        // small sway does not open a hole through to skin.
        using var breastOverlay = ExtractBreastOverlay(fullClothing, bodyClothing, breast);
        ClearWhereMasked(bodyClothing, breast);
        // A second sheer cup under the overlay would hide the breast. The overlay
        // is the only cloth drawn on the breast when the bra is translucent.
        var sheerBra = breastOnly && BreastCoverIsSheer(clothingSource, breast);
        if (!sheerBra)
            FillClearedWithBodyCloth(bodyClothing, clothingSource, bodySilhouette, breast, outer);
        if (!breastOnly && !outer)
            FillBodyEdgeOutsideSpan(bodyClothing, bodySilhouette);

        // Overlay cloth must occupy exactly the breast pixels, including after the
        // jumpsuit comes off and the undershirt becomes the covering layer.
        FitOverlayToBreast(breastOverlay, breast, fullClothing, outer ? clothingSource : null);

        var id = HashCode.Combine(HashCode.Combine(rsiPath, state, breastRsiPath, size, species, sex, StretchGenVersion, breastOnly), outer).ToString("x8");
        var folderRel = new ResPath($"Textures/_Arcane/ERP/Generated/jumpsuit-stretch/{id}.rsi");
        var metaRel = folderRel / "meta.json";
        var bodyPngRel = folderRel / $"{BodyStateName}.png";
        var breastPngRel = folderRel / $"{BreastStateName}.png";

        var metaJson =
            "{\n" +
            "  \"version\": 1,\n" +
            "  \"license\": \"CC-BY-SA-4.0\",\n" +
            "  \"copyright\": \"runtime generated erp jumpsuit stretch\",\n" +
            "  \"size\": { \"x\": 32, \"y\": 32 },\n" +
            "  \"states\": [\n" +
            "    { \"name\": \"" + BodyStateName + "\", \"directions\": 4 },\n" +
            "    { \"name\": \"" + BreastStateName + "\", \"directions\": 4 }\n" +
            "  ]\n" +
            "}\n";

        _memoryRoot.AddOrUpdateFile(metaRel, Encoding.UTF8.GetBytes(metaJson));

        using (var ms = new MemoryStream())
        {
            bodyClothing.SaveAsPng(ms);
            _memoryRoot.AddOrUpdateFile(bodyPngRel, ms.ToArray());
        }

        using (var ms = new MemoryStream())
        {
            breastOverlay.SaveAsPng(ms);
            _memoryRoot.AddOrUpdateFile(breastPngRel, ms.ToArray());
        }

        generatedRsiPath = new ResPath($"_Arcane/ERP/Generated/jumpsuit-stretch/{id}.rsi");
        var cachePath = SpriteSystem.TextureRoot / generatedRsiPath;
        _cache.ReloadResource<RSIResource>(cachePath);
        return _cache.TryGetResource<RSIResource>(cachePath, out _);
    }

    /// <summary>
    /// Cloth on the breast mask from the full stretch. Prefers full-stretch pixels; falls back
    /// to body-stretch samples so the overlay is never an empty plate.
    /// </summary>
    private static Image<Rgba32> ExtractBreastOverlay(
        Image<Rgba32> fullClothing,
        Image<Rgba32> bodyClothing,
        Image<Rgba32> breast)
    {
        var overlay = new Image<Rgba32>(fullClothing.Width, fullClothing.Height);
        var w = Math.Min(fullClothing.Width, breast.Width);
        var h = Math.Min(fullClothing.Height, breast.Height);
        var fullSpan = fullClothing.GetPixelSpan();
        var bodySpan = bodyClothing.GetPixelSpan();
        var breastSpan = breast.GetPixelSpan();
        var outSpan = overlay.GetPixelSpan();

        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (breastSpan[y * breast.Width + x].A < AlphaThreshold)
                continue;

            var cIdx = y * fullClothing.Width + x;
            var full = fullSpan[cIdx];
            if (full.A >= AlphaThreshold)
            {
                outSpan[cIdx] = full;
                continue;
            }

            var body = bodySpan[cIdx];
            if (body.A >= AlphaThreshold)
                outSpan[cIdx] = body;
        }

        return overlay;
    }

    private static void ClearWhereMasked(Image<Rgba32> image, Image<Rgba32> mask)
    {
        var w = Math.Min(image.Width, mask.Width);
        var h = Math.Min(image.Height, mask.Height);
        var imgSpan = image.GetPixelSpan();
        var maskSpan = mask.GetPixelSpan();

        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (maskSpan[y * mask.Width + x].A < AlphaThreshold)
                continue;

            imgSpan[y * image.Width + x] = default;
        }
    }

    /// <summary>
    /// After the breast mask is punched out, put torso cloth back under the overlay so a
    /// one-pixel sway shows suit, not a hole.
    /// </summary>
    private static void FillClearedWithBodyCloth(
        Image<Rgba32> bodyClothing,
        Image<Rgba32> clothingSource,
        Image<Rgba32> bodySilhouette,
        Image<Rgba32> breast,
        bool outer)
    {
        var w = Math.Min(bodyClothing.Width, Math.Min(clothingSource.Width, breast.Width));
        var h = Math.Min(bodyClothing.Height, Math.Min(clothingSource.Height, breast.Height));
        var dest = bodyClothing.GetPixelSpan();
        var cloth = clothingSource.GetPixelSpan();
        var sil = bodySilhouette.GetPixelSpan();
        var mask = breast.GetPixelSpan();
        var destW = bodyClothing.Width;

        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (mask[y * breast.Width + x].A < AlphaThreshold)
                continue;

            // An open coat leaves the breast uncovered. Do not invent coat pixels there.
            if (outer && cloth[y * clothingSource.Width + x].A < AlphaThreshold)
                continue;

            var idx = y * destW + x;
            if (dest[idx].A >= AlphaThreshold)
                continue;

            var sample = cloth[y * clothingSource.Width + x];
            if (sample.A >= AlphaThreshold)
            {
                dest[idx] = sample;
                continue;
            }

            if (sil[y * bodySilhouette.Width + x].A < AlphaThreshold)
                continue;

            var nearest = NearestCloth(cloth, clothingSource.Width, clothingSource.Height, x, y);
            if (nearest.A >= AlphaThreshold)
                dest[idx] = nearest;
        }
    }

    /// <summary>
    /// Close a body pixel that sticks out past the suit edge. Pixels inside the
    /// suit span stay untouched, so the collar opening is not painted over.
    /// </summary>
    private static void FillBodyEdgeOutsideSpan(Image<Rgba32> clothing, Image<Rgba32> body)
    {
        const int tile = 32;
        var dest = clothing.GetPixelSpan();
        var bodySpan = body.GetPixelSpan();
        var pending = new List<(int idx, Rgba32 color)>();

        for (var oy = 0; oy < clothing.Height; oy += tile)
        for (var ox = 0; ox < clothing.Width; ox += tile)
        {
            for (var y = 0; y < tile; y++)
            {
                var py = oy + y;
                if (py >= clothing.Height || y >= 27)
                    continue;

                var left = int.MaxValue;
                var right = int.MinValue;
                for (var x = 0; x < tile; x++)
                {
                    var px = ox + x;
                    if (px >= clothing.Width)
                        continue;
                    if (dest[py * clothing.Width + px].A == 0)
                        continue;
                    left = Math.Min(left, px);
                    right = Math.Max(right, px);
                }

                if (left > right)
                    continue;

                for (var x = 0; x < tile; x++)
                {
                    var px = ox + x;
                    if (px >= clothing.Width || px >= body.Width || py >= body.Height)
                        continue;
                    if (px >= left && px <= right)
                        continue;
                    if (bodySpan[py * body.Width + px].A == 0)
                        continue;

                    var idx = py * clothing.Width + px;
                    if (dest[idx].A != 0)
                        continue;

                    var sample = NearestCloth(dest, clothing.Width, clothing.Height, px, py);
                    if (sample.A != 0)
                        pending.Add((idx, sample));
                }
            }
        }

        foreach (var (idx, color) in pending)
            dest[idx] = color;
    }

    /// <summary>
    /// The breast overlay uses the breast sprite as its mask: every breast pixel
    /// is cloth, and nothing is drawn outside that sprite.
    /// </summary>
    private static void FitOverlayToBreast(
        Image<Rgba32> overlay,
        Image<Rgba32> breast,
        Image<Rgba32> clothing,
        Image<Rgba32>? originalCoverage = null)
    {
        var w = Math.Min(overlay.Width, breast.Width);
        var h = Math.Min(overlay.Height, breast.Height);
        var dest = overlay.GetPixelSpan();
        var mask = breast.GetPixelSpan();
        var cloth = clothing.GetPixelSpan();
        var original = originalCoverage != null ? originalCoverage.GetPixelSpan() : default;
        var destW = overlay.Width;
        var pending = new List<(int idx, Rgba32 color)>();

        for (var y = 0; y < overlay.Height; y++)
        for (var x = 0; x < overlay.Width; x++)
        {
            var idx = y * destW + x;
            var covered = x < w && y < h && mask[y * breast.Width + x].A != 0;
            if (!covered)
            {
                dest[idx] = default;
                continue;
            }

            if (dest[idx].A != 0)
                continue;

            // Keep an open coat open: do not grow cloth into pixels the coat never covered.
            if (originalCoverage != null &&
                x < originalCoverage.Width &&
                y < originalCoverage.Height &&
                original[y * originalCoverage.Width + x].A < AlphaThreshold)
                continue;

            var sample = x < clothing.Width && y < clothing.Height
                ? cloth[y * clothing.Width + x]
                : default;
            if (sample.A == 0)
                sample = NearestCloth(dest, destW, overlay.Height, x, y);
            if (sample.A == 0)
                sample = NearestCloth(cloth, clothing.Width, clothing.Height, x, y);
            if (sample.A != 0)
                pending.Add((idx, sample));
        }

        foreach (var (idx, color) in pending)
            dest[idx] = color;
    }

    private static Rgba32 NearestCloth(ReadOnlySpan<Rgba32> cloth, int width, int height, int x, int y)
    {
        for (var r = 1; r <= 6; r++)
        {
            for (var dy = -r; dy <= r; dy++)
            {
                for (var dx = -r; dx <= r; dx++)
                {
                    if (Math.Abs(dx) != r && Math.Abs(dy) != r)
                        continue;

                    var nx = x + dx;
                    var ny = y + dy;
                    if ((uint) nx >= (uint) width || (uint) ny >= (uint) height)
                        continue;

                    var sample = cloth[ny * width + nx];
                    if (sample.A >= AlphaThreshold)
                        return sample;
                }
            }
        }

        return default;
    }

    /// <summary>
    /// Drop leg and foot pixels the original uniform does not cover. Pants stay
    /// in the silhouette because the authored sprite already covers them.
    /// </summary>
    // модифицированно Citadel
    private static void KeepOriginalCoverageOnly(Image<Rgba32> silhouette, Image<Rgba32> clothing)
    {
        var w = Math.Min(silhouette.Width, clothing.Width);
        var h = Math.Min(silhouette.Height, clothing.Height);
        var sil = silhouette.GetPixelSpan();
        var cloth = clothing.GetPixelSpan();

        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (cloth[y * clothing.Width + x].A >= AlphaThreshold)
                continue;

            sil[y * silhouette.Width + x] = default;
        }
    }

    private void KeepBareLegsUncovered(
        Image<Rgba32> silhouette,
        Image<Rgba32> clothing,
        string species,
        Sex sex)
    {
        using var legs = BuildBodySilhouette(clothing.Width, clothing.Height, species, sex, LegLayersUnderJumpsuit);
        var w = Math.Min(silhouette.Width, Math.Min(clothing.Width, legs.Width));
        var h = Math.Min(silhouette.Height, Math.Min(clothing.Height, legs.Height));
        var sil = silhouette.GetPixelSpan();
        var cloth = clothing.GetPixelSpan();
        var leg = legs.GetPixelSpan();

        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (leg[y * legs.Width + x].A < AlphaThreshold)
                continue;

            if (cloth[y * clothing.Width + x].A >= AlphaThreshold)
                continue;

            sil[y * silhouette.Width + x] = default;
        }
    }

    private Image<Rgba32> BuildBodySilhouette(
        int width,
        int height,
        string species,
        Sex sex,
        HumanoidVisualLayers[] layers)
    {
        var silhouette = new Image<Rgba32>(width, height);

        if (_proto.TryIndex<SpeciesPrototype>(species, out var speciesProto) &&
            _proto.TryIndex(speciesProto.SpriteSet, out HumanoidSpeciesBaseSpritesPrototype? spriteSet))
        {
            foreach (var layer in layers)
            {
                if (!spriteSet.Sprites.TryGetValue(layer, out var baseId) || string.IsNullOrEmpty(baseId))
                    continue;

                var morphId = HumanoidVisualLayersExtension.GetSexMorph(layer, sex, baseId);
                if (!_proto.TryIndex<HumanoidSpeciesSpriteLayer>(morphId, out var layerProto) &&
                    !_proto.TryIndex(baseId, out layerProto))
                    continue;

                if (layerProto.BaseSprite is not SpriteSpecifier.Rsi rsiSpec)
                    continue;

                var partPath = NormalizeTexturePath(rsiSpec.RsiPath.ToString()) / $"{rsiSpec.RsiState}.png";
                if (!_resources.TryContentFileRead(partPath, out var partStream))
                    continue;

                using var part = Image.Load<Rgba32>(partStream);
                partStream.Dispose();
                OrAlphaInto(silhouette, part);
            }
        }

        return silhouette;
    }

    private static void OrAlphaInto(Image<Rgba32> dest, Image<Rgba32> src)
    {
        var w = Math.Min(dest.Width, src.Width);
        var h = Math.Min(dest.Height, src.Height);
        var destSpan = dest.GetPixelSpan();
        var srcSpan = src.GetPixelSpan();

        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var s = srcSpan[y * src.Width + x];
            if (s.A < AlphaThreshold)
                continue;

            var idx = y * dest.Width + x;
            var d = destSpan[idx];
            if (s.A > d.A)
                destSpan[idx] = new Rgba32(255, 255, 255, s.A);
        }
    }

    private void EnsureMemoryRoot()
    {
        if (_rootMounted)
            return;

        _resources.AddRoot(ResPath.Root, _memoryRoot);
        _rootMounted = true;
    }

    /// <summary>
    /// Grow clothing into the silhouette with pattern extrapolation.
    /// When <paramref name="breast"/> is set, the original jumpsuit outline that cuts through
    /// breasts is moved onto the breast edge.
    /// </summary>
    public static void ExpandClothingOverSilhouette(
        Image<Rgba32> clothing,
        Image<Rgba32> silhouette,
        Image<Rgba32>? breast)
    {
        var w = Math.Min(clothing.Width, silhouette.Width);
        var h = Math.Min(clothing.Height, silhouette.Height);
        const int tile = 32;
        var dirsX = Math.Max(1, w / tile);
        var dirsY = Math.Max(1, h / tile);

        // Snapshot before expansion — pattern / outline sampling must use original cloth only.
        using var original = clothing.Clone();
        var clothSpan = clothing.GetPixelSpan();
        var origSpan = original.GetPixelSpan();
        var silSpan = silhouette.GetPixelSpan();

        for (var ty = 0; ty < dirsY; ty++)
        for (var tx = 0; tx < dirsX; tx++)
        {
            var ox = tx * tile;
            var oy = ty * tile;
            ExpandTile(clothSpan, origSpan, silSpan, clothing.Width, original.Width, silhouette.Width,
                clothing.Height, silhouette.Height, ox, oy, tile);

            if (breast == null)
                continue;

            var breastSpan = breast.GetPixelSpan();
            // Move the old suit outline off the breast mass onto the breast perimeter.
            RelocateOutlineOntoBreastEdge(clothSpan, origSpan, breastSpan, clothing.Width, original.Width,
                breast.Width, clothing.Height, breast.Height, ox, oy, tile);
        }
    }

    private static void ExpandTile(
        Span<Rgba32> clothing,
        Span<Rgba32> original,
        Span<Rgba32> silhouette,
        int clothW,
        int origW,
        int silW,
        int clothH,
        int silH,
        int ox,
        int oy,
        int tile)
    {
        var pending = new List<(int idx, Rgba32 color)>(64);
        var fillColor = EstimateFillColor(original, origW, ox, oy, tile);

        for (var iter = 0; iter < 32; iter++)
        {
            pending.Clear();

            for (var y = 0; y < tile; y++)
            for (var x = 0; x < tile; x++)
            {
                var px = ox + x;
                var py = oy + y;
                if (px >= clothW || py >= clothH || px >= silW || py >= silH)
                    continue;

                if (silhouette[py * silW + px].A < AlphaThreshold)
                    continue;

                var cIdx = py * clothW + px;
                if (clothing[cIdx].A >= AlphaThreshold)
                    continue;

                if (!TrySamplePatternCloth(original, origW, ox, oy, tile, px, py, fillColor, out var sample))
                    continue;

                pending.Add((cIdx, sample));
            }

            if (pending.Count == 0)
                break;

            foreach (var (idx, color) in pending)
                clothing[idx] = color;
        }
    }

    /// <summary>
    /// Erase the original jumpsuit outline where it crosses the breast, then redraw it
    /// on the outer breast perimeter. Only touches the breast bounding box — never pants/skirt.
    /// </summary>
    private static void RelocateOutlineOntoBreastEdge(
        Span<Rgba32> clothing,
        Span<Rgba32> original,
        Span<Rgba32> breast,
        int clothW,
        int origW,
        int breastW,
        int clothH,
        int breastH,
        int ox,
        int oy,
        int tile)
    {
        if (!TryGetBreastBounds(breast, breastW, breastH, ox, oy, tile,
                out var bMinX, out var bMinY, out var bMaxX, out var bMaxY))
            return;

        // Pad 2px — old front-hem often sits 1px beside breast alpha on side views.
        var minX = Math.Max(ox, bMinX - 2);
        var minY = Math.Max(oy, bMinY - 2);
        var maxX = Math.Min(ox + tile - 1, Math.Min(clothW - 1, bMaxX + 2));
        var maxY = Math.Min(oy + tile - 1, Math.Min(clothH - 1, bMaxY + 2));

        // Fill colour from the chest band only — pants/skirt must not skew the sample.
        var chestY1 = Math.Min(oy + tile, oy + 18);
        var fillColor = EstimateFillColorInBand(original, origW, ox, oy, tile, oy, chestY1);
        if (fillColor.A < AlphaThreshold)
            fillColor = EstimateFillColor(original, origW, ox, oy, tile);

        var outline = EstimateOutlineColorInBand(original, origW, ox, oy, tile, oy, chestY1, fillColor);
        if (outline.A < AlphaThreshold)
            outline = Darken(fillColor, 0.72f);

        var tileCx = ox + 15.5f;
        var breastCx = (bMinX + bMaxX) * 0.5f;
        // Body sits on the chest side of the breast (opposite the tip). Fixed tile-centre
        // broke West: the body crease sat on centre and was treated as an outer edge.
        var bodyCx = breastCx < tileCx - 0.25f
            ? bMaxX + 2.5f
            : breastCx > tileCx + 0.25f
                ? bMinX - 2.5f
                : tileCx;
        var bodyCy = oy + 12.5f;

        // Wipe only the tip-side silhouette edge of the old suit (East→right, West→left).
        var wipeLeft = breastCx <= tileCx;
        var wipeRight = breastCx >= tileCx;
        for (var py = bMinY; py <= bMaxY; py++)
        {
            if (py < oy || py >= oy + tile || py >= clothH)
                continue;

            int? leftEdge = null;
            int? rightEdge = null;
            for (var x = ox; x < ox + tile && x < clothW; x++)
            {
                if (original[py * origW + x].A < AlphaThreshold)
                    continue;
                leftEdge ??= x;
                rightEdge = x;
            }

            if (wipeLeft && leftEdge is { } lx && lx >= minX && lx <= maxX)
                PaintFillAt(clothing, original, clothW, origW, ox, oy, tile, lx, py, fillColor);
            if (wipeRight && rightEdge is { } rx && rx >= minX && rx <= maxX && rx != leftEdge)
                PaintFillAt(clothing, original, clothW, origW, ox, oy, tile, rx, py, fillColor);
        }

        // 1) Under the breast: always repaint with cloth fill/pattern so the old suit
        //    front-hem cannot survive as a vertical seam (grey-on-grey outlines included).
        //    Near-breast pad: only clear outline-like pixels (do not eat arms/collar).
        for (var py = minY; py <= maxY; py++)
        for (var px = minX; px <= maxX; px++)
        {
            var underBreast = px < breastW && py < breastH
                              && breast[py * breastW + px].A >= AlphaThreshold;
            var nearBreast = underBreast
                             || HasBreastNeighbor(breast, breastW, breastH, ox, oy, tile, px, py);

            if (!nearBreast)
                continue;

            var cIdx = py * clothW + px;
            var cur = clothing[cIdx];

            if (underBreast)
            {
                if (!TrySamplePatternCloth(original, origW, ox, oy, tile, px, py, fillColor, out var breastFill))
                    breastFill = fillColor;
                clothing[cIdx] = breastFill;
                continue;
            }

            // Pad only: remove leftover hem next to breast alpha.
            if (cur.A < AlphaThreshold)
                continue;

            var wasOrigOutline = IsOriginalOutlinePixel(original, origW, ox, oy, tile, px, py)
                                 || IsTonalOutlinePixel(original, origW, ox, oy, tile, px, py, fillColor);
            var looksLikeOutline = fillColor.A >= AlphaThreshold
                                   && Luminance(fillColor) - Luminance(cur) >= 14f;

            if (!wasOrigOutline && !looksLikeOutline)
                continue;

            if (IsClothingOuterRim(clothing, clothW, clothH, ox, oy, tile, px, py))
                continue;

            if (!TrySamplePatternCloth(original, origW, ox, oy, tile, px, py, fillColor, out var sample))
                sample = fillColor;
            clothing[cIdx] = sample;
        }

        // 2) Redraw outline on the outer-facing breast perimeter only.
        for (var py = bMinY; py <= bMaxY; py++)
        for (var px = bMinX; px <= bMaxX; px++)
        {
            if (px >= breastW || py >= breastH || px >= clothW || py >= clothH)
                continue;

            if (breast[py * breastW + px].A < AlphaThreshold)
                continue;

            if (!IsBreastPerimeter4(breast, breastW, breastH, ox, oy, tile, px, py))
                continue;

            if (!IsOuterFacingBreastEdge(breast, breastW, breastH, ox, oy, tile, px, py, bodyCx, bodyCy))
                continue;

            clothing[py * clothW + px] = outline;
        }
    }

    private static void PaintFillAt(
        Span<Rgba32> clothing,
        Span<Rgba32> original,
        int clothW,
        int origW,
        int ox,
        int oy,
        int tile,
        int px,
        int py,
        Rgba32 fillColor)
    {
        if (!TrySamplePatternCloth(original, origW, ox, oy, tile, px, py, fillColor, out var sample))
            sample = fillColor;
        clothing[py * clothW + px] = sample;
    }

    private static bool TryGetBreastBounds(
        Span<Rgba32> breast,
        int breastW,
        int breastH,
        int ox,
        int oy,
        int tile,
        out int minX,
        out int minY,
        out int maxX,
        out int maxY)
    {
        minX = int.MaxValue;
        minY = int.MaxValue;
        maxX = int.MinValue;
        maxY = int.MinValue;
        var found = false;

        for (var y = 0; y < tile; y++)
        for (var x = 0; x < tile; x++)
        {
            var px = ox + x;
            var py = oy + y;
            if (px >= breastW || py >= breastH)
                continue;
            if (breast[py * breastW + px].A < AlphaThreshold)
                continue;

            found = true;
            if (px < minX) minX = px;
            if (py < minY) minY = py;
            if (px > maxX) maxX = px;
            if (py > maxY) maxY = py;
        }

        return found;
    }

    private static bool HasBreastNeighbor(
        Span<Rgba32> breast,
        int breastW,
        int breastH,
        int ox,
        int oy,
        int tile,
        int px,
        int py)
    {
        for (var dy = -1; dy <= 1; dy++)
        for (var dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dy == 0)
                continue;
            var nx = px + dx;
            var ny = py + dy;
            if (nx < ox || ny < oy || nx >= ox + tile || ny >= oy + tile)
                continue;
            if (nx >= breastW || ny >= breastH)
                continue;
            if (breast[ny * breastW + nx].A >= AlphaThreshold)
                return true;
        }

        return false;
    }

    /// <summary>
    /// True when a transparent neighbour lies further from the torso centre than this pixel
    /// (breast tip / lower hem), not the crease against the body.
    /// </summary>
    private static bool IsOuterFacingBreastEdge(
        Span<Rgba32> breast,
        int breastW,
        int breastH,
        int ox,
        int oy,
        int tile,
        int px,
        int py,
        float bodyCx,
        float bodyCy)
    {
        var distHere = Dist2(px + 0.5f, py + 0.5f, bodyCx, bodyCy);

        if (TryOuterNeighbor(breast, breastW, breastH, ox, oy, tile, px + 1, py, bodyCx, bodyCy, distHere))
            return true;
        if (TryOuterNeighbor(breast, breastW, breastH, ox, oy, tile, px - 1, py, bodyCx, bodyCy, distHere))
            return true;
        if (TryOuterNeighbor(breast, breastW, breastH, ox, oy, tile, px, py + 1, bodyCx, bodyCy, distHere))
            return true;
        if (TryOuterNeighbor(breast, breastW, breastH, ox, oy, tile, px, py - 1, bodyCx, bodyCy, distHere))
            return true;

        return false;
    }

    private static bool TryOuterNeighbor(
        Span<Rgba32> breast,
        int breastW,
        int breastH,
        int ox,
        int oy,
        int tile,
        int nx,
        int ny,
        float bodyCx,
        float bodyCy,
        float distHere)
    {
        if (!IsBreastTransparentOrOob(breast, breastW, breastH, ox, oy, tile, nx, ny))
            return false;

        var distOut = Dist2(nx + 0.5f, ny + 0.5f, bodyCx, bodyCy);
        return distOut >= distHere - 0.01f;
    }

    private static float Dist2(float x, float y, float cx, float cy)
    {
        var dx = x - cx;
        var dy = y - cy;
        return dx * dx + dy * dy;
    }

    private static bool IsClothingOuterRim(
        Span<Rgba32> clothing,
        int clothW,
        int clothH,
        int ox,
        int oy,
        int tile,
        int px,
        int py)
    {
        if (clothing[py * clothW + px].A < AlphaThreshold)
            return false;

        return IsClothTransparentOrOob(clothing, clothW, clothH, ox, oy, tile, px + 1, py)
               || IsClothTransparentOrOob(clothing, clothW, clothH, ox, oy, tile, px - 1, py)
               || IsClothTransparentOrOob(clothing, clothW, clothH, ox, oy, tile, px, py + 1)
               || IsClothTransparentOrOob(clothing, clothW, clothH, ox, oy, tile, px, py - 1);
    }

    private static bool IsClothTransparentOrOob(
        Span<Rgba32> clothing,
        int clothW,
        int clothH,
        int ox,
        int oy,
        int tile,
        int nx,
        int ny)
    {
        if (nx < ox || ny < oy || nx >= ox + tile || ny >= oy + tile ||
            nx >= clothW || ny >= clothH)
            return true;

        return clothing[ny * clothW + nx].A < AlphaThreshold;
    }

    private static bool TileHasBreast(
        Span<Rgba32> breast,
        int breastW,
        int breastH,
        int ox,
        int oy,
        int tile)
    {
        return TryGetBreastBounds(breast, breastW, breastH, ox, oy, tile, out _, out _, out _, out _);
    }

    private static bool IsBreastPerimeter4(
        Span<Rgba32> breast,
        int breastW,
        int breastH,
        int ox,
        int oy,
        int tile,
        int px,
        int py)
    {
        // 4-neighbour only (no ReadOnlySpan collection expr — breaks Robust ILVerify).
        return IsBreastTransparentOrOob(breast, breastW, breastH, ox, oy, tile, px + 1, py)
               || IsBreastTransparentOrOob(breast, breastW, breastH, ox, oy, tile, px - 1, py)
               || IsBreastTransparentOrOob(breast, breastW, breastH, ox, oy, tile, px, py + 1)
               || IsBreastTransparentOrOob(breast, breastW, breastH, ox, oy, tile, px, py - 1);
    }

    private static bool IsBreastTransparentOrOob(
        Span<Rgba32> breast,
        int breastW,
        int breastH,
        int ox,
        int oy,
        int tile,
        int nx,
        int ny)
    {
        if (nx < ox || ny < oy || nx >= ox + tile || ny >= oy + tile ||
            nx >= breastW || ny >= breastH)
            return true;

        return breast[ny * breastW + nx].A < AlphaThreshold;
    }

    /// <summary>
    /// Extrapolate cloth pattern past the edge: mirror sample across nearest original pixel.
    /// Never copies outline/fringe colours into the breast fill.
    /// </summary>
    private static bool TrySamplePatternCloth(
        Span<Rgba32> original,
        int origW,
        int ox,
        int oy,
        int tile,
        int px,
        int py,
        Rgba32 fillFallback,
        out Rgba32 sample)
    {
        sample = default;

        if (!TryFindNearestOriginal(original, origW, ox, oy, tile, px, py, out var qx, out var qy))
        {
            if (fillFallback.A < AlphaThreshold)
                return false;
            sample = fillFallback;
            return true;
        }

        // Mirror across the edge: continues stripes / panels outside the original silhouette.
        var mx = 2 * qx - px;
        var my = 2 * qy - py;
        if (mx >= ox && my >= oy && mx < ox + tile && my < oy + tile)
        {
            var mirrored = original[my * origW + mx];
            if (IsUsableFillSample(original, origW, ox, oy, tile, mx, my, mirrored, fillFallback))
            {
                sample = mirrored;
                return true;
            }
        }

        // Walk from Q further into the cloth (away from P) for a solid non-outline fill.
        var idx = qx - px;
        var idy = qy - py;
        var len = MathF.Sqrt(idx * idx + idy * idy);
        if (len > 0.001f)
        {
            var sx = idx / len;
            var sy = idy / len;
            for (var step = 0; step <= 12; step++)
            {
                var x = (int) MathF.Round(qx + sx * step);
                var y = (int) MathF.Round(qy + sy * step);
                if (x < ox || y < oy || x >= ox + tile || y >= oy + tile)
                    break;

                var p = original[y * origW + x];
                if (!IsUsableFillSample(original, origW, ox, oy, tile, x, y, p, fillFallback))
                    continue;

                sample = p;
                return true;
            }
        }

        var q = original[qy * origW + qx];
        if (IsUsableFillSample(original, origW, ox, oy, tile, qx, qy, q, fillFallback))
        {
            sample = q;
            return true;
        }

        if (fillFallback.A < AlphaThreshold)
            return false;

        sample = fillFallback;
        return true;
    }

    private static bool IsUsableFillSample(
        Span<Rgba32> original,
        int origW,
        int ox,
        int oy,
        int tile,
        int x,
        int y,
        Rgba32 p,
        Rgba32 fill)
    {
        // Sheer cloth never reaches the solid-cloth alpha. Rejecting it leaves
        // the fill estimator with no sample, and the breast is painted black.
        var minAlpha = fill.A >= AlphaThreshold && fill.A < SolidClothAlpha
            ? AlphaThreshold
            : SolidClothAlpha;
        if (p.A < minAlpha)
            return false;

        if (IsOriginalOutlinePixel(original, origW, ox, oy, tile, x, y))
            return false;

        // Reject tonal outline (much darker than typical fill).
        if (fill.A >= AlphaThreshold && Luminance(fill) - Luminance(p) >= 28f)
            return false;

        return true;
    }

    private static bool TryFindNearestOriginal(
        Span<Rgba32> original,
        int origW,
        int ox,
        int oy,
        int tile,
        int px,
        int py,
        out int qx,
        out int qy)
    {
        qx = 0;
        qy = 0;
        var best = int.MaxValue;

        for (var y = oy; y < oy + tile; y++)
        for (var x = ox; x < ox + tile; x++)
        {
            if (original[y * origW + x].A < AlphaThreshold)
                continue;

            var d = (x - px) * (x - px) + (y - py) * (y - py);
            if (d >= best)
                continue;

            best = d;
            qx = x;
            qy = y;
        }

        return best != int.MaxValue;
    }

    private static bool IsOriginalOutlinePixel(
        Span<Rgba32> original,
        int origW,
        int ox,
        int oy,
        int tile,
        int x,
        int y)
    {
        var p = original[y * origW + x];
        if (p.A < AlphaThreshold)
            return false;

        // Geometric outline: touches transparency.
        for (var dy = -1; dy <= 1; dy++)
        for (var dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dy == 0)
                continue;

            var nx = x + dx;
            var ny = y + dy;
            if (nx < ox || ny < oy || nx >= ox + tile || ny >= oy + tile)
                return true;

            if (original[ny * origW + nx].A < AlphaThreshold)
                return true;
        }

        return false;
    }

    private static bool IsTonalOutlinePixel(
        Span<Rgba32> original,
        int origW,
        int ox,
        int oy,
        int tile,
        int x,
        int y,
        Rgba32 fill)
    {
        if (fill.A < AlphaThreshold)
            return false;

        var p = original[y * origW + x];
        if (p.A < AlphaThreshold)
            return false;

        if (IsOriginalOutlinePixel(original, origW, ox, oy, tile, x, y))
            return true;

        return Luminance(fill) - Luminance(p) >= 28f;
    }

    private static Rgba32 EstimateOutlineColor(Span<Rgba32> original, int origW, int ox, int oy, int tile)
    {
        var fill = EstimateFillColor(original, origW, ox, oy, tile);
        var sumR = 0;
        var sumG = 0;
        var sumB = 0;
        var sumA = 0;
        var count = 0;
        var opaque = true;

        for (var y = oy; y < oy + tile; y++)
        for (var x = ox; x < ox + tile; x++)
        {
            if (!IsTonalOutlinePixel(original, origW, ox, oy, tile, x, y, fill) &&
                !IsOriginalOutlinePixel(original, origW, ox, oy, tile, x, y))
                continue;

            var p = original[y * origW + x];
            if (p.A < AlphaThreshold)
                continue;

            sumR += p.R;
            sumG += p.G;
            sumB += p.B;
            sumA += p.A;
            if (p.A < SolidClothAlpha)
                opaque = false;
            count++;
        }

        if (count == 0)
            return Darken(fill, 0.72f);

        return AverageCloth(sumR, sumG, sumB, sumA, count, opaque);
    }

    private static Rgba32 EstimateFillColor(Span<Rgba32> original, int origW, int ox, int oy, int tile)
    {
        if (TryAverageFill(original, origW, ox, oy, tile, oy, oy + tile, SolidClothAlpha, skipOutline: true, out var solidInterior))
            return solidInterior;
        if (TryAverageFill(original, origW, ox, oy, tile, oy, oy + tile, SolidClothAlpha, skipOutline: false, out var solid))
            return solid;
        if (TryAverageFill(original, origW, ox, oy, tile, oy, oy + tile, AlphaThreshold, skipOutline: true, out var sheerInterior))
            return sheerInterior;
        if (TryAverageFill(original, origW, ox, oy, tile, oy, oy + tile, AlphaThreshold, skipOutline: false, out var sheer))
            return sheer;

        return default;
    }

    private static Rgba32 EstimateFillColorInBand(
        Span<Rgba32> original,
        int origW,
        int ox,
        int oy,
        int tile,
        int y0,
        int y1Exclusive)
    {
        var yStart = Math.Max(oy, y0);
        var yEnd = Math.Min(oy + tile, y1Exclusive);

        if (TryAverageFill(original, origW, ox, oy, tile, yStart, yEnd, SolidClothAlpha, skipOutline: true, out var solid))
            return solid;
        if (TryAverageFill(original, origW, ox, oy, tile, yStart, yEnd, AlphaThreshold, skipOutline: false, out var sheer))
            return sheer;

        return default;
    }

    private static Rgba32 EstimateOutlineColorInBand(
        Span<Rgba32> original,
        int origW,
        int ox,
        int oy,
        int tile,
        int y0,
        int y1Exclusive,
        Rgba32 fill)
    {
        var sumR = 0;
        var sumG = 0;
        var sumB = 0;
        var sumA = 0;
        var count = 0;
        var opaque = true;
        var yStart = Math.Max(oy, y0);
        var yEnd = Math.Min(oy + tile, y1Exclusive);

        for (var y = yStart; y < yEnd; y++)
        for (var x = ox; x < ox + tile; x++)
        {
            if (!IsTonalOutlinePixel(original, origW, ox, oy, tile, x, y, fill) &&
                !IsOriginalOutlinePixel(original, origW, ox, oy, tile, x, y))
                continue;

            var p = original[y * origW + x];
            if (p.A < AlphaThreshold)
                continue;

            sumR += p.R;
            sumG += p.G;
            sumB += p.B;
            sumA += p.A;
            if (p.A < SolidClothAlpha)
                opaque = false;
            count++;
        }

        if (count == 0)
            return Darken(fill, 0.72f);

        return AverageCloth(sumR, sumG, sumB, sumA, count, opaque);
    }

    private static bool TryAverageFill(
        Span<Rgba32> original,
        int origW,
        int ox,
        int oy,
        int tile,
        int y0,
        int y1Exclusive,
        byte minAlpha,
        bool skipOutline,
        out Rgba32 color)
    {
        var sumR = 0;
        var sumG = 0;
        var sumB = 0;
        var sumA = 0;
        var count = 0;
        var yStart = Math.Max(oy, y0);
        var yEnd = Math.Min(oy + tile, y1Exclusive);

        for (var y = yStart; y < yEnd; y++)
        for (var x = ox; x < ox + tile; x++)
        {
            var p = original[y * origW + x];
            if (p.A < minAlpha)
                continue;
            if (skipOutline && IsOriginalOutlinePixel(original, origW, ox, oy, tile, x, y))
                continue;

            sumR += p.R;
            sumG += p.G;
            sumB += p.B;
            sumA += p.A;
            count++;
        }

        if (count == 0)
        {
            color = default;
            return false;
        }

        color = AverageCloth(sumR, sumG, sumB, sumA, count, opaque: minAlpha >= SolidClothAlpha);
        return true;
    }

    private static Rgba32 AverageCloth(int sumR, int sumG, int sumB, int sumA, int count, bool opaque)
    {
        return new Rgba32(
            (byte) (sumR / count),
            (byte) (sumG / count),
            (byte) (sumB / count),
            opaque ? (byte) 255 : (byte) (sumA / count));
    }

    private static float Luminance(Rgba32 p) => 0.299f * p.R + 0.587f * p.G + 0.114f * p.B;

    private static Rgba32 Darken(Rgba32 c, float factor)
    {
        factor = Math.Clamp(factor, 0f, 1f);
        return new Rgba32(
            (byte) (c.R * factor),
            (byte) (c.G * factor),
            (byte) (c.B * factor),
            c.A);
    }

    private static ResPath NormalizeTexturePath(string path)
    {
        path = path.Replace('\\', '/').Trim('/');
        if (path.StartsWith("Textures/", StringComparison.OrdinalIgnoreCase))
            return new ResPath("/" + path);

        if (path.StartsWith("/Textures/", StringComparison.OrdinalIgnoreCase))
            return new ResPath(path);

        return new ResPath("/Textures/") / path;
    }
}

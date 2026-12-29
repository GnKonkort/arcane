using Content.Client._Arcane.ERP.OrgansAppearance;
using Content.Client._Citadel.Sprite;
using Content.Shared._Citadel.Stains;
using Content.Shared.Humanoid;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Utility;
using Robust.Shared.ContentPack;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Log;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Color = Robust.Shared.Maths.Color;

namespace Content.Client._Citadel.Stains;

/// <summary>
/// Draws reagent spots on the body the same way clothing stains work:
/// a splat overlay tinted by the solution, not a recolor of the skin.
/// Spots are clipped to each body part, including bounced breasts.
/// </summary>
public sealed class BodyStainVisualsSystem : EntitySystem
{
    private static readonly HumanoidVisualLayers[] BodyLayers =
    [
        HumanoidVisualLayers.Groin,
        HumanoidVisualLayers.Chest,
        HumanoidVisualLayers.Head,
        HumanoidVisualLayers.RArm,
        HumanoidVisualLayers.LArm,
        HumanoidVisualLayers.RLeg,
        HumanoidVisualLayers.LLeg,
        HumanoidVisualLayers.LFoot,
        HumanoidVisualLayers.RFoot,
        HumanoidVisualLayers.LHand,
        HumanoidVisualLayers.RHand,
    ];

    private static readonly string[] BreastLayers =
    [
        "erp_breasts",
        "erp_breasts_L",
        "erp_breasts_R",
    ];

    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly SharedBodyStainSystem _bodyStain = default!;
    [Dependency] private readonly ErpBreastBounceSystem _breasts = default!;
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly SpriteTextureLifetimeSystem _textures = default!;
    [Dependency] private readonly IResourceManager _resources = default!;

    private readonly Dictionary<string, Image<Rgba32>?> _sheets = new();
    private readonly Dictionary<(EntityUid Uid, string Layer), StainLayerVisual> _visuals = new();
    private Image<Rgba32>? _breastStainScratch;
    private ISawmill _sawmill = default!;

    public override void Initialize()
    {
        base.Initialize();
        // Breast bounce installs the current frame before this overlay clips spots to it.
        UpdatesAfter.Add(typeof(ErpBreastBounceSystem));
        _sawmill = LogManager.GetSawmill("body.stain");
        SubscribeLocalEvent<BodyStainComponent, ComponentShutdown>(OnShutdown);
    }

    public override void Shutdown()
    {
        var keys = new List<(EntityUid Uid, string Layer)>(_visuals.Keys);
        foreach (var key in keys)
        {
            if (TryComp<SpriteComponent>(key.Uid, out var sprite))
                HideLayer(key.Uid, sprite, key.Layer);
            else if (_visuals.Remove(key, out var visual))
            {
                LogTextureDispose("shutdown", key.Uid, key.Layer, visual.Texture);
                _textures.Release(visual.Texture, key.Uid);
            }
        }

        _visuals.Clear();

        foreach (var sheet in _sheets.Values)
            sheet?.Dispose();

        _sheets.Clear();
        _breastStainScratch?.Dispose();
        _breastStainScratch = null;
        base.Shutdown();
    }

    public override void FrameUpdate(float frameTime)
    {
        var query = EntityQueryEnumerator<BodyStainComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out _, out var sprite))
            UpdateEntity(uid, sprite);
    }

    private void OnShutdown(Entity<BodyStainComponent> ent, ref ComponentShutdown args)
    {
        if (TryComp<SpriteComponent>(ent.Owner, out var sprite))
            ClearLayers(ent.Owner, sprite);
        else
            DropVisuals(ent.Owner);
    }

    private void UpdateEntity(EntityUid uid, SpriteComponent sprite)
    {
        if (!_bodyStain.TryGetStainVisual(uid, out var stainColor, out var degree))
        {
            ClearLayers(uid, sprite);
            return;
        }

        var dir = CurrentDirection(uid);
        foreach (var layer in BodyLayers)
            SyncBodyLayer(uid, sprite, layer, stainColor, degree, dir);

        foreach (var layer in BreastLayers)
            SyncBreastLayer(uid, sprite, layer, stainColor, degree, dir);
    }

    private void SyncBodyLayer(
        EntityUid uid,
        SpriteComponent sprite,
        HumanoidVisualLayers layer,
        Color stainColor,
        int degree,
        RsiDirection dir)
    {
        var stainKey = $"body_stain_{layer}";
        if (!_sprite.LayerMapTryGet((uid, sprite), layer, out var sourceIdx, false))
        {
            HideLayer(uid, sprite, stainKey);
            return;
        }

        SyncResolvedLayer(uid, sprite, sourceIdx, layer.ToString(), layer, stainKey, stainColor, degree, dir);
    }

    private void SyncBreastLayer(
        EntityUid uid,
        SpriteComponent sprite,
        string layer,
        Color stainColor,
        int degree,
        RsiDirection dir)
    {
        var stainKey = $"body_stain_{layer}";
        if (!_sprite.LayerMapTryGet((uid, sprite), layer, out var sourceIdx, false))
        {
            HideLayer(uid, sprite, stainKey);
            return;
        }

        SyncBreastStain(uid, sprite, sourceIdx, layer, stainKey, stainColor, degree, dir);
    }

    private void SyncResolvedLayer(
        EntityUid uid,
        SpriteComponent sprite,
        int sourceIdx,
        string sourceKey,
        object layerSeed,
        string stainKey,
        Color stainColor,
        int degree,
        RsiDirection dir)
    {
        if (!_sprite.TryGetLayer((uid, sprite), sourceIdx, out var source, false) || !source.Visible)
        {
            HideLayer(uid, sprite, stainKey);
            return;
        }

        if (!TryBuildMask(uid, sourceKey, source, dir, out var mask, out var maskKey, out var ownsMask))
        {
            HideLayer(uid, sprite, stainKey);
            return;
        }

        try
        {
            ApplyMask(uid, sprite, source, sourceIdx, layerSeed, stainKey, stainColor, degree, dir, mask, maskKey);
        }
        finally
        {
            if (ownsMask)
                mask.Dispose();
        }
    }

    private void SyncBreastStain(
        EntityUid uid,
        SpriteComponent sprite,
        int sourceIdx,
        string layer,
        string stainKey,
        Color stainColor,
        int degree,
        RsiDirection dir)
    {
        if (!_sprite.TryGetLayer((uid, sprite), sourceIdx, out var source, false) || !source.Visible)
        {
            HideLayer(uid, sprite, stainKey);
            return;
        }

        if (!TryGetBreastRestFrame(uid, source, dir, out var rest, out var restKey))
        {
            HideLayer(uid, sprite, stainKey);
            return;
        }

        Image<Rgba32>? spots = null;
        Image<Rgba32>? warped = null;
        try
        {
            spots = BuildSpots(rest, HashCode.Combine(uid.GetHashCode(), "erp_breasts"), degree);
            var drawn = spots;
            var maskKey = restKey;
            if (_breasts.TryWarpBreastStain(uid, layer, spots, _breastStainScratch ??= new Image<Rgba32>(spots.Width, spots.Height), out var poseKey))
            {
                warped = _breastStainScratch;
                drawn = warped;
                maskKey = HashCode.Combine(restKey, poseKey);
            }

            ApplyMask(uid, sprite, source, sourceIdx, layer, stainKey, stainColor, degree, dir, drawn, maskKey, spotsAlreadyBuilt: true);
        }
        finally
        {
            rest.Dispose();
            spots?.Dispose();
        }
    }

    private void ApplyMask(
        EntityUid uid,
        SpriteComponent sprite,
        SpriteComponent.Layer source,
        int sourceIdx,
        object layerSeed,
        string stainKey,
        Color stainColor,
        int degree,
        RsiDirection dir,
        Image<Rgba32> mask,
        int maskKey,
        bool spotsAlreadyBuilt = false)
    {

        if (!_sprite.LayerMapTryGet((uid, sprite), stainKey, out var stainIdx, false))
        {
            stainIdx = _sprite.AddTextureLayer((uid, sprite), Texture.Transparent, sourceIdx + 1);
            _sprite.LayerMapSet((uid, sprite), stainKey, stainIdx);
        }

        var visualKey = (uid, stainKey);
        if (!_visuals.TryGetValue(visualKey, out var visual))
        {
            visual = new StainLayerVisual();
            _visuals[visualKey] = visual;
        }

        var rebuildKey = HashCode.Combine(maskKey, (int) dir, degree, mask.Width, mask.Height);
        if (visual.Texture == null || visual.Key != rebuildKey)
        {
            Image<Rgba32> image;
            var ownsImage = false;
            if (spotsAlreadyBuilt)
            {
                image = mask;
            }
            else
            {
                image = BuildSpots(mask, HashCode.Combine(uid.GetHashCode(), layerSeed), degree);
                ownsImage = true;
            }

            var previous = visual.Texture;
            var uploaded = _textures.Upload(previous, image, "body-stain", uid);
            if (ownsImage)
                image.Dispose();

            if (!ReferenceEquals(previous, uploaded))
                LogTextureDispose("rebuild", uid, stainKey, previous);

            visual.Texture = uploaded;
            visual.Key = rebuildKey;
            _sprite.LayerSetTexture((uid, sprite), stainIdx, uploaded);
        }

        _sprite.LayerSetOffset((uid, sprite), stainIdx, source.Offset);
        _sprite.LayerSetScale((uid, sprite), stainIdx, source.Scale);
        _sprite.LayerSetRotation((uid, sprite), stainIdx, source.Rotation);
        _sprite.LayerSetColor((uid, sprite), stainIdx, stainColor);
        _sprite.LayerSetVisible((uid, sprite), stainIdx, true);
    }

    private bool TryBuildMask(
        EntityUid uid,
        string sourceKey,
        SpriteComponent.Layer source,
        RsiDirection dir,
        out Image<Rgba32> mask,
        out int maskKey,
        out bool ownsMask)
    {
        mask = null!;
        maskKey = 0;
        ownsMask = false;

        if (_breasts.TryGetDrawnBreastFrame(uid, sourceKey, out var breast, out var poseKey) && breast != null)
        {
            mask = breast;
            maskKey = poseKey;
            return true;
        }

        if (!source.State.IsValid || source.ActualRsi is not { } rsi || source.State.Name is not { } stateName)
            return false;

        if (!TryGetSheet(rsi.Path, stateName, out var sheet))
            return false;

        var frameW = rsi.Size.X;
        var frameH = rsi.Size.Y;
        if (frameW <= 0 || frameH <= 0 || sheet.Width < frameW || sheet.Height < frameH)
            return false;

        var directions = 1;
        if (rsi.TryGetState(source.State, out var rsiState))
        {
            directions = rsiState.RsiDirections switch
            {
                RsiDirectionType.Dir4 => 4,
                RsiDirectionType.Dir8 => 8,
                _ => 1,
            };
        }

        var framesPerDir = Math.Max(1, sheet.Width / frameW * (sheet.Height / frameH) / directions);
        var dirIndex = directions == 1 ? 0 : Math.Clamp((int) dir, 0, directions - 1);
        var frame = Math.Clamp(source.AnimationFrame, 0, framesPerDir - 1);
        var index = dirIndex * framesPerDir + frame;
        var columns = Math.Max(1, sheet.Width / frameW);
        var originX = index % columns * frameW;
        var originY = index / columns * frameH;
        if (originX + frameW > sheet.Width || originY + frameH > sheet.Height)
            return false;

        mask = ExtractFrame(sheet, originX, originY, frameW, frameH);
        maskKey = HashCode.Combine(rsi.Path.ToString(), stateName, index);
        ownsMask = true;
        return true;
    }

    private bool TryGetBreastRestFrame(
        EntityUid uid,
        SpriteComponent.Layer source,
        RsiDirection dir,
        out Image<Rgba32> frame,
        out int restKey)
    {
        frame = null!;
        restKey = 0;

        ResPath rsiPath;
        string stateName;
        Vector2i frameSize;
        if (source.State.IsValid && source.ActualRsi is { } rsi && source.State.Name is { } liveState)
        {
            rsiPath = rsi.Path;
            stateName = liveState;
            frameSize = rsi.Size;
        }
        else if (_breasts.TryGetBreastRestRsi(uid, out rsiPath, out stateName))
        {
            frameSize = new Vector2i(32, 32);
        }
        else
        {
            return false;
        }

        if (!TryGetSheet(rsiPath, stateName, out var sheet))
            return false;

        var frameW = frameSize.X;
        var frameH = frameSize.Y;
        if (frameW <= 0 || frameH <= 0 || sheet.Width < frameW || sheet.Height < frameH)
            return false;

        var directions = sheet.Width >= frameW * 2 && sheet.Height >= frameH * 2 ? 4 : 1;
        var dirIndex = directions == 1 ? 0 : Math.Clamp((int) dir, 0, directions - 1);
        var columns = Math.Max(1, sheet.Width / frameW);
        var originX = dirIndex % columns * frameW;
        var originY = dirIndex / columns * frameH;
        if (originX + frameW > sheet.Width || originY + frameH > sheet.Height)
            return false;

        frame = ExtractFrame(sheet, originX, originY, frameW, frameH);
        restKey = HashCode.Combine(rsiPath.ToString(), stateName, dirIndex);
        return true;
    }

    private bool TryGetSheet(ResPath rsiPath, string stateName, out Image<Rgba32> sheet)
    {
        var path = SheetPath(rsiPath, stateName);
        var key = path.ToString();
        if (_sheets.TryGetValue(key, out var cached))
        {
            sheet = cached!;
            return cached != null;
        }

        if (!_resources.TryContentFileRead(path, out var stream))
        {
            _sheets[key] = null;
            sheet = null!;
            return false;
        }

        using (stream)
        {
            var image = Image.Load<Rgba32>(stream);
            _sheets[key] = image;
            sheet = image;
            return true;
        }
    }

    private static ResPath SheetPath(ResPath rsiPath, string stateName)
    {
        var text = rsiPath.ToString().Replace('\\', '/').Trim('/');
        var root = text.StartsWith("Textures/", StringComparison.OrdinalIgnoreCase)
            ? new ResPath("/" + text)
            : new ResPath("/Textures/") / text;
        return root / $"{stateName}.png";
    }

    private static Image<Rgba32> ExtractFrame(Image<Rgba32> sheet, int originX, int originY, int width, int height)
    {
        var frame = new Image<Rgba32>(width, height);
        var src = sheet.GetPixelSpan();
        var dest = frame.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
                dest[y * width + x] = src[(originY + y) * sheet.Width + originX + x];
        }

        return frame;
    }

    private Image<Rgba32> BuildSpots(Image<Rgba32> mask, int seed, int degree)
    {
        var image = new Image<Rgba32>(mask.Width, mask.Height);
        var src = mask.GetPixelSpan();
        var dest = image.GetPixelSpan();
        // Later degrees keep the earlier spots and only add more, so the pattern
        // does not jump when the dirt stage changes.
        var centers = PickSpotCenters(src, mask.Width, mask.Height, seed, degree);

        for (var y = 0; y < mask.Height; y++)
        {
            for (var x = 0; x < mask.Width; x++)
            {
                var i = y * mask.Width + x;
                var alpha = src[i].A < 24 ? (byte) 0 : SpotAlpha(seed, x, y, centers, degree);
                dest[i] = alpha == 0
                    ? new Rgba32(0, 0, 0, 0)
                    : new Rgba32(255, 255, 255, alpha);
            }
        }

        return image;
    }

    private static List<(int X, int Y)> PickSpotCenters(
        Span<Rgba32> src,
        int width,
        int height,
        int seed,
        int degree)
    {
        var opaque = new List<(int X, int Y)>();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (src[y * width + x].A >= 24)
                    opaque.Add((x, y));
            }
        }

        var centers = new List<(int X, int Y)>();
        if (opaque.Count == 0)
            return centers;

        // Stage 1 marks only some parts. Those same parts keep their spot later.
        if (degree <= 1 && (Mix(seed, 99) & 1) == 0)
            return centers;

        var blobs = degree <= 1 ? 1 : degree == 2 ? 3 : 5;
        blobs = Math.Min(opaque.Count, blobs);
        for (var i = 0; i < blobs; i++)
        {
            var pick = opaque[Math.Abs(Mix(seed, i + 1)) % opaque.Count];
            centers.Add(pick);
        }

        return centers;
    }

    private static byte SpotAlpha(int seed, int x, int y, List<(int X, int Y)> centers, int degree)
    {
        var best = 0f;
        for (var i = 0; i < centers.Count; i++)
        {
            var h = Mix(seed, i + 1);
            var cx = centers[i].X;
            var cy = centers[i].Y;
            var grown = i == 0 ? Math.Max(0, degree - 1) : 0;
            var rx = (degree <= 1 ? 1.15f : 1.7f) + ((h >> 16) & 1) * 0.35f + grown * 0.25f;
            var ry = (degree <= 1 ? 1.05f : 1.5f) + ((h >> 19) & 1) * 0.3f + grown * 0.2f;
            if (i > 0 && degree >= 3)
            {
                rx += 0.35f;
                ry += 0.3f;
            }

            var dx = x - cx;
            var dy = y - cy;
            var wobble = ((Mix(seed, x * 17 + y * 31 + i) & 7) - 3) * 0.1f;
            var nx = dx / Math.Max(0.6f, rx + wobble);
            var ny = dy / Math.Max(0.6f, ry - wobble);
            var dist = MathF.Sqrt(nx * nx + ny * ny);
            var strength = 0.5f + 0.45f * (((h >> 8) & 255) / 255f);

            if (dist <= 1f)
            {
                var edge = 1f - dist;
                best = Math.Max(best, strength * (0.28f + 0.72f * edge * edge));
            }
            else if (degree > 1 && (h & 1) == 0 && dx == 0 && dy > 0 && dy <= ry + 1.6f)
            {
                var drip = 1f - (dy - ry) / 2.2f;
                best = Math.Max(best, strength * Math.Clamp(drip, 0.15f, 0.55f));
            }
        }

        return (byte) Math.Clamp((int) MathF.Round(best * 230f), 0, 230);
    }

    private static int Mix(int seed, int value)
    {
        unchecked
        {
            var h = (uint) HashCode.Combine(seed, value);
            h ^= h >> 16;
            h *= 0x7feb352d;
            h ^= h >> 15;
            h *= 0x846ca68b;
            h ^= h >> 16;
            return (int) h;
        }
    }

    private RsiDirection CurrentDirection(EntityUid uid)
    {
        if (!TryComp(uid, out TransformComponent? xform))
            return RsiDirection.South;

        var angle = (_xform.GetWorldRotation(xform) + _eye.CurrentEye.Rotation).Reduced().FlipPositive();
        return SpriteComponent.Layer.GetDirection(RsiDirectionType.Dir4, angle);
    }

    private void HideLayer(EntityUid uid, SpriteComponent sprite, string stainKey)
    {
        if (_sprite.LayerMapTryGet((uid, sprite), stainKey, out var idx, false))
        {
            _sprite.LayerSetTexture((uid, sprite), idx, Texture.Transparent);
            _sprite.LayerSetVisible((uid, sprite), idx, false);
        }

        if (_visuals.Remove((uid, stainKey), out var visual))
        {
            LogTextureDispose("hide", uid, stainKey, visual.Texture);
            _textures.Release(visual.Texture, uid);
        }
    }

    private void ClearLayers(EntityUid uid, SpriteComponent sprite)
    {
        foreach (var layer in BodyLayers)
            HideLayer(uid, sprite, $"body_stain_{layer}");

        foreach (var layer in BreastLayers)
            HideLayer(uid, sprite, $"body_stain_{layer}");
    }

    private void DropVisuals(EntityUid uid)
    {
        var stale = new List<(EntityUid Uid, string Layer)>();
        foreach (var key in _visuals.Keys)
        {
            if (key.Uid == uid)
                stale.Add(key);
        }

        foreach (var key in stale)
        {
            if (_visuals.Remove(key, out var visual))
            {
                LogTextureDispose("drop", key.Uid, key.Layer, visual.Texture);
                _textures.Release(visual.Texture, key.Uid);
            }
        }
    }

    private void LogTextureDispose(string reason, EntityUid? uid, string? layer, OwnedTexture? texture)
    {
        if (texture == null)
            return;

        _sawmill.Debug("Dispose body stain ({0}) entity={1} layer={2} texture={3}", reason, uid, layer, texture);
    }

    private sealed class StainLayerVisual
    {
        public OwnedTexture? Texture;
        public int Key;
    }
}

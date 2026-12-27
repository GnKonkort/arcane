using Content.Shared._Citadel.ERP;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Utility;

namespace Content.Client._Citadel.ERP;

/// <summary>
/// Shows slow leg streams. Vagina leaks only on the south view, anus leaks only on the north view.
/// </summary>
public sealed class BodyCavityLeakOverlaySystem : EntitySystem
{
    private enum Layer : byte
    {
        Vagina,
        Anus,
    }

    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly SharedTransformSystem _xform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BodyCavityComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<BodyCavityComponent, ComponentShutdown>(OnShutdown);
    }

    public override void FrameUpdate(float frameTime)
    {
        var query = EntityQueryEnumerator<BodyCavityComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var cavity, out var sprite, out _))
            UpdateLayers((uid, cavity, sprite));
    }

    private void OnStartup(Entity<BodyCavityComponent> ent, ref ComponentStartup args)
    {
        if (TryComp<SpriteComponent>(ent, out var sprite))
            UpdateLayers((ent.Owner, ent.Comp, sprite));
    }

    private void OnShutdown(Entity<BodyCavityComponent> ent, ref ComponentShutdown args)
    {
        if (!TryComp<SpriteComponent>(ent, out var sprite))
            return;

        RemoveLayer(ent.Owner, sprite, Layer.Vagina);
        RemoveLayer(ent.Owner, sprite, Layer.Anus);
    }

    private void UpdateLayers(Entity<BodyCavityComponent, SpriteComponent> ent)
    {
        var facing = CurrentDirection(ent.Owner);
        UpdateOne(ent, Layer.Vagina, ent.Comp1.VaginaLeak, ent.Comp1.VaginaColor, facing == RsiDirection.South, "vagina");
        UpdateOne(ent, Layer.Anus, ent.Comp1.AnusLeak, ent.Comp1.AnusColor, facing == RsiDirection.North, "anus");
    }

    private void UpdateOne(Entity<BodyCavityComponent, SpriteComponent> ent, Layer layer, float leak, Color color, bool facing, string prefix)
    {
        var sprite = (ent.Owner, ent.Comp2);
        if (!facing || leak <= 0f)
        {
            if (_sprite.LayerMapTryGet(sprite, layer, out var hidden, false))
                _sprite.LayerSetVisible(sprite, hidden, false);
            return;
        }

        var size = leak < 0.4f ? "small" : leak < 0.75f ? "medium" : "large";
        var state = $"{prefix}_{size}";
        if (!_sprite.LayerMapTryGet(sprite, layer, out var index, false))
        {
            index = _sprite.AddLayer(sprite, new SpriteSpecifier.Rsi(new("/Textures/_Citadel/Effects/body_cavity_leak.rsi"), state));
            _sprite.LayerMapSet(sprite, layer, index);
            _sprite.LayerSetAutoAnimated(sprite, index, true);
        }
        else
        {
            _sprite.LayerSetRsiState(sprite, index, state);
        }

        if (color.A <= 0f)
            color = Color.White;

        _sprite.LayerSetColor(sprite, index, color);
        _sprite.LayerSetVisible(sprite, index, true);
    }

    private void RemoveLayer(EntityUid uid, SpriteComponent sprite, Layer layer)
    {
        if (_sprite.LayerMapTryGet((uid, sprite), layer, out var index, false))
            _sprite.RemoveLayer((uid, sprite), index);
    }

    private RsiDirection CurrentDirection(EntityUid uid)
    {
        if (!TryComp(uid, out TransformComponent? xform))
            return RsiDirection.South;

        var angle = (_xform.GetWorldRotation(xform) + _eye.CurrentEye.Rotation).Reduced().FlipPositive();
        return SpriteComponent.Layer.GetDirection(RsiDirectionType.Dir4, angle);
    }
}

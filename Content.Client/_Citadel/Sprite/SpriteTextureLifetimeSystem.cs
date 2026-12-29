using Content.Shared._Citadel.Sprite;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client._Citadel.Sprite;

/// <summary>
/// Frees runtime sprite textures only once no copied sprite still draws them.
/// Sprite copies share the source's texture objects, and drawing a disposed texture crashes the renderer.
/// </summary>
public sealed class SpriteTextureLifetimeSystem : EntitySystem
{
    private const float PruneInterval = 5f;

    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;

    private readonly HashSet<EntityUid> _copies = new();
    private readonly List<EntityUid> _staleCopies = new();
    private readonly List<Retired> _retired = new();
    private readonly HashSet<Texture> _inUse = new(ReferenceEqualityComparer.Instance);
    private float _pruneTimer;
    private bool _shutDown;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SpriteCopiedEvent>(OnCopied);
    }

    public override void Shutdown()
    {
        _shutDown = true;
        foreach (var retired in _retired)
            retired.Resource.Dispose();

        _retired.Clear();
        _copies.Clear();
        base.Shutdown();
    }

    private void OnCopied(SpriteCopiedEvent ev)
    {
        _copies.Add(ev.Copy);
    }

    /// <summary>
    /// Writes <paramref name="image"/> into <paramref name="current"/> when the size matches.
    /// Otherwise creates a new texture and releases the old one.
    /// </summary>
    public OwnedTexture Upload(OwnedTexture? current, Image<Rgba32> image, string name, EntityUid owner)
    {
        if (current != null && current.Width == image.Width && current.Height == image.Height)
        {
            current.SetSubImage(Vector2i.Zero, image);
            return current;
        }

        var next = _clyde.LoadTextureFromImage(image, name);
        Release(current, owner);
        return next;
    }

    /// <summary>
    /// Drops <paramref name="texture"/> from <paramref name="owner"/>'s layers and disposes it
    /// once no copied sprite references it.
    /// </summary>
    public void Release(OwnedTexture? texture, EntityUid? owner = null)
    {
        if (texture != null)
            Retire(texture, texture, owner);
    }

    /// <inheritdoc cref="Release(OwnedTexture?, EntityUid?)"/>
    public void Release(IRenderTexture? target, EntityUid? owner = null)
    {
        if (target != null)
            Retire(target.Texture, target, owner);
    }

    private void Retire(Texture texture, IDisposable resource, EntityUid? owner)
    {
        if (owner is { } uid && TryComp<SpriteComponent>(uid, out var sprite))
        {
            for (var i = 0; i < sprite.LayerData.Count; i++)
            {
                var layer = sprite.LayerData[i];
                if (!ReferenceEquals(layer.Texture, texture))
                    continue;

                if (layer.State.IsValid)
                    layer.Texture = null;
                else
                    _sprite.LayerSetTexture((uid, sprite), i, Texture.Transparent);
            }
        }

        if (_shutDown)
        {
            resource.Dispose();
            return;
        }

        _retired.Add(new Retired(texture, resource));
    }

    public override void FrameUpdate(float frameTime)
    {
        _pruneTimer += frameTime;
        if (_retired.Count == 0 && _pruneTimer < PruneInterval)
            return;

        _pruneTimer = 0f;
        _inUse.Clear();
        _staleCopies.Clear();
        foreach (var copy in _copies)
        {
            if (TerminatingOrDeleted(copy) || !TryComp<SpriteComponent>(copy, out var sprite))
            {
                _staleCopies.Add(copy);
                continue;
            }

            if (_retired.Count == 0)
                continue;

            for (var i = 0; i < sprite.LayerData.Count; i++)
            {
                if (sprite.LayerData[i].Texture is { } texture)
                    _inUse.Add(texture);
            }
        }

        foreach (var copy in _staleCopies)
            _copies.Remove(copy);

        var kept = 0;
        for (var i = 0; i < _retired.Count; i++)
        {
            var retired = _retired[i];
            if (_inUse.Contains(retired.Texture))
                _retired[kept++] = retired;
            else
                retired.Resource.Dispose();
        }

        _retired.RemoveRange(kept, _retired.Count - kept);
        _inUse.Clear();
    }

    private readonly record struct Retired(Texture Texture, IDisposable Resource);
}

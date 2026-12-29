namespace Content.Shared._Citadel.Sprite;

/// <summary>
/// Broadcast after a sprite's layers were copied onto another entity.
/// The copy shares the source layers' textures, so runtime textures must outlive it.
/// </summary>
public readonly record struct SpriteCopiedEvent(EntityUid Copy);

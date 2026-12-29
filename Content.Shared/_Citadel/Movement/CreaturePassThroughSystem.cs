using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Physics.Events;

namespace Content.Shared._Citadel.Movement;

/// <summary>
/// Lets people and animals walk through each other. Walls, doors, and other obstacles still collide.
/// </summary>
public sealed class CreaturePassThroughSystem : EntitySystem
{
    public override void Initialize()
    {
        SubscribeLocalEvent<MobCollisionComponent, PreventCollideEvent>(OnPreventCollide);
        SubscribeLocalEvent<MobCollisionComponent, AttemptMobCollideEvent>(OnAttemptCollide);
        SubscribeLocalEvent<MobCollisionComponent, AttemptMobTargetCollideEvent>(OnAttemptTargetCollide);
    }

    private void OnPreventCollide(Entity<MobCollisionComponent> ent, ref PreventCollideEvent args)
    {
        if (!HasComp<MobCollisionComponent>(args.OtherEntity))
            return;

        // Soft fixtures still touch so fire can spread. Hard fixtures no longer block another creature.
        if (args.OurFixture.Hard || args.OtherFixture.Hard)
            args.Cancelled = true;
    }

    private void OnAttemptCollide(Entity<MobCollisionComponent> ent, ref AttemptMobCollideEvent args)
    {
        args.Cancelled = true;
    }

    private void OnAttemptTargetCollide(Entity<MobCollisionComponent> ent, ref AttemptMobTargetCollideEvent args)
    {
        args.Cancelled = true;
    }
}

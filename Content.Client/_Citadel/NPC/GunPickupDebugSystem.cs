using Content.Client.Animations;
using Content.Shared._Citadel.CCVars;
using Content.Shared.ActionBlocker;
using Content.Shared.Ghost;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Item;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Client.GameObjects;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.ContentPack;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Spawners;
using Robust.Shared.Utility;

namespace Content.Client._Citadel.NPC;

/// <summary>
/// Client log for gun pickup attempts, including aghost. Toggle with citadel.gun_pickup_debug_client.
/// Writes through UserData because the client sandbox cannot use System.IO.File.
/// </summary>
public sealed class GunPickupDebugSystem : EntitySystem
{
    private static readonly object DebugLock = new();
    private static readonly ResPath DebugPath = new("/npc-gun-debug-client.txt");

    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly IResourceManager _resources = default!;

    private ISawmill _sawmill = default!;
    private bool _enabled = true;

    private const float GhostScanInterval = 3f;
    private float _ghostTimer;
    private HashSet<EntityUid> _suspects = new();
    private readonly HashSet<EntityUid> _reported = new();

    public override void Initialize()
    {
        base.Initialize();
        _sawmill = Logger.GetSawmill("npc.gun.client");
        Subs.CVar(_cfg, CitadelCCVars.GunPickupDebugClient, value => _enabled = value, true);

        SubscribeLocalEvent<InteractionAttemptEvent>(OnInteractAttempt);
        SubscribeLocalEvent<GunComponent, InteractHandEvent>(OnGunInteractHand);
        SubscribeLocalEvent<HandsComponent, DidEquipHandEvent>(OnPickup);
        SubscribeLocalEvent<HandsComponent, DidUnequipHandEvent>(OnUnequip);
    }

    /// <summary>
    /// Reports client-only entities that look like a gun and survive two scans. Every real effect is gone by then.
    /// </summary>
    public override void FrameUpdate(float frameTime)
    {
        _ghostTimer += frameTime;
        if (!_enabled || _ghostTimer < GhostScanInterval)
            return;

        _ghostTimer = 0f;
        var current = new HashSet<EntityUid>();
        var query = AllEntityQuery<SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var sprite, out var xform))
        {
            if (!IsClientSide(uid) || xform.MapUid == null || sprite.BaseRSI?.Path.ToString().Contains("Weapons/Guns") != true)
                continue;

            current.Add(uid);
            if (_suspects.Contains(uid) && _reported.Add(uid))
                Write($"client-ghost-gun ent={Describe(uid)} parent={Describe(xform.ParentUid)} paused={Paused(uid)} visible={sprite.Visible} pickupClone={HasComp<EntityPickupAnimationComponent>(uid)} despawn={HasComp<TimedDespawnComponent>(uid)}");
        }

        _suspects = current;
        _reported.IntersectWith(current);
    }

    private void OnInteractAttempt(ref InteractionAttemptEvent args)
    {
        if (!_enabled || args.Target is not { } target || !HasComp<GunComponent>(target))
            return;

        Write($"client-interact-attempt user={Describe(args.Uid)} gun={Describe(target)} cancelled={args.Cancelled} {DescribeUser(args.Uid)} {DescribeGunPlace(target)}");
    }

    private void OnGunInteractHand(EntityUid uid, GunComponent component, InteractHandEvent args)
    {
        if (!_enabled)
            return;

        var held = _hands.IsHolding(args.User, uid);
        Write($"client-world-click user={Describe(args.User)} gun={Describe(uid)} handled={args.Handled} heldAfter={held} {DescribeUser(args.User)} {DescribePickup(args.User, uid)} {DescribeGunPlace(uid)}");
    }

    private void OnPickup(EntityUid uid, HandsComponent component, DidEquipHandEvent args)
    {
        if (!_enabled || !HasComp<GunComponent>(args.Equipped))
            return;

        Write($"client-pickup user={Describe(uid)} gun={Describe(args.Equipped)} hand={args.Hand.Location} {DescribeUser(uid)}");
    }

    private void OnUnequip(EntityUid uid, HandsComponent component, DidUnequipHandEvent args)
    {
        if (!_enabled || !HasComp<GunComponent>(args.Unequipped))
            return;

        Write($"client-unequip user={Describe(uid)} gun={Describe(args.Unequipped)} hand={args.Hand.Location} {DescribeUser(uid)}");
    }

    private string DescribePickup(EntityUid user, EntityUid gun)
    {
        var hands = TryComp<HandsComponent>(user, out var handsComp);
        var active = hands ? _hands.GetActiveHand(user) ?? "none" : "no-hands";
        var emptyActive = hands && active != "none" && _hands.HandIsEmpty((user, handsComp), active);
        var canInteract = _blocker.CanInteract(user, gun);
        var canPickup = _blocker.CanPickup(user, gun);
        var canHold = hands && active != "none" && _hands.CanPickupToHand(user, gun, active, checkActionBlocker: true, showPopup: false, handsComp: handsComp);
        return $"hands={hands} active={active} activeEmpty={emptyActive} canInteract={canInteract} canPickup={canPickup} canHoldActive={canHold}";
    }

    private string DescribeUser(EntityUid user)
    {
        var local = _players.LocalEntity == user;
        var ghost = HasComp<GhostComponent>(user);
        return $"local={local} ghost={ghost}";
    }

    private string DescribeGunPlace(EntityUid gun)
    {
        var parent = Transform(gun).ParentUid;
        var inContainer = _containers.IsEntityInContainer(gun);
        var physics = HasComp<PhysicsComponent>(gun);
        var item = HasComp<ItemComponent>(gun);
        return $"parent={parent} inContainer={inContainer} physics={physics} item={item}";
    }

    private string Describe(EntityUid uid)
    {
        var proto = Prototype(uid)?.ID ?? "no-proto";
        return $"{ToPrettyString(uid)} proto={proto}";
    }

    private void Write(string line)
    {
        var text = $"{DateTime.Now:HH:mm:ss.fff} [npc.gun.client] {line}";
        _sawmill.Info(text);
        try
        {
            lock (DebugLock)
            {
                _resources.UserData.AppendAllText(DebugPath, text + Environment.NewLine);
            }
        }
        catch (Exception ex)
        {
            _sawmill.Error($"client gun debug file failed: {ex.Message}");
        }
    }
}

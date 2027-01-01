using System.IO;
using Content.Server.NPC.HTN;
using Content.Shared._Citadel.CCVars;
using Content.Shared.Ghost;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Server log for NPC gun and inventory actions. Toggle with citadel.npc_gun_debug.
/// </summary>
public sealed class NpcGunDebugSystem : EntitySystem
{
    private static readonly object DebugLock = new();
    private static string? DebugPath;

    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedGunSystem _gun = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;

    private ISawmill _sawmill = default!;
    private bool _enabled = true;

    public bool Enabled => _enabled;

    public override void Initialize()
    {
        base.Initialize();
        _sawmill = Logger.GetSawmill("npc.gun");
        Subs.CVar(_cfg, CitadelCCVars.NpcGunDebug, value => _enabled = value, true);

        SubscribeLocalEvent<GunComponent, ComponentStartup>(OnGunStartup);
        SubscribeLocalEvent<GunComponent, ActivateInWorldEvent>(OnGunActivate);
        SubscribeLocalEvent<GunComponent, InteractHandEvent>(OnGunInteractHand);
        SubscribeLocalEvent<GunComponent, InteractUsingEvent>(OnGunInteractUsing);
        SubscribeLocalEvent<GunComponent, UseInHandEvent>(OnGunUseInHand);
        SubscribeLocalEvent<GunComponent, DroppedEvent>(OnGunDropped);
        SubscribeLocalEvent<GunComponent, ItemWieldedEvent>(OnGunWielded);
        SubscribeLocalEvent<GunComponent, ItemUnwieldedEvent>(OnGunUnwielded);
        SubscribeLocalEvent<HTNComponent, DidEquipHandEvent>(OnNpcPickup);
        SubscribeLocalEvent<HTNComponent, DidUnequipHandEvent>(OnNpcUnequip);
        SubscribeLocalEvent<HandsComponent, DidEquipHandEvent>(OnAnyPickup);
        SubscribeLocalEvent<HandsComponent, DidUnequipHandEvent>(OnAnyUnequip);
    }

    public void LogAction(EntityUid npc, string action, EntityUid? item = null, string? extra = null)
    {
        if (!_enabled)
            return;

        Write($"{action} npc={Describe(npc)}{FormatItem(item)} {DescribeHands(npc)}{FormatExtra(extra)}");
    }

    public void LogGun(EntityUid npc, EntityUid gun, string action, string? extra = null)
    {
        if (!_enabled)
            return;

        Write($"{action} npc={Describe(npc)} gun={Describe(gun)} {DescribeHands(npc)} {DescribeGunState(gun)}{FormatExtra(extra)}");
    }

    public int CountLooseGuns(EntityUid npc, EntityUid heldGun)
    {
        var proto = Prototype(heldGun)?.ID;
        if (proto == null)
            return 0;

        var count = 0;
        var coords = _transform.GetMapCoordinates(npc);
        foreach (var ent in _lookup.GetEntitiesInRange(coords, 3.5f))
        {
            if (ent == heldGun || !HasComp<GunComponent>(ent))
                continue;

            if (Prototype(ent)?.ID != proto)
                continue;

            if (_containers.IsEntityInContainer(ent))
                continue;

            count++;
        }

        return count;
    }

    public void WarnIfGunCopies(EntityUid npc, EntityUid gun, int before)
    {
        if (!_enabled)
            return;

        var after = CountLooseGuns(npc, gun);
        if (after <= before)
            return;

        Write($"COPY-SPAWN npc={Describe(npc)} gun={Describe(gun)} looseBefore={before} looseAfter={after} {DescribeGunState(gun)}");
    }

    public string DescribeGunState(EntityUid gun)
    {
        var bolt = "none";
        if (TryComp<ChamberMagazineAmmoProviderComponent>(gun, out var chamber))
            bolt = chamber.BoltClosed switch
            {
                true => "closed",
                false => "open",
                null => "none",
            };

        var chamberEnt = _gun.GetChamberEntity(gun);
        var chamberText = chamberEnt is { } ammo
            ? $"{Describe(ammo)} spent={IsSpent(ammo)}"
            : "empty";

        var mag = _gun.GetMagazineEntity(gun);
        var magText = mag is { } magUid ? Describe(magUid) : "none";
        var wielded = TryComp<WieldableComponent>(gun, out var wieldable) ? wieldable.Wielded.ToString() : "n/a";

        return $"bolt={bolt} chamber={chamberText} mag={magText} wielded={wielded}";
    }

    private void OnGunStartup(EntityUid uid, GunComponent component, ComponentStartup args)
    {
        if (!_enabled || _containers.IsEntityInContainer(uid))
            return;

        if (!TryFindNearbyNpc(uid, out var npc))
            return;

        LogGun(npc, uid, "gun-spawn");
    }

    private void OnGunActivate(EntityUid uid, GunComponent component, ActivateInWorldEvent args)
    {
        if (!_enabled)
            return;

        LogGun(args.User, uid, "world-activate", UserTag(args.User));
    }

    private void OnGunInteractHand(EntityUid uid, GunComponent component, InteractHandEvent args)
    {
        if (!_enabled)
            return;

        LogGun(args.User, uid, "world-click", UserTag(args.User));
    }

    private void OnGunUseInHand(EntityUid uid, GunComponent component, UseInHandEvent args)
    {
        if (!_enabled)
            return;

        LogGun(args.User, uid, "use-in-hand", UserTag(args.User));
    }

    private void OnGunInteractUsing(EntityUid uid, GunComponent component, InteractUsingEvent args)
    {
        if (!_enabled)
            return;

        LogGun(args.User, uid, "world-interact-using", $"used={Describe(args.Used)} {UserTag(args.User)}");
    }

    private void OnGunDropped(EntityUid uid, GunComponent component, DroppedEvent args)
    {
        if (!_enabled)
            return;

        LogGun(args.User, uid, "gun-drop", UserTag(args.User));
    }

    private void OnGunWielded(EntityUid uid, GunComponent component, ref ItemWieldedEvent args)
    {
        if (!_enabled || !HasComp<HTNComponent>(args.User))
            return;

        LogGun(args.User, uid, "wield");
    }

    private void OnGunUnwielded(EntityUid uid, GunComponent component, ref ItemUnwieldedEvent args)
    {
        if (!_enabled || !HasComp<HTNComponent>(args.User))
            return;

        LogGun(args.User, uid, "unwield", $"force={args.Force}");
    }

    private void OnNpcPickup(EntityUid uid, HTNComponent component, DidEquipHandEvent args)
    {
        if (!_enabled)
            return;

        var action = HasComp<GunComponent>(args.Equipped) ? "pickup-gun" : "pickup";
        LogAction(uid, action, args.Equipped, $"hand={args.Hand.Location}");
    }

    private void OnNpcUnequip(EntityUid uid, HTNComponent component, DidUnequipHandEvent args)
    {
        if (!_enabled)
            return;

        var action = HasComp<GunComponent>(args.Unequipped) ? "unequip-gun" : "unequip";
        LogAction(uid, action, args.Unequipped, $"hand={args.Hand.Location}");
    }

    private void OnAnyPickup(EntityUid uid, HandsComponent component, DidEquipHandEvent args)
    {
        if (!_enabled || HasComp<HTNComponent>(uid) || !HasComp<GunComponent>(args.Equipped))
            return;

        LogAction(uid, "pickup-gun", args.Equipped, $"hand={args.Hand.Location} {UserTag(uid)}");
    }

    private void OnAnyUnequip(EntityUid uid, HandsComponent component, DidUnequipHandEvent args)
    {
        if (!_enabled || HasComp<HTNComponent>(uid) || !HasComp<GunComponent>(args.Unequipped))
            return;

        LogAction(uid, "unequip-gun", args.Unequipped, $"hand={args.Hand.Location} {UserTag(uid)}");
    }

    private string UserTag(EntityUid user)
    {
        if (HasComp<HTNComponent>(user))
            return "user=npc";

        if (HasComp<GhostComponent>(user))
            return "user=ghost";

        return "user=player";
    }

    private bool TryFindNearbyNpc(EntityUid item, out EntityUid npc)
    {
        npc = default;
        var coords = _transform.GetMapCoordinates(item);
        foreach (var ent in _lookup.GetEntitiesInRange(coords, 3.5f))
        {
            if (!HasComp<HTNComponent>(ent))
                continue;

            npc = ent;
            return true;
        }

        return false;
    }

    private string DescribeHands(EntityUid npc)
    {
        var active = _hands.GetActiveHand(npc) ?? "none";
        var held = new List<string>();
        foreach (var hand in _hands.EnumerateHands(npc))
        {
            if (_hands.TryGetHeldItem(npc, hand, out var item))
                held.Add($"{hand}={Describe(item.Value)}");
            else
                held.Add($"{hand}=empty");
        }

        return $"activeHand={active} hands=[{string.Join(", ", held)}]";
    }

    private string Describe(EntityUid uid)
    {
        var proto = Prototype(uid)?.ID ?? "no-proto";
        return $"{ToPrettyString(uid)} proto={proto}";
    }

    private string FormatItem(EntityUid? item)
    {
        return item is { } uid ? $" item={Describe(uid)}" : string.Empty;
    }

    private static string FormatExtra(string? extra)
    {
        return string.IsNullOrEmpty(extra) ? string.Empty : $" {extra}";
    }

    private bool IsSpent(EntityUid ammo)
    {
        return TryComp<CartridgeAmmoComponent>(ammo, out var cartridge) && cartridge.Spent;
    }

    private void Write(string line)
    {
        var text = $"{DateTime.Now:HH:mm:ss.fff} [npc.gun] {line}";
        _sawmill.Info(text);
        try
        {
            lock (DebugLock)
            {
                DebugPath ??= Path.Combine(AppContext.BaseDirectory, "logs", "npc-gun-debug.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(DebugPath)!);
                File.AppendAllText(DebugPath, text + Environment.NewLine);
            }
        }
        catch (Exception ex)
        {
            _sawmill.Error($"npc gun debug file failed: {ex.Message}");
        }
    }
}

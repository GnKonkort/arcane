using System.Linq;
using Content.Shared.Hands.Components;
using Content.Shared.Humanoid;
using Content.Shared.Item;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Server._Citadel.NPC;

public enum NpcSupplyKind : byte
{
    /// <summary>
    /// Another gun with ammo, lying around or on an enemy's body, for an NPC that has nothing left to shoot.
    /// </summary>
    Gun,

    /// <summary>
    /// Ammo for a carried gun on an enemy's body.
    /// </summary>
    BodyAmmo,

    /// <summary>
    /// A box of ammo from a portal of the NPC's side.
    /// </summary>
    PortalAmmo,
}

/// <summary>
/// Where an NPC gets guns and ammo in the field: from the floor, from bodies, and from an invasion portal.
/// </summary>
public sealed partial class NpcCombatGunSystem
{
    private const float SupplyReach = 2f;
    private const float PortalRange = 12f;
    private const int MaxLootedAmmo = 4;

    private static readonly TimeSpan SupplySearchPause = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PortalBoxPause = TimeSpan.FromSeconds(60);

    [Dependency] private readonly NpcInvasionPortalSystem _portals = default!;

    /// <summary>
    /// Finds what to walk to: a gun, a body, or a portal. After an empty search the next one of this kind waits.
    /// </summary>
    public bool TryFindSupply(EntityUid npc, NpcSupplyKind kind, float range, out EntityUid source)
    {
        source = default;
        if (!HasComp<HandsComponent>(npc) || HasComp<NpcBrawlerComponent>(npc))
            return false;

        var timers = EnsureComp<NpcCombatGunComponent>(npc);
        if (timers.NextSupplySearch.TryGetValue(kind, out var next) && _timing.CurTime < next)
            return false;

        var found = kind switch
        {
            NpcSupplyKind.Gun => IsOutOfAmmo(npc) && TryFindGun(npc, range, out source),
            NpcSupplyKind.BodyAmmo => TryFindBodyWithAmmo(npc, range, out source),
            _ => TryFindPortalWithAmmo(npc, PortalRange, out source),
        };
        if (!found)
            timers.NextSupplySearch[kind] = _timing.CurTime + SupplySearchPause;

        return found;
    }

    public bool TryTakeSupply(EntityUid npc, NpcSupplyKind kind, EntityUid source)
    {
        var timers = EnsureComp<NpcCombatGunComponent>(npc);
        timers.NextSupplySearch[kind] = _timing.CurTime + SupplySearchPause;
        if (TerminatingOrDeleted(source) || !_transform.InRange(npc, source, SupplyReach))
            return false;

        var taken = kind switch
        {
            NpcSupplyKind.Gun => TryTakeGun(npc, source),
            NpcSupplyKind.BodyAmmo => TakeAmmoFromBody(npc, source, CarriedGuns(npc).ToArray()) > 0,
            _ => TryTakePortalBox(npc, source),
        };
        if (taken && kind == NpcSupplyKind.PortalAmmo)
            timers.NextSupplySearch[kind] = _timing.CurTime + PortalBoxPause;

        _debug.LogAction(npc, $"supply-{kind}", source, taken ? "ok" : "failed");
        return taken;
    }

    /// <summary>
    /// True when no carried gun can shoot and nothing carried can load one.
    /// </summary>
    private bool IsOutOfAmmo(EntityUid npc)
    {
        return !CarriesUsableGun(npc) && !CanReloadHeldGun(npc) && !CanLoadRounds(npc);
    }

    private bool TryFindGun(EntityUid npc, float range, out EntityUid source)
    {
        var origin = _transform.GetMapCoordinates(npc);
        var sources = _lookup.GetEntitiesInRange<GunComponent>(origin, range)
            .Select(ent => ent.Owner)
            .Where(gun => HasComp<ItemComponent>(gun) && IsWorthTaking(npc, gun, [], range))
            .Concat(FindBodies(npc, range).Where(body => TryPickGun(npc, body, range, out _)))
            .ToArray();
        return TryGetNearestReachable(npc, sources, range, out source);
    }

    /// <summary>
    /// The gun is loaded, or there is ammo for it on the same body or nearby.
    /// </summary>
    private bool IsWorthTaking(EntityUid npc, EntityUid gun, EntityUid[] beside, float range)
    {
        return HasUsableAmmo(gun) ||
               beside.Any(item => IsReloadItem(npc, gun, item)) ||
               TryFindLooseReloadItem(npc, gun, range, out _);
    }

    private bool TryPickGun(EntityUid npc, EntityUid body, float range, out EntityUid gun)
    {
        var items = _inventory.EnumerateCarried(body).ToArray();
        gun = items
            .Where(item => HasComp<GunComponent>(item) && IsWorthTaking(npc, item, items, range))
            .OrderByDescending(HasUsableAmmo)
            .FirstOrDefault();
        return gun.IsValid();
    }

    /// <summary>
    /// Enemies that cannot fight back any more. Nobody searches an ally, a medic may still bring it back.
    /// </summary>
    private IEnumerable<EntityUid> FindBodies(EntityUid npc, float range)
    {
        return _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(_transform.GetMapCoordinates(npc), range)
            .Select(ent => ent.Owner)
            .Where(body => body != npc && _mobState.IsIncapacitated(body) && !_factions.IsEntityFriendly(npc, body));
    }

    private bool TryFindBodyWithAmmo(EntityUid npc, float range, out EntityUid source)
    {
        source = default;
        var guns = CarriedGuns(npc).ToArray();
        if (guns.Length == 0 || !WantsMagazines(npc, guns))
            return false;

        var bodies = FindBodies(npc, range)
            .Where(body => _inventory.EnumerateCarried(body).Any(item => IsAmmoForAny(npc, guns, item)))
            .ToArray();
        return TryGetNearestReachable(npc, bodies, range, out source);
    }

    private bool WantsMagazines(EntityUid npc, EntityUid[] guns)
    {
        return _inventory.EnumerateCarried(npc).Count(item => IsAmmoForAny(npc, guns, item)) < SpareMagazines;
    }

    private bool IsAmmoForAny(EntityUid npc, EntityUid[] guns, EntityUid item)
    {
        return guns.Any(gun => gun != item && IsReloadItem(npc, gun, item));
    }

    private bool TryTakeGun(EntityUid npc, EntityUid source)
    {
        var gun = source;
        var fromBody = !HasComp<GunComponent>(source);
        if (fromBody && !TryPickGun(npc, source, PortalRange, out gun))
            return false;

        // The old gun has no ammo and no chance to get any, so its place goes to the new one.
        foreach (var old in HeldGuns(npc).ToArray())
        {
            TryUnwield(npc, old, "replaced");
            _inventory.TryPutDown(npc, old);
        }

        _inventory.Free(gun);
        if (!_inventory.TryHold(npc, gun) || !_hands.TrySelect(npc, gun))
            return false;

        if (fromBody)
            TakeAmmoFromBody(npc, source, [gun]);

        return true;
    }

    private int TakeAmmoFromBody(EntityUid npc, EntityUid body, EntityUid[] guns)
    {
        var taken = 0;
        foreach (var item in _inventory.EnumerateCarried(body).ToArray())
        {
            if (taken >= MaxLootedAmmo || !IsAmmoForAny(npc, guns, item) || !_inventory.CanStore(npc, item))
                continue;

            _inventory.Free(item);
            if (_inventory.TryStore(npc, item))
                taken++;
        }

        return taken;
    }

    private bool TryFindPortalWithAmmo(EntityUid npc, float range, out EntityUid source)
    {
        source = default;
        if (!_portals.TryFindPortal(npc, range, out var portal) || !WantsBox(npc, out var rounds) || _portals.GetAmmoBox(portal.Value.Comp, rounds) == null)
            return false;

        source = portal.Value.Owner;
        return true;
    }

    /// <summary>
    /// True when the NPC has no box for its guns. Gives the calibers that they take.
    /// </summary>
    private bool WantsBox(EntityUid npc, out HashSet<string> rounds)
    {
        rounds = new HashSet<string>();
        var guns = CarriedGuns(npc).ToArray();
        if (guns.Length == 0)
            return false;

        var carried = _inventory.EnumerateCarried(npc).ToArray();
        var targets = LoadTargets(npc, guns, carried).ToArray();
        foreach (var target in targets)
        {
            if (RoundWhitelist(target)?.Tags is not { } tags)
                continue;

            foreach (var tag in tags)
            {
                rounds.Add(tag);
            }
        }

        return rounds.Count > 0 && !carried.Any(item => IsAmmoBox(npc, guns, targets, item));
    }

    private bool TryTakePortalBox(EntityUid npc, EntityUid source)
    {
        if (!TryComp<NpcInvasionPortalComponent>(source, out var portal) ||
            !WantsBox(npc, out var rounds) ||
            _portals.GetAmmoBox(portal, rounds) is not { } proto)
            return false;

        var box = SpawnNextToOrDrop(proto, npc);
        if (_inventory.TryStore(npc, box))
            return true;

        QueueDel(box);
        return false;
    }
}

using System.Linq;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Tag;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// What an armed NPC does between fights: holsters the gun, collects ammo that fits it, and refills magazines.
/// </summary>
public sealed partial class NpcCombatGunSystem
{
    private const int SpareMagazines = 3;
    private const int SpareBoxes = 1;
    private const int SpareRounds = 8;

    /// <summary>
    /// Rounds loaded by one action. The NPC plans again between actions, so a fight can interrupt loading.
    /// </summary>
    private const int RoundsPerAction = 2;

    private static readonly ProtoId<TagPrototype> ShotgunShell = "ShellShotgun";
    private static readonly TimeSpan HolsterDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AmmoSearchPause = TimeSpan.FromSeconds(3);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;

    /// <summary>
    /// A living enemy is near, or was a few seconds ago.
    /// </summary>
    public bool IsAlert(EntityUid npc, float range)
    {
        var timers = EnsureComp<NpcCombatGunComponent>(npc);
        var finishDowned = TryComp<NpcTacticsComponent>(npc, out var tactics) && tactics.FinishDowned;
        foreach (var hostile in _factions.GetNearbyHostiles(npc, range))
        {
            if (TryComp<MobStateComponent>(hostile, out var state) &&
                !_mobState.IsAlive(hostile, state) &&
                !(finishDowned && _mobState.IsCritical(hostile, state)))
                continue;

            timers.AlertUntil = _timing.CurTime + HolsterDelay;
            return true;
        }

        return _timing.CurTime < timers.AlertUntil;
    }

    public bool CanHolsterGun(EntityUid npc)
    {
        return HeldGuns(npc).Any(gun => _inventory.CanHolster(npc, gun));
    }

    /// <summary>
    /// Puts held guns on the back, into a pocket, or into a bag. A gun that fits nowhere stays in the hand.
    /// </summary>
    public bool TryHolsterGuns(EntityUid npc)
    {
        var holstered = false;
        foreach (var gun in HeldGuns(npc).ToArray())
        {
            if (!_inventory.CanHolster(npc, gun))
                continue;

            TryUnwield(npc, gun, "before holster");
            var done = _inventory.TryHolster(npc, gun);
            _debug.LogGun(npc, gun, "holster", done ? "ok" : "failed");
            holstered |= done;
        }

        return holstered;
    }

    private IEnumerable<EntityUid> HeldGuns(EntityUid npc)
    {
        return _hands.EnumerateHeld(npc).Where(HasComp<GunComponent>);
    }

    private IEnumerable<EntityUid> CarriedGuns(EntityUid npc)
    {
        return _inventory.EnumerateCarried(npc).Where(HasComp<GunComponent>);
    }

    /// <summary>
    /// Finds the nearest ammo worth taking. After an empty search the next one waits, so idle NPCs stay cheap.
    /// </summary>
    public bool TryFindAmmoToTake(EntityUid npc, float range, out EntityUid item)
    {
        item = default;
        var timers = EnsureComp<NpcCombatGunComponent>(npc);
        if (_timing.CurTime < timers.NextAmmoSearch)
            return false;

        if (TryFindLooseAmmo(npc, range, out item))
            return true;

        timers.NextAmmoSearch = _timing.CurTime + AmmoSearchPause;
        return false;
    }

    public bool TryTakeAmmo(EntityUid npc)
    {
        if (!TryFindLooseAmmo(npc, ReloadReach, out var item))
            return false;

        var taken = _inventory.TryStore(npc, item);
        _debug.LogAction(npc, "take-ammo", item, taken ? "ok" : "failed");
        return taken;
    }

    private bool TryFindLooseAmmo(EntityUid npc, float range, out EntityUid item)
    {
        item = default;
        var guns = CarriedGuns(npc).ToArray();
        if (guns.Length == 0)
            return false;

        var carried = _inventory.EnumerateCarried(npc).ToArray();
        var targets = LoadTargets(npc, guns, carried).ToArray();
        var wantsMagazines = carried.Count(other => guns.Any(gun => IsMagazineFor(npc, gun, other))) < SpareMagazines;
        var wantsBoxes = carried.Count(other => IsAmmoBox(npc, guns, targets, other)) < SpareBoxes;
        var wantsRounds = carried.Count(HasComp<CartridgeAmmoComponent>) < SpareRounds;

        var origin = _transform.GetMapCoordinates(npc);
        var found = new HashSet<EntityUid>();
        if (wantsMagazines || wantsBoxes)
        {
            foreach (var ent in _lookup.GetEntitiesInRange<BallisticAmmoProviderComponent>(origin, range))
            {
                if (wantsMagazines && guns.Any(gun => IsUsableMagazine(npc, gun, ent)) ||
                    wantsBoxes && IsAmmoBox(npc, guns, targets, ent))
                    found.Add(ent);
            }
        }

        if (wantsRounds)
        {
            foreach (var ent in _lookup.GetEntitiesInRange<CartridgeAmmoComponent>(origin, range))
            {
                if (targets.Any(target => IsUsableAmmo(ent, RoundWhitelist(target))))
                    found.Add(ent);
            }
        }

        return TryGetNearestReachable(npc, found.Where(ent => _inventory.CanStore(npc, ent)), range, out item);
    }

    public bool CanLoadRounds(EntityUid npc)
    {
        return TryFindRounds(npc, out _, out _);
    }

    /// <summary>
    /// Moves a few carried rounds into a magazine, or into a gun that has no magazine.
    /// </summary>
    public bool TryLoadRounds(EntityUid npc)
    {
        var loaded = 0;
        while (loaded < RoundsPerAction && TryFindRounds(npc, out var target, out var source) && TryLoadRound(npc, target, source))
            loaded++;

        _debug.LogAction(npc, "load-rounds", extra: $"loaded={loaded}");
        return loaded > 0;
    }

    private bool TryFindRounds(EntityUid npc, out EntityUid target, out EntityUid source)
    {
        target = default;
        source = default;
        var guns = CarriedGuns(npc).ToArray();
        if (guns.Length == 0)
            return false;

        var carried = _inventory.EnumerateCarried(npc).ToArray();
        foreach (var candidate in LoadTargets(npc, guns, carried))
        {
            if (!HasRoomForRound(candidate))
                continue;

            foreach (var item in carried)
            {
                if (!IsUsableAmmo(item, RoundWhitelist(candidate)) && !IsAmmoBox(npc, guns, [candidate], item))
                    continue;

                target = candidate;
                source = item;
                return true;
            }
        }

        return false;
    }

    private bool TryLoadRound(EntityUid npc, EntityUid target, EntityUid source)
    {
        var round = source;
        if (!HasComp<CartridgeAmmoComponent>(source))
        {
            var taken = new List<(EntityUid? Entity, IShootable Shootable)>();
            RaiseLocalEvent(source, new TakeAmmoEvent(1, taken, Transform(npc).Coordinates, npc));
            if (taken.Count == 0 || taken[0].Entity is not { } fresh)
                return false;

            round = fresh;
        }

        var loaded = TryComp<BallisticAmmoProviderComponent>(target, out var ballistic)
            ? _gun.TryBallisticInsert((target, ballistic), round, npc)
            : TryComp<RevolverAmmoProviderComponent>(target, out var revolver) &&
              _gun.TryRevolverInsert((target, revolver), round, npc);

        // Back into the box. The round exists now, so the next check sees that it does not fit.
        if (!loaded && round != source && TryComp<BallisticAmmoProviderComponent>(source, out var box))
            _gun.TryBallisticInsert((source, box), round, npc, suppressInsertionSound: true);

        return loaded;
    }

    /// <summary>
    /// Everything carried that takes single rounds: magazines of carried guns, tube-fed guns, and revolvers.
    /// </summary>
    private IEnumerable<EntityUid> LoadTargets(EntityUid npc, EntityUid[] guns, EntityUid[] carried)
    {
        foreach (var gun in guns)
        {
            if (!HasMagazineProvider(gun))
            {
                if (HasComp<BallisticAmmoProviderComponent>(gun) || HasComp<RevolverAmmoProviderComponent>(gun))
                    yield return gun;
            }
            else if (_gun.GetMagazineEntity(gun) is { } inserted && HasComp<BallisticAmmoProviderComponent>(inserted))
            {
                yield return inserted;
            }
        }

        foreach (var item in carried)
        {
            if (guns.Any(gun => IsMagazineFor(npc, gun, item)))
                yield return item;
        }
    }

    private bool HasRoomForRound(EntityUid target)
    {
        if (TryComp<BallisticAmmoProviderComponent>(target, out var ballistic))
            return !_gun.IsFull((target, ballistic));

        return TryComp<RevolverAmmoProviderComponent>(target, out var revolver) && revolver.Chambers.Any(x => x is null);
    }

    private EntityWhitelist? RoundWhitelist(EntityUid target)
    {
        if (TryComp<BallisticAmmoProviderComponent>(target, out var ballistic))
            return ballistic.Whitelist;

        return CompOrNull<RevolverAmmoProviderComponent>(target)?.Whitelist;
    }

    public bool IsShotgun(EntityUid gun)
    {
        return RoundWhitelist(_gun.GetMagazineEntity(gun) ?? gun)?.Tags?.Contains(ShotgunShell) == true;
    }

    /// <summary>
    /// A box holds rounds for one of the targets but does not go into a carried gun itself.
    /// </summary>
    private bool IsAmmoBox(EntityUid npc, EntityUid[] guns, EntityUid[] targets, EntityUid item)
    {
        if (HasComp<GunComponent>(item) ||
            !TryComp<BallisticAmmoProviderComponent>(item, out var box) ||
            !box.MayTransfer ||
            box.Count == 0 ||
            guns.Any(gun => IsMagazineFor(npc, gun, item)))
            return false;

        foreach (var target in targets)
        {
            var accepted = RoundWhitelist(target);

            // Rounds that were never taken out do not exist as entities yet, so the caliber tags are compared.
            if (box.Entities.Count > 0
                ? IsUsableAmmo(box.Entities[^1], accepted)
                : accepted?.Tags is { } tags && box.Whitelist?.Tags is { } boxTags && tags.Any(boxTags.Contains))
                return true;
        }

        return false;
    }
}

using System.IO;
using Content.Goobstation.Maths.FixedPoint;
using Content.Server._Citadel.NPC;
using Content.Server._Citadel.Shower;
using Content.Shared._Arcane.ERP;
using Content.Shared._Arcane.Stains;
using Content.Shared._Arcane.WashingMachine;
using Content.Shared._Citadel.Shower;
using Content.Shared._Citadel.Stains;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Clothing.Components;
using Content.Shared.Inventory;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Storage.Components;
using Content.Shared.Tag;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Washes a dirty visitor. The body and the clothes are checked apart: the body needs a shower, the clothes a machine.
/// </summary>
public sealed class StationVisitorHygieneSystem : EntitySystem
{
    private const float SoapRange = 4f;
    private const float SoapCost = 5f;
    private const float QueueWait = 60f;

    // The beacon is only the place the visitor walks to. The shower is looked for around it.
    private const float BeaconArriveRange = 1.2f;
    private const float ShowerSearchRange = 6f;

    [Dependency] private readonly StationVisitorPrisonSystem _prison = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly NpcInventorySystem _npcInventory = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;
    [Dependency] private readonly SharedBodyStainSystem _bodyStain = default!;
    [Dependency] private readonly SharedCreamPieSystem _creamPie = default!;
    [Dependency] private readonly ShowerSystem _shower = default!;
    [Dependency] private readonly SharedWashingMachineSystem _washer = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly StationVisitorBeaconSystem _beacons = default!;
    [Dependency] private readonly StationVisitorPersonalitySystem _personality = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;

    private static readonly object DebugLock = new();
    private static string? DebugPath;
    private readonly Dictionary<EntityUid, TimeSpan> _delayLogged = new();
    private readonly Dictionary<EntityUid, TimeSpan> _delayDone = new();
    private readonly Dictionary<EntityUid, TimeSpan> _approachLogged = new();

    /// <summary>
    /// Writes a shower-path line even when server file logging is turned off.
    /// </summary>
    public void ShowerDebug(string line)
    {
        var text = $"{DateTime.Now:HH:mm:ss.fff} {line}";
        Log.Info(text);
        try
        {
            lock (DebugLock)
            {
                DebugPath ??= Path.Combine(AppContext.BaseDirectory, "logs", "visitor-shower-debug.txt");
                Directory.CreateDirectory(Path.GetDirectoryName(DebugPath)!);
                File.AppendAllText(DebugPath, text + Environment.NewLine);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"shower debug file failed: {ex.Message}");
        }
    }

    public override void Update(float frameTime)
    {
        // Notice dirt even while a higher need is running, so the wash can start as soon as that need ends.
        var query = EntityQueryEnumerator<StationVisitorComponent>();
        while (query.MoveNext(out var uid, out var visitor))
        {
            if (visitor.Leaving)
                continue;

            NoticeDirt(uid);
        }
    }

    public bool WantsHygiene(EntityUid uid)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.Leaving)
            return false;

        var hygiene = NoticeDirt(uid);
        if (hygiene.HeldClothes.Count > 0 || hygiene.InMachine.Count > 0)
            return true;

        if (hygiene.ReactAt == TimeSpan.Zero)
            return false;

        if (_timing.CurTime < hygiene.ReactAt)
        {
            if (!_delayLogged.TryGetValue(uid, out var logged) || logged != hygiene.ReactAt)
            {
                _delayLogged[uid] = hygiene.ReactAt;
                ShowerDebug($"delay {ToPrettyString(uid)} left={(hygiene.ReactAt - _timing.CurTime).TotalSeconds:0}s");
            }

            return false;
        }

        if (!_delayDone.TryGetValue(uid, out var done) || done != hygiene.ReactAt)
        {
            _delayDone[uid] = hygiene.ReactAt;
            ShowerDebug($"delay finished {ToPrettyString(uid)} body={BodyDirty(uid)} laundry={LaundryNeeded(uid)}");
        }

        return true;
    }

    /// <summary>
    /// Starts the wash delay when the body or the clothes are dirty. Clears it when both are clean.
    /// </summary>
    private StationVisitorHygieneComponent NoticeDirt(EntityUid uid)
    {
        var hygiene = EnsureComp<StationVisitorHygieneComponent>(uid);
        if (hygiene.HeldClothes.Count > 0 || hygiene.InMachine.Count > 0)
            return hygiene;

        if (!BodyDirty(uid) && !LaundryNeeded(uid))
        {
            hygiene.ReactAt = TimeSpan.Zero;
            return hygiene;
        }

        if (hygiene.ReactAt == TimeSpan.Zero)
        {
            hygiene.ReactAt = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(5f, 120f));
            ShowerDebug($"dirt {ToPrettyString(uid)} body={BodyDirty(uid)} laundry={LaundryNeeded(uid)} delay={(hygiene.ReactAt - _timing.CurTime).TotalSeconds:0}s");
        }

        return hygiene;
    }

    /// <summary>
    /// True while this visitor's own clothes are off or in a machine, so the clothes need does not dress them in something else.
    /// </summary>
    public bool HoldsOwnClothes(EntityUid uid)
    {
        return TryComp<StationVisitorHygieneComponent>(uid, out var hygiene)
            && (hygiene.HeldClothes.Count > 0 || hygiene.InMachine.Count > 0);
    }

    public bool FindHygiene(EntityUid uid)
    {
        if (!TryComp<StationVisitorHygieneComponent>(uid, out var hygiene) || !TryComp<StationVisitorComponent>(uid, out var visitor))
            return false;

        // Clothes stay in the machine while the visitor washes. They come back after the wash.
        if (hygiene.InMachine.Count > 0 && hygiene.Machine is { } machine && Exists(machine))
        {
            if (!hygiene.Showered && TryPlanShower(uid, hygiene))
                return true;

            hygiene.Showered = true;
            hygiene.QueueUntil = TimeSpan.Zero;
            _visitors.SetMoveTarget(uid, machine);
            return true;
        }

        if (LaundryNeeded(uid) && TryFindMachine(uid, out var washer))
        {
            hygiene.Machine = washer;
            _visitors.SetMoveTarget(uid, washer);
            Log.Info($"visitor {ToPrettyString(uid)} takes dirty clothes to {ToPrettyString(washer)}");
            return true;
        }

        if (LaundryNeeded(uid))
            Log.Info($"visitor {ToPrettyString(uid)} has dirty clothes and no washing machine");

        // Dirty clothes with no machine do not end the search. A dirty body still goes to a shower or soap.
        if (BodyDirty(uid) || hygiene.HeldClothes.Count > 0)
        {
            ShowerDebug($"search {ToPrettyString(uid)} body={BodyDirty(uid)} held={hygiene.HeldClothes.Count}");
            if (TryPlanShower(uid, hygiene))
                return true;

            if (BodyDirty(uid))
            {
                ShowerDebug($"search failed {ToPrettyString(uid)} no shower near beacon");
                Log.Info($"visitor {ToPrettyString(uid)} has a dirty body and no shower near a shower beacon");
            }

            // Soap washes a dirty body only when no shower can. A machine cleans clothes, so it does not block soap.
            if (BodyDirty(uid) && !AnyShower(uid) && TryFindSoap(uid, out var soap))
            {
                hygiene.Soap = soap;
                if (!_npcInventory.IsWornOrCarried(uid, soap))
                    _visitors.SetMoveTarget(uid, soap);
                else
                    visitor.TravelTarget = null;
                return true;
            }
        }

        visitor.TravelTarget = null;
        return false;
    }

    public VisitorStep HygieneStep(EntityUid uid)
    {
        if (!TryComp<StationVisitorHygieneComponent>(uid, out var hygiene))
            return VisitorStep.Failed;

        if (hygiene.InMachine.Count > 0 && hygiene.Showered)
            return RecoverStep(uid, hygiene);

        if (hygiene.Machine is { } machine && Exists(machine) && LaundryNeeded(uid) && _transform.InRange(uid, machine, 1.6f))
            return LoadStep(uid, hygiene, machine);

        if (hygiene.QueueUntil != TimeSpan.Zero)
            return QueueStep(uid, hygiene);

        if (hygiene.Soap is { } soap && Exists(soap) && BodyDirty(uid))
            return SoapStep(uid, hygiene, soap);

        // Arrived at the beacon. The next find looks for a shower around it.
        if (hygiene.Shower == null && hygiene.QueueBeacon is { } beacon && Exists(beacon)
            && _transform.InRange(uid, beacon, BeaconArriveRange))
        {
            ShowerDebug($"approach {ToPrettyString(uid)} beacon={ToPrettyString(beacon)} arrived");
            return VisitorStep.Done;
        }

        // Wash starts once the visitor stands on the shower tile, close to its center.
        // An already running wash only needs them to stay on that tile.
        if (hygiene.Shower is { } shower && Exists(shower) && OnShowerTile(uid, shower)
            && (hygiene.WashUntil != TimeSpan.Zero
                || _transform.InRange(uid, shower, StationVisitorDriveSystem.ShowerArriveRange)))
            return ShowerStep(uid, hygiene, shower);

        if (hygiene.Shower is { } far && Exists(far))
        {
            if (!_approachLogged.TryGetValue(uid, out var next) || _timing.CurTime >= next)
            {
                _approachLogged[uid] = _timing.CurTime + TimeSpan.FromSeconds(5);
                var dist = Transform(uid).Coordinates.TryDistance(EntityManager, Transform(far).Coordinates, out var d) ? d : -1f;
                ShowerDebug($"approach {ToPrettyString(uid)} shower={ToPrettyString(far)} dist={dist:0.00} need={StationVisitorDriveSystem.ShowerArriveRange:0.00}");
            }
        }

        if (!BodyDirty(uid) && !LaundryNeeded(uid) && hygiene.HeldClothes.Count == 0)
            return VisitorStep.Done;

        ShowerDebug($"step failed {ToPrettyString(uid)} shower={hygiene.Shower} body={BodyDirty(uid)} laundry={LaundryNeeded(uid)}");
        return VisitorStep.Failed;
    }

    public void StopHygiene(EntityUid uid, bool failed)
    {
        if (!TryComp<StationVisitorHygieneComponent>(uid, out var hygiene))
            return;

        FinishShower(uid, hygiene);
        DressHeld(uid, hygiene);
        ReturnSoap(uid, hygiene);
        hygiene.PrivacyUntil = TimeSpan.Zero;
        hygiene.WashUntil = TimeSpan.Zero;
        hygiene.QueueUntil = TimeSpan.Zero;
        hygiene.QueueBeacon = null;
        hygiene.Shower = null;
    }

    private VisitorStep LoadStep(EntityUid uid, StationVisitorHygieneComponent hygiene, EntityUid machine)
    {
        if (!TryComp<WashingMachineComponent>(machine, out var washer) || washer.WashingMachineState != WashingMachineState.Idle || !_power.IsPowered(machine))
            return VisitorStep.Failed;

        if (!TryUndressDirty(uid, hygiene))
            return WaitOrFail(hygiene);

        foreach (var item in hygiene.HeldClothes.ToArray())
        {
            if (!Exists(item) || !IsDirtyCloth(item))
                continue;

            if (!_npcInventory.TryBringToHand(uid, item) && !_npcInventory.IsWornOrCarried(uid, item))
                continue;

            if (!_washer.TryInsertLaundry(machine, uid, item))
                continue;

            hygiene.HeldClothes.Remove(item);
            hygiene.InMachine.Add(item);
        }

        if (hygiene.InMachine.Count == 0)
            return VisitorStep.Failed;

        if (!_washer.TryStartLaundry(machine, uid))
            return VisitorStep.Failed;

        hygiene.Machine = machine;
        return VisitorStep.Done;
    }

    private VisitorStep RecoverStep(EntityUid uid, StationVisitorHygieneComponent hygiene)
    {
        if (hygiene.Machine is not { } machine || !Exists(machine) || !TryComp<WashingMachineComponent>(machine, out var washer))
        {
            hygiene.InMachine.Clear();
            return VisitorStep.Failed;
        }

        if (!_transform.InRange(uid, machine, 1.6f))
            return VisitorStep.Failed;

        if (washer.WashingMachineState == WashingMachineState.Washing)
            return VisitorStep.Running;

        if (washer.WashingMachineState != WashingMachineState.Idle)
            return VisitorStep.Failed;

        foreach (var item in hygiene.InMachine.ToArray())
        {
            if (!Exists(item))
            {
                hygiene.InMachine.Remove(item);
                continue;
            }

            if (TryComp<EntityStorageComponent>(machine, out var storage) && storage.Contents.Contains(item))
                _washer.TryTakeLaundry(machine, item);

            if (_containers.IsEntityInContainer(item))
                continue;

            if (_transform.InRange(uid, item, 2.8f))
                _npcInventory.TryPickupLoose(uid, item);

            if (_npcInventory.IsWornOrCarried(uid, item))
            {
                hygiene.InMachine.Remove(item);
                if (!hygiene.HeldClothes.Contains(item))
                    hygiene.HeldClothes.Add(item);
            }
        }

        if (hygiene.InMachine.Count > 0)
            return VisitorStep.Running;

        DressHeld(uid, hygiene);
        hygiene.Machine = null;
        hygiene.Showered = false;
        return VisitorStep.Done;
    }

    private VisitorStep QueueStep(EntityUid uid, StationVisitorHygieneComponent hygiene)
    {
        if (_timing.CurTime >= hygiene.QueueUntil)
            return VisitorStep.Failed;

        if (hygiene.QueueBeacon is { } beacon && TryFreeShower(uid, beacon, out _))
            return VisitorStep.Done;

        return VisitorStep.Running;
    }

    private VisitorStep SoapStep(EntityUid uid, StationVisitorHygieneComponent hygiene, EntityUid soap)
    {
        if (!_npcInventory.IsWornOrCarried(uid, soap))
        {
            if (!_transform.InRange(uid, soap, 2.8f) || !_npcInventory.TryPickupLoose(uid, soap))
                return VisitorStep.Failed;

            hygiene.SoapBorrowed = true;
        }

        Scrub(uid, soap);
        ReturnSoap(uid, hygiene);
        return BodyDirty(uid) ? VisitorStep.Failed : VisitorStep.Done;
    }

    private VisitorStep ShowerStep(EntityUid uid, StationVisitorHygieneComponent hygiene, EntityUid shower)
    {
        if (hygiene.WashUntil == TimeSpan.Zero)
        {
            if (ShowerTaken(uid, shower))
            {
                ShowerDebug($"shower taken {ToPrettyString(uid)} shower={ToPrettyString(shower)}");
                return VisitorStep.Done;
            }

            // Near the shower beacon other visitors may see the wash. Outside that area the usual privacy rule stays.
            var inArea = InShowerArea(uid);
            if (!TryUndressAll(uid, hygiene, inArea))
            {
                ShowerDebug($"undress wait {ToPrettyString(uid)} shower={ToPrettyString(shower)} inArea={inArea}");
                return WaitOrFail(hygiene);
            }

            ShowerDebug($"undress {ToPrettyString(uid)} shower={ToPrettyString(shower)} inArea={inArea}");
            _shower.SetOn(shower, true, uid);
            hygiene.ShowerStarted = true;
            hygiene.WashUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(15f, 30f));
            hygiene.NextTurn = _timing.CurTime;
            hygiene.PrivacyUntil = TimeSpan.Zero;
            ShowerDebug($"wash start {ToPrettyString(uid)} shower={ToPrettyString(shower)} until={(hygiene.WashUntil - _timing.CurTime).TotalSeconds:0}s");
        }

        if (_timing.CurTime < hygiene.WashUntil)
        {
            // The shower washes whoever stands on its tile. Keep washing here as well while the visit runs.
            WashVisitor(uid);

            if (_timing.CurTime >= hygiene.NextTurn)
            {
                var xform = Transform(uid);
                _transform.SetLocalRotation(uid, xform.LocalRotation + Angle.FromDegrees(90));
                hygiene.NextTurn = _timing.CurTime + TimeSpan.FromSeconds(1);
            }

            return VisitorStep.Running;
        }

        WashVisitor(uid);

        FinishShower(uid, hygiene);
        DressHeld(uid, hygiene);
        ReturnSoap(uid, hygiene);
        hygiene.Shower = null;
        hygiene.Showered = true;
        ShowerDebug($"wash finish {ToPrettyString(uid)} body={BodyDirty(uid)}");
        return VisitorStep.Done;
    }

    private VisitorStep WaitOrFail(StationVisitorHygieneComponent hygiene)
    {
        if (hygiene.PrivacyUntil == TimeSpan.Zero)
            hygiene.PrivacyUntil = _timing.CurTime + TimeSpan.FromSeconds(20);

        return _timing.CurTime < hygiene.PrivacyUntil ? VisitorStep.Running : VisitorStep.Failed;
    }

    /// <summary>
    /// Clears the same body dirt the shower clears.
    /// </summary>
    private void WashVisitor(EntityUid uid)
    {
        _bodyStain.WashBody(uid);
        if (TryComp<CreamPiedComponent>(uid, out var cream) && cream.CreamPied)
            _creamPie.SetCreamPied(uid, cream, false);
        if (HasComp<CumOverlayComponent>(uid))
            RemComp<CumOverlayComponent>(uid);
    }

    private void Scrub(EntityUid uid, EntityUid soap)
    {
        if (!_solution.TryGetSolution(soap, "soap", out var soln, out var solution) || solution.Volume <= 0)
            return;

        var used = _solution.SplitSolution(soln.Value, FixedPoint2.Min(SoapCost, solution.Volume));
        if (used.Volume <= 0)
            return;

        // Soap does not wash a body by itself. The scrub spends the bar and uses the same wash the shower uses.
        _bodyStain.WashBody(uid);
        if (TryComp<CreamPiedComponent>(uid, out var cream) && cream.CreamPied)
            _creamPie.SetCreamPied(uid, cream, false);
        if (HasComp<CumOverlayComponent>(uid))
            RemComp<CumOverlayComponent>(uid);
    }

    private void FinishShower(EntityUid uid, StationVisitorHygieneComponent hygiene)
    {
        if (hygiene.ShowerStarted && hygiene.Shower is { } shower && Exists(shower))
            _shower.SetOn(shower, false, uid);

        hygiene.ShowerStarted = false;
        hygiene.WashUntil = TimeSpan.Zero;
    }

    private bool TryUndressDirty(EntityUid uid, StationVisitorHygieneComponent hygiene)
    {
        if (!InShowerArea(uid) && !_personality.IsPrivate(uid, _transform.GetMapCoordinates(uid)))
            return false;

        foreach (var (item, slot) in WornClothes(uid))
        {
            if (IsDirtyCloth(item))
                UnequipInto(uid, hygiene, item, slot);
        }

        return true;
    }

    private bool TryUndressAll(EntityUid uid, StationVisitorHygieneComponent hygiene, bool showerRoom)
    {
        if (!WearingClothes(uid))
            return true;

        if (!showerRoom && !_personality.IsPrivate(uid, _transform.GetMapCoordinates(uid)))
            return false;

        foreach (var (item, slot) in WornClothes(uid))
            UnequipInto(uid, hygiene, item, slot);

        return true;
    }

    private void UnequipInto(EntityUid uid, StationVisitorHygieneComponent hygiene, EntityUid item, string slot)
    {
        var dependents = new List<(EntityUid Item, string Slot)>();
        if (_inventory.TryGetSlots(uid, out var slots))
        {
            foreach (var definition in slots)
            {
                if (definition.DependsOn == slot && _inventory.TryGetSlotEntity(uid, definition.Name, out var dependent))
                    dependents.Add((dependent.Value, definition.Name));
            }
        }

        if (!_inventory.TryUnequip(uid, slot, silent: true, force: true))
            return;

        Hold(uid, hygiene, item, slot);
        foreach (var (dependent, name) in dependents)
        {
            if (Exists(dependent) && !_npcInventory.IsWornOrCarried(uid, dependent))
                Hold(uid, hygiene, dependent, name);
        }
    }

    private void Hold(EntityUid uid, StationVisitorHygieneComponent hygiene, EntityUid item, string slot)
    {
        if (!hygiene.HeldClothes.Contains(item))
            hygiene.HeldClothes.Add(item);
        hygiene.HeldSlots[item] = slot;
        _npcInventory.TryCarry(uid, item);
    }

    private void DressHeld(EntityUid uid, StationVisitorHygieneComponent hygiene)
    {
        foreach (var item in hygiene.HeldClothes.ToArray())
        {
            if (!Exists(item) || hygiene.InMachine.Contains(item))
                continue;

            if (!_npcInventory.IsWornOrCarried(uid, item))
            {
                if (_containers.IsEntityInContainer(item) || !_transform.InRange(uid, item, 2.8f))
                    continue;
                _npcInventory.TryPickupLoose(uid, item);
            }

            if (hygiene.HeldSlots.TryGetValue(item, out var slot) && _npcInventory.IsWornOrCarried(uid, item))
                _inventory.TryEquip(uid, item, slot, silent: true, force: true);

            if (_npcInventory.IsWornOrCarried(uid, item) || !_transform.InRange(uid, item, 2.8f))
            {
                hygiene.HeldClothes.Remove(item);
                hygiene.HeldSlots.Remove(item);
            }
        }
    }

    private void ReturnSoap(EntityUid uid, StationVisitorHygieneComponent hygiene)
    {
        if (hygiene.SoapBorrowed && hygiene.Soap is { } soap && Exists(soap) && _npcInventory.IsWornOrCarried(uid, soap))
            _npcInventory.TryPutDown(uid, soap);

        hygiene.Soap = null;
        hygiene.SoapBorrowed = false;
    }

    /// <summary>
    /// Walks to the shower beacon first. Beside it, takes a free shower or waits at the beacon.
    /// </summary>
    private bool TryPlanShower(EntityUid uid, StationVisitorHygieneComponent hygiene)
    {
        if (!TryNearestBeacon(uid, out var beacon))
            return false;

        hygiene.QueueBeacon = beacon;
        if (!_transform.InRange(uid, beacon, BeaconArriveRange))
        {
            hygiene.Shower = null;
            hygiene.QueueUntil = TimeSpan.Zero;
            _visitors.SetMoveTarget(uid, beacon);
            ShowerDebug($"beacon found {ToPrettyString(uid)} beacon={ToPrettyString(beacon)} walk");
            return true;
        }

        ShowerDebug($"shower search {ToPrettyString(uid)} beacon={ToPrettyString(beacon)} range={ShowerSearchRange:0}");
        if (TryFreeShower(uid, beacon, out var shower))
        {
            hygiene.Shower = shower;
            hygiene.QueueUntil = TimeSpan.Zero;
            _visitors.SetMoveTarget(uid, shower);
            ShowerDebug($"shower found {ToPrettyString(uid)} beacon={ToPrettyString(beacon)} shower={ToPrettyString(shower)}");
            return true;
        }

        if (!AnyShowerNear(beacon))
        {
            ShowerDebug($"shower search {ToPrettyString(uid)} beacon={ToPrettyString(beacon)} none within {ShowerSearchRange:0}");
            return false;
        }

        ShowerDebug($"shower busy {ToPrettyString(uid)} beacon={ToPrettyString(beacon)} wait");
        hygiene.Shower = null;
        if (hygiene.QueueUntil == TimeSpan.Zero)
            hygiene.QueueUntil = _timing.CurTime + TimeSpan.FromSeconds(QueueWait);

        _visitors.SetMoveTarget(uid, beacon);
        return true;
    }

    private bool AnyShower(EntityUid uid)
    {
        var map = Transform(uid).MapID;
        var beacons = EntityQueryEnumerator<StationVisitorBeaconComponent, TransformComponent>();
        while (beacons.MoveNext(out var beacon, out _, out var xform))
        {
            if (xform.MapID != map || !_prison.Allows(uid, beacon) || !_beacons.Serves(beacon, StationVisitorBeaconPurpose.Shower))
                continue;

            if (AnyShowerNear(beacon))
                return true;
        }

        return false;
    }

    private bool TryNearestBeacon(EntityUid uid, out EntityUid beacon)
    {
        beacon = default;
        var best = float.MaxValue;
        var map = Transform(uid).MapID;
        var beacons = EntityQueryEnumerator<StationVisitorBeaconComponent, TransformComponent>();
        var seen = 0;
        while (beacons.MoveNext(out var candidate, out var beaconComp, out var xform))
        {
            if (xform.MapID != map || !_prison.Allows(uid, candidate))
                continue;

            seen++;
            if (!_beacons.Serves(candidate, StationVisitorBeaconPurpose.Shower))
            {
                ShowerDebug($"beacon skip {ToPrettyString(candidate)} purpose={beaconComp.Purpose} not shower");
                continue;
            }

            if (!Transform(uid).Coordinates.TryDistance(EntityManager, xform.Coordinates, out var distance) || distance >= best)
                continue;

            best = distance;
            beacon = candidate;
        }

        if (!beacon.IsValid())
            ShowerDebug($"beacon lookup {ToPrettyString(uid)} none of {seen} beacons has purpose shower");
        else
            ShowerDebug($"beacon found {ToPrettyString(uid)} beacon={ToPrettyString(beacon)}");

        return beacon.IsValid();
    }

    private bool TryFreeShower(EntityUid uid, EntityUid beacon, out EntityUid shower)
    {
        shower = default;
        var best = float.MaxValue;
        foreach (var ent in _lookup.GetEntitiesInRange(Transform(beacon).Coordinates, ShowerSearchRange))
        {
            if (!HasComp<ShowerComponent>(ent) || ShowerTaken(uid, ent))
                continue;

            if (!Transform(beacon).Coordinates.TryDistance(EntityManager, Transform(ent).Coordinates, out var distance) || distance >= best)
                continue;

            best = distance;
            shower = ent;
        }

        if (!shower.IsValid())
            ShowerDebug($"shower search {ToPrettyString(uid)} beacon={ToPrettyString(beacon)} no free shower");

        return shower.IsValid();
    }

    private bool AnyShowerNear(EntityUid beacon)
    {
        foreach (var ent in _lookup.GetEntitiesInRange(Transform(beacon).Coordinates, ShowerSearchRange))
        {
            if (HasComp<ShowerComponent>(ent))
                return true;
        }

        return false;
    }

    private bool ShowerTaken(EntityUid uid, EntityUid shower)
    {
        var others = EntityQueryEnumerator<StationVisitorHygieneComponent>();
        while (others.MoveNext(out var other, out var hygiene))
        {
            if (other == uid || hygiene.Shower != shower)
                continue;

            if (hygiene.WashUntil != TimeSpan.Zero || hygiene.ShowerStarted)
                return true;

            if (TryComp<StationVisitorDriveComponent>(other, out var drive) && drive.Current == VisitorDrive.Hygiene)
                return true;
        }

        return false;
    }

    /// <summary>
    /// True when the visitor occupies the same grid tile as the shower.
    /// </summary>
    private bool OnShowerTile(EntityUid uid, EntityUid shower)
    {
        var showerXform = Transform(shower);
        if (showerXform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return _transform.InRange(uid, shower, StationVisitorDriveSystem.ShowerArriveRange);

        var mobXform = Transform(uid);
        if (mobXform.GridUid != gridUid)
            return false;

        return _map.TileIndicesFor(gridUid, grid, mobXform.Coordinates) == _map.TileIndicesFor(gridUid, grid, showerXform.Coordinates);
    }

    private bool InShowerArea(EntityUid uid)
    {
        var map = Transform(uid).MapID;
        var beacons = EntityQueryEnumerator<StationVisitorBeaconComponent, TransformComponent>();
        while (beacons.MoveNext(out var beacon, out _, out var beaconXform))
        {
            if (beaconXform.MapID != map || !_beacons.Serves(beacon, StationVisitorBeaconPurpose.Shower))
                continue;

            if (_transform.InRange(uid, beacon, ShowerSearchRange))
                return true;
        }

        return false;
    }

    private bool TryFindMachine(EntityUid uid, out EntityUid machine)
    {
        machine = default;
        var best = float.MaxValue;
        var map = Transform(uid).MapID;
        var query = EntityQueryEnumerator<WashingMachineComponent, TransformComponent>();
        while (query.MoveNext(out var candidate, out var washer, out var xform))
        {
            if (xform.MapID != map || !_prison.Allows(uid, candidate) || washer.WashingMachineState == WashingMachineState.Broken || !_power.IsPowered(candidate))
                continue;

            if (washer.WashingMachineState != WashingMachineState.Idle)
                continue;

            if (!Transform(uid).Coordinates.TryDistance(EntityManager, xform.Coordinates, out var distance) || distance >= best)
                continue;

            best = distance;
            machine = candidate;
        }

        return machine.IsValid();
    }

    private bool TryFindSoap(EntityUid uid, out EntityUid soap)
    {
        soap = default;
        if (_npcInventory.TryFind(uid, item => _tags.HasTag(item, "Soap"), out soap))
            return true;

        var best = SoapRange;
        foreach (var ent in _lookup.GetEntitiesInRange(Transform(uid).Coordinates, SoapRange))
        {
            if (!_tags.HasTag(ent, "Soap") || _containers.IsEntityInContainer(ent) || !_prison.Allows(uid, ent))
                continue;

            if (!Transform(uid).Coordinates.TryDistance(EntityManager, Transform(ent).Coordinates, out var distance) || distance >= best)
                continue;

            best = distance;
            soap = ent;
        }

        return soap.IsValid();
    }

    private bool BodyDirty(EntityUid uid)
    {
        if (_bodyStain.TryGetStainVisual(uid, out _, out _))
            return true;

        if (HasComp<CumOverlayComponent>(uid))
            return true;

        return TryComp<CreamPiedComponent>(uid, out var cream) && cream.CreamPied;
    }

    /// <summary>
    /// Shoes alone do not start a laundry trip. Any other stained worn item does, and then the shoes go in too.
    /// </summary>
    private bool LaundryNeeded(EntityUid uid)
    {
        foreach (var (item, slot) in WornClothes(uid))
        {
            if (slot != "shoes" && IsDirtyCloth(item))
                return true;
        }

        return false;
    }

    private bool IsDirtyCloth(EntityUid item)
    {
        return TryComp<StainableComponent>(item, out var stain)
            && _solution.TryGetSolution(item, stain.SolutionId, out _, out var solution)
            && solution.Volume > 0;
    }

    private bool WearingClothes(EntityUid uid)
    {
        foreach (var _ in WornClothes(uid))
            return true;
        return false;
    }

    private List<(EntityUid Item, string Slot)> WornClothes(EntityUid uid)
    {
        var worn = new List<(EntityUid, string)>();
        if (!_inventory.TryGetSlots(uid, out var slots))
            return worn;

        foreach (var slot in slots)
        {
            if (slot.Name is "id" or "pocket1" or "pocket2")
                continue;

            if (_inventory.TryGetSlotEntity(uid, slot.Name, out var item) && HasComp<ClothingComponent>(item.Value))
                worn.Add((item.Value, slot.Name));
        }

        return worn;
    }
}

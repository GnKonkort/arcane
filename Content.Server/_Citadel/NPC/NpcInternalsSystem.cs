using Content.Server.Atmos.EntitySystems;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared.Atmos.Components;
using Content.Shared.Body.Components;
using Content.Shared.Inventory;
using Content.Shared.Mech.Components;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Soldiers open their air tank where they cannot breathe and close it where they can.
/// </summary>
public sealed class NpcInternalsSystem : EntitySystem
{
    private static readonly EntProtoId Tank = "DoubleEmergencyOxygenTankFilled";
    private static readonly string[] TankSlots = ["pocket1", "pocket2", "suitstorage", "belt"];
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1.5);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly GasTankSystem _tanks = default!;
    [Dependency] private readonly InternalsSystem _internals = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly RespiratorSystem _respirator = default!;

    private TimeSpan _nextCheck;

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + CheckInterval;
        var all = new List<Entity<InternalsComponent, RespiratorComponent>>();
        var query = EntityQueryEnumerator<NpcSquadMemberComponent, InternalsComponent, RespiratorComponent>();
        while (query.MoveNext(out var uid, out _, out var internals, out var respirator))
        {
            // The cabin of a mech has its own air.
            if (!HasComp<ActorComponent>(uid) && !HasComp<MechPilotComponent>(uid) && _mobState.IsAlive(uid))
                all.Add((uid, internals, respirator));
        }

        foreach (var ent in all)
        {
            UpdateTank(ent);
        }
    }

    /// <summary>
    /// Gives an NPC a full tank if it has none. Its outfit must have a mask, otherwise the tank is useless.
    /// </summary>
    public void GiveTank(EntityUid uid)
    {
        if (!TryComp<InternalsComponent>(uid, out var internals) || internals.BreathTools.Count == 0 || _internals.FindBestGasTank(uid) != null)
            return;

        var tank = SpawnNextToOrDrop(Tank, uid);
        foreach (var slot in TankSlots)
        {
            if (_inventory.TryEquip(uid, tank, slot, silent: true, force: true))
                return;
        }

        QueueDel(tank);
    }

    private void UpdateTank(Entity<InternalsComponent, RespiratorComponent> ent)
    {
        var air = _atmosphere.GetContainingMixture(ent.Owner);
        var breathable = air != null && _respirator.CanMetabolizeInhaledAir((ent.Owner, ent.Comp2), air);
        var open = ent.Comp1.GasTankEntity != null;
        if (breathable != open)
            return;

        if (open)
        {
            if (TryComp<GasTankComponent>(ent.Comp1.GasTankEntity, out var used))
                _tanks.DisconnectFromInternals((ent.Comp1.GasTankEntity!.Value, used), ent);

            return;
        }

        if (ent.Comp1.BreathTools.Count == 0 ||
            _internals.FindBestGasTank(ent.Owner) is not { } tank ||
            !_respirator.CanMetabolizeInhaledAir((ent.Owner, ent.Comp2), tank.Comp.Air))
            return;

        _tanks.ConnectToInternals(tank, ent);
        _debug.LogAction(ent, "internals-on", tank);
    }
}

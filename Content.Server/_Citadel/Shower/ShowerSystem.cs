using System.Numerics;
using Content.Goobstation.Maths.FixedPoint;
using Content.Server.Fluids.EntitySystems;
using Content.Shared._Citadel.Shower;
using Content.Shared._Citadel.Stains;
using Content.Shared.Audio;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Fluids.Components;
using Content.Shared._Arcane.ERP;
using Content.Shared.Interaction;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Shower;

public sealed class ShowerSystem : EntitySystem
{
    [Dependency] private readonly SharedAmbientSoundSystem _ambient = default!;
    [Dependency] private readonly SharedBodyStainSystem _bodyStain = default!;
    [Dependency] private readonly SharedCreamPieSystem _creamPie = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly PuddleSystem _puddle = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ShowerComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<ShowerComponent, GetVerbsEvent<ActivationVerb>>(OnGetVerbs);
        SubscribeLocalEvent<ShowerComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ShowerComponent, AnchorStateChangedEvent>(OnAnchorChanged);
        SubscribeLocalEvent<ShowerComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnMapInit(Entity<ShowerComponent> ent, ref MapInitEvent args)
    {
        _ambient.SetAmbience(ent.Owner, ent.Comp.On);
        SyncWater(ent);
        if (ent.Comp.On)
            ent.Comp.NextSteam = _timing.CurTime + TimeSpan.FromSeconds(ent.Comp.SteamDelay);
    }

    private void OnAnchorChanged(Entity<ShowerComponent> ent, ref AnchorStateChangedEvent args)
    {
        SyncWater(ent);
    }

    private void OnShutdown(Entity<ShowerComponent> ent, ref ComponentShutdown args)
    {
        ClearWater(ent.Comp);
    }

    private void OnActivate(Entity<ShowerComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex)
            return;

        Toggle(ent, args.User);
        args.Handled = true;
    }

    private void OnGetVerbs(Entity<ShowerComponent> ent, ref GetVerbsEvent<ActivationVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        args.Verbs.Add(new ActivationVerb
        {
            Text = Loc.GetString(ent.Comp.On ? "shower-verb-turn-off" : "shower-verb-turn-on"),
            Act = () => Toggle(ent, user),
        });
    }

    /// <summary>
    /// Turns the shower on or off. A visitor uses the same switch a player does.
    /// </summary>
    public void SetOn(EntityUid uid, bool on, EntityUid user)
    {
        if (!TryComp<ShowerComponent>(uid, out var shower) || shower.On == on)
            return;

        Toggle((uid, shower), user);
    }

    private void Toggle(Entity<ShowerComponent> ent, EntityUid user)
    {
        ent.Comp.On = !ent.Comp.On;
        Dirty(ent);
        _ambient.SetAmbience(ent.Owner, ent.Comp.On);

        var now = _timing.CurTime;
        ent.Comp.NextPour = now;
        ent.Comp.NextWash = now;
        ent.Comp.NextSteam = now + TimeSpan.FromSeconds(ent.Comp.SteamDelay);
        SyncWater(ent);

        _popup.PopupEntity(
            Loc.GetString(ent.Comp.On ? "shower-turned-on" : "shower-turned-off"),
            ent.Owner,
            user);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<ShowerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var shower, out var xform))
        {
            if (!shower.On || !xform.Anchored)
            {
                if (shower.WaterEffect != null)
                    ClearWater(shower);
                continue;
            }

            if (shower.WaterEffect is not { } water || !Exists(water))
                SyncWater((uid, shower));
            else
                _transform.SetLocalRotation(water, Angle.Zero);

            if (now >= shower.NextPour)
            {
                shower.NextPour = now + TimeSpan.FromSeconds(shower.PourInterval);
                Pour(uid, shower, xform);
            }

            if (now >= shower.NextWash)
            {
                shower.NextWash = now + TimeSpan.FromSeconds(shower.WashInterval);
                WashOccupants(uid, shower, xform);
            }

            if (now >= shower.NextSteam)
            {
                shower.NextSteam = now + TimeSpan.FromSeconds(shower.SteamInterval);
                SpawnSteam(shower, xform);
            }
        }
    }

    private void SyncWater(Entity<ShowerComponent> ent)
    {
        var xform = Transform(ent.Owner);
        if (!ent.Comp.On || !xform.Anchored)
        {
            ClearWater(ent.Comp);
            return;
        }

        if (ent.Comp.WaterEffect is { } existing && Exists(existing))
            return;

        var water = Spawn(ent.Comp.WaterPrototype, xform.Coordinates);
        _transform.SetParent(water, ent.Owner);
        _transform.SetLocalPosition(water, Vector2.Zero);
        _transform.SetLocalRotation(water, Angle.Zero);
        ent.Comp.WaterEffect = water;
    }

    private void ClearWater(ShowerComponent shower)
    {
        if (shower.WaterEffect is { } water && Exists(water))
            QueueDel(water);

        shower.WaterEffect = null;
    }

    private void SpawnSteam(ShowerComponent shower, TransformComponent xform)
    {
        // Two overlapping clouds keep the steam thick while the shower runs.
        for (var i = 0; i < 2; i++)
        {
            var offset = new Vector2(
                _random.NextFloat(-0.22f, 0.22f),
                _random.NextFloat(0.08f, 0.42f));
            var steam = Spawn(shower.SteamPrototype, xform.Coordinates.Offset(offset));
            _transform.SetLocalRotation(steam, Angle.Zero);
        }
    }

    private void Pour(EntityUid uid, ShowerComponent shower, TransformComponent xform)
    {
        var amount = shower.PourAmount;
        if (TryGetTilePuddle(xform, out var puddleUid) &&
            TryComp<PuddleComponent>(puddleUid, out var puddle) &&
            _solution.ResolveSolution(puddleUid, puddle.SolutionName, ref puddle.Solution, out var puddleSolution))
        {
            var room = shower.MaxPuddleVolume - puddleSolution.Volume;
            if (room <= 0)
                return;

            amount = FixedPoint2.Min(amount, room);
        }

        if (amount <= 0)
            return;

        var water = new Solution();
        water.AddReagent("Water", amount);
        _puddle.TrySpillAt(uid, water, out _, sound: false);
    }

    private void WashOccupants(EntityUid uid, ShowerComponent shower, TransformComponent xform)
    {
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return;

        var showerTile = _map.TileIndicesFor(gridUid, grid, xform.Coordinates);
        foreach (var mob in _lookup.GetEntitiesInRange(uid, 0.6f))
        {
            var mobXform = Transform(mob);
            if (mobXform.GridUid != gridUid)
                continue;

            if (_map.TileIndicesFor(gridUid, grid, mobXform.Coordinates) != showerTile)
                continue;

            var washed = false;
            if (HasComp<BodyStainComponent>(mob))
            {
                washed |= _bodyStain.WashBody(mob);
                _bodyStain.SetWet(mob, shower.WetDuration);
            }

            // Water already clears these on touch. Standing under the shower has to
            // do the same, because a still mob does not step through the puddle.
            if (TryComp<CreamPiedComponent>(mob, out var cream) && cream.CreamPied)
            {
                _creamPie.SetCreamPied(mob, cream, false);
                washed = true;
            }

            if (HasComp<CumOverlayComponent>(mob))
            {
                RemComp<CumOverlayComponent>(mob);
                washed = true;
            }

            if (washed)
                _popup.PopupEntity(Loc.GetString("shower-washed-body"), mob, mob);
        }
    }

    private bool TryGetTilePuddle(TransformComponent xform, out EntityUid puddleUid)
    {
        puddleUid = EntityUid.Invalid;
        if (xform.GridUid is not { } gridUid || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        var tile = _map.GetTileRef(gridUid, grid, xform.Coordinates);
        return _puddle.TryGetPuddle(tile, out puddleUid);
    }
}

using Content.Server.Station.Systems;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Popups;
using Content.Shared.UserInterface;
using Robust.Server.GameObjects;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Station console for visitor counts, popularity, pay, and arrival control.
/// </summary>
public sealed class StationVisitorConsoleSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly StationSystem _stations = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly VisitorPresetSystem _presets = default!;

    private float _refresh;

    public override void Initialize()
    {
        SubscribeLocalEvent<StationVisitorConsoleComponent, AfterActivatableUIOpenEvent>(OnUiOpen);

        Subs.BuiEvents<StationVisitorConsoleComponent>(StationVisitorConsoleUiKey.Key, subs =>
        {
            subs.Event<StationVisitorConsoleRecallMessage>(OnRecall);
            subs.Event<StationVisitorConsoleForceCallMessage>(OnForceCall);
            subs.Event<StationVisitorConsoleToggleBanMessage>(OnToggleBan);
            subs.Event<StationVisitorConsoleSetSpawnMessage>(OnSetSpawn);
            subs.Event<StationVisitorConsoleSetLimitMessage>(OnSetLimit);
            subs.Event<StationVisitorConsoleSetLookMessage>(OnSetLook);
        });
    }

    public override void Update(float frameTime)
    {
        _refresh += frameTime;
        if (_refresh < 1f)
            return;

        _refresh = 0f;
        var query = EntityQueryEnumerator<StationVisitorConsoleComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (_ui.IsUiOpen(uid, StationVisitorConsoleUiKey.Key))
                UpdateUi(uid);
        }
    }

    private void OnUiOpen(Entity<StationVisitorConsoleComponent> ent, ref AfterActivatableUIOpenEvent args)
    {
        UpdateUi(ent);
    }

    private void OnRecall(Entity<StationVisitorConsoleComponent> ent, ref StationVisitorConsoleRecallMessage args)
    {
        if (!TryGetStation(ent, out var station))
            return;

        _visitors.RecallAll(station);
        _popup.PopupEntity(Loc.GetString("station-visitor-console-recalled"), ent, args.Actor);
        UpdateUi(ent);
    }

    private void OnForceCall(Entity<StationVisitorConsoleComponent> ent, ref StationVisitorConsoleForceCallMessage args)
    {
        if (!TryGetStation(ent, out var station))
            return;

        if (!_visitors.TryForceCall(station, out var spawned, out var error))
        {
            _popup.PopupEntity(Loc.GetString(error), ent, args.Actor);
            UpdateUi(ent);
            return;
        }

        _popup.PopupEntity(Loc.GetString("station-visitor-console-called", ("count", spawned)), ent, args.Actor);
        UpdateUi(ent);
    }

    private void OnToggleBan(Entity<StationVisitorConsoleComponent> ent, ref StationVisitorConsoleToggleBanMessage args)
    {
        if (!TryGetStation(ent, out var station))
            return;

        var record = _visitors.GetRecord(station);
        _visitors.SetArrivalsBlocked(station, !record.ArrivalsBlocked);
        UpdateUi(ent);
    }

    private void OnSetSpawn(Entity<StationVisitorConsoleComponent> ent, ref StationVisitorConsoleSetSpawnMessage args)
    {
        if (!TryGetStation(ent, out var station))
            return;

        _visitors.SetSpawnMode(station, args.Mode);
        UpdateUi(ent);
    }

    private void OnSetLook(Entity<StationVisitorConsoleComponent> ent, ref StationVisitorConsoleSetLookMessage args)
    {
        if (!TryGetStation(ent, out var station))
            return;

        _visitors.SetLookMode(station, args.Mode);
        UpdateUi(ent);
    }

    private void OnSetLimit(Entity<StationVisitorConsoleComponent> ent, ref StationVisitorConsoleSetLimitMessage args)
    {
        if (!TryGetStation(ent, out var station))
            return;

        _visitors.SetLimit(station, args.Limit);
        UpdateUi(ent);
    }

    private void UpdateUi(EntityUid uid)
    {
        if (!TryGetStation(uid, out var station))
        {
            _ui.SetUiState(uid, StationVisitorConsoleUiKey.Key, new StationVisitorConsoleBuiState(
                0, 0, 0, 0, 250, 0, false, StationVisitorSpawnMode.Both, 0, 0, false, 0f, [], StationVisitorLookMode.Random, _presets.LookCount,
            _presets.CostumeCount));
            return;
        }

        var record = _visitors.GetRecord(station);
        var cooldown = record.NextForcedCall > _timing.CurTime
            ? (int) Math.Ceiling((record.NextForcedCall - _timing.CurTime).TotalSeconds)
            : 0;

        _ui.SetUiState(uid, StationVisitorConsoleUiKey.Key, new StationVisitorConsoleBuiState(
            _visitors.CountVisitors(station),
            record.TotalVisitors,
            record.SuccessfulServices,
            record.Popularity,
            StationVisitorEconomy.BasePay(record.Popularity),
            record.TotalPaid,
            record.ArrivalsBlocked,
            record.SpawnMode,
            cooldown,
            _visitors.MaxVisitors(station),
            record.Limit != null,
            record.ReviewCount == 0 ? 0f : (float) record.StarSum / record.ReviewCount,
            record.Reviews,
            record.LookMode,
            _presets.LookCount,
            _presets.CostumeCount));
    }

    private bool TryGetStation(EntityUid console, out EntityUid station)
    {
        var owning = _stations.GetOwningStation(console);
        if (owning == null)
        {
            station = default;
            return false;
        }

        station = owning.Value;
        return true;
    }
}

using Content.Server.AlertLevel;
using Content.Server.StationEvents.Components;
using Content.Server.StationEvents.Events;
using Content.Shared.GameTicking.Components;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

public sealed class StationVisitorArrivalRule : StationEventSystem<StationVisitorArrivalRuleComponent>
{
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly AlertLevelSystem _alerts = default!;

    protected override void Added(EntityUid uid, StationVisitorArrivalRuleComponent component, GameRuleComponent gameRule, GameRuleAddedEvent args)
    {
        if (!CanArrive())
            return;

        base.Added(uid, component, gameRule, args);
    }

    protected override void Started(EntityUid uid, StationVisitorArrivalRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);

        if (!TryGetRandomStation(out var station, IsGreenStation) || station == null)
        {
            GameTicker.EndGameRule(uid, gameRule);
            return;
        }

        var groupSize = RobustRandom.Next(1, 6);
        if (_visitors.SpawnVisitorGroup(station.Value, groupSize) <= 0)
            GameTicker.EndGameRule(uid, gameRule);
    }

    private bool CanArrive()
    {
        return TryGetRandomStation(out _, IsGreenStation);
    }

    private bool IsGreenStation(EntityUid station)
    {
        return string.Equals(_alerts.GetLevel(station), "green", StringComparison.OrdinalIgnoreCase)
            && _visitors.CanStationReceiveVisitors(station);
    }
}

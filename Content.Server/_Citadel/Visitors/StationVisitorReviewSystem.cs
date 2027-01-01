using System.Linq;
using Content.Server._Citadel.NPC;
using Content.Shared._Citadel.Visitors;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The popularity of the station. It follows from the reviews of departed visitors, and only violence moves it at once.
/// </summary>
public sealed class StationVisitorReviewSystem : EntitySystem
{
    private const int Neutral = 3;
    private const int Unhelped = -25;
    private const float FeelingPerStar = 30f;
    private const int StrongImpression = 30;
    private const int ReasonsTold = 3;
    private const int ReviewsKept = 20;

    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;

    public void Note(EntityUid uid, string reason, int change)
    {
        if (!HasComp<StationVisitorComponent>(uid))
            return;

        var impressions = EnsureComp<StationVisitorReviewComponent>(uid).Impressions;
        if (Math.Abs(change) >= Math.Abs(impressions.GetValueOrDefault(reason)))
            impressions[reason] = change;
    }

    /// <summary>
    /// The visitor goes home and tells how it was.
    /// </summary>
    public void Leave(Entity<StationVisitorComponent> ent)
    {
        var visitor = ent.Comp;
        if (visitor.PopularitySettled || visitor.Station is not { } station || !Exists(station))
            return;

        visitor.PopularitySettled = true;
        var impressions = TryComp<StationVisitorReviewComponent>(ent, out var review) ? new Dictionary<string, int>(review.Impressions) : new();
        if (visitor.Recalled && !visitor.Completed)
        {
            // It was called home too early to judge, unless something terrible has happened.
            if (!impressions.Values.Any(change => change <= -StrongImpression))
                return;
        }
        else if (!visitor.Completed)
            impressions["unhelped"] = Unhelped;

        var stars = (int) Math.Clamp(MathF.Round(Neutral + impressions.Values.Sum() / FeelingPerStar, MidpointRounding.AwayFromZero), 1f, 5f);

        // Nobody praises a place where they were attacked.
        if (impressions.ContainsKey("hurt") || impressions.ContainsKey("poisoned"))
            stars = Math.Min(stars, Neutral);

        var record = _visitors.GetRecord(station);
        record.ReviewCount++;
        record.StarSum += stars;
        record.Reviews.Insert(0, new StationVisitorReview(record.ReviewCount, Name(ent), stars, Tell(impressions, stars)));
        if (record.Reviews.Count > ReviewsKept)
            record.Reviews.RemoveAt(ReviewsKept);

        _debug.LogAction(ent, "visitor-review", extra: $"stars={stars} {string.Join(' ', impressions.Select(pair => $"{pair.Key}={pair.Value}"))}");
        ChangePopularity(station, StationVisitorEconomy.ReviewChange(stars, record.Popularity), "review");
    }

    public void NoteDeath(Entity<StationVisitorComponent> ent, bool murder)
    {
        var review = EnsureComp<StationVisitorReviewComponent>(ent);
        if (ent.Comp.PopularitySettled || review.DeathLoss > 0 || ent.Comp.Station is not { } station || !Exists(station))
            return;

        var loss = murder ? StationVisitorEconomy.KillPopularity : StationVisitorEconomy.DeathPopularity;
        review.DeathLoss = Math.Min(loss, _visitors.GetRecord(station).Popularity);
        ChangePopularity(station, -loss, murder ? "murder" : "death");
    }

    public void ForgiveDeath(Entity<StationVisitorComponent> ent)
    {
        if (!TryComp<StationVisitorReviewComponent>(ent, out var review) || review.DeathLoss == 0)
            return;

        ChangePopularity(ent.Comp.Station, review.DeathLoss, "revived");
        review.DeathLoss = 0;
    }

    public void ChangePopularity(EntityUid? station, int change, string reason)
    {
        if (station is not { } place || !Exists(place) || change == 0)
            return;

        var record = _visitors.GetRecord(place);
        record.Popularity = StationVisitorEconomy.ClampPopularity(record.Popularity + change);
        _debug.LogAction(place, "station-popularity", extra: $"{reason} {change:+0;-0} now={record.Popularity}");
    }

    /// <summary>
    /// The strongest impressions in words. Those that agree with the stars go first.
    /// </summary>
    private string Tell(Dictionary<string, int> impressions, int stars)
    {
        var told = impressions
            .Where(pair => Loc.HasString($"visitor-review-{pair.Key}"))
            .OrderByDescending(pair => stars != Neutral && Math.Sign(pair.Value) == Math.Sign(stars - Neutral))
            .ThenByDescending(pair => Math.Abs(pair.Value))
            .Take(ReasonsTold)
            .Select(pair => Loc.GetString($"visitor-review-{pair.Key}"))
            .ToList();
        return told.Count == 0 ? Loc.GetString("visitor-review-nothing") : string.Join(" ", told);
    }
}

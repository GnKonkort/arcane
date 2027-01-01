using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.RegularExpressions;
using Content.Server._Orion.Time;
using Content.Server.Access.Systems;
using Content.Server.Cargo.Systems;
using Content.Server.Fax;
using Content.Server.GameTicking;
using Content.Server.Stack;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Cargo.Components;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Fax.Components;
using Content.Shared.GameTicking;
using Content.Shared.Humanoid;
using Content.Shared.Mind.Components;
using Content.Shared.Paper;
using Content.Shared.Station;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Raised when a fax machine has sent a paper.
/// </summary>
[ByRefEvent]
public readonly record struct FaxSentEvent(EntityUid Fax, EntityUid Paper, string Address, EntityUid Actor);

/// <summary>
/// The papers visitors bring to the desks. A form is filled with true facts, sometimes with a mistake, and the paper is known by its
/// number, so copies and corrections by hand still count. Central Command reads what was faxed to it and fines the station for missed mistakes.
/// </summary>
public sealed class StationVisitorPaperSystem : EntitySystem
{
    private const float MistakeChance = 0.45f;
    private const float SecondMistakeChance = 0.3f;
    private const float RewriteMistakeChance = 0.2f;
    private const int FinePerMistake = 400;
    private const string PaperPrototype = "Paper";
    private const string Denied = "stamp-component-stamped-name-denied";
    private const string CentcommFax = "FaxMachineCentcom";
    private static readonly Regex NumberPattern = new(@"№(\w{2}-\d{5})", RegexOptions.Compiled);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IdCardSystem _idCards = default!;
    [Dependency] private readonly CargoSystem _cargo = default!;
    [Dependency] private readonly GameTicker _ticker = default!;
    [Dependency] private readonly FaxSystem _fax = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;
    [Dependency] private readonly PaperSystem _paper = default!;
    [Dependency] private readonly SharedStationSystem _stations = default!;
    [Dependency] private readonly StackSystem _stacks = default!;
    [Dependency] private readonly StationVisitorDeskSystem _desks = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly TimeSystem _time = default!;

    private readonly Dictionary<string, VisitorPaper> _papers = new();
    private readonly List<VisitorPaperCheck> _checks = new();
    private readonly Dictionary<EntityUid, TimeSpan> _brushedOff = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<FaxSentEvent>(OnFaxSent);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _papers.Clear();
            _checks.Clear();
            _brushedOff.Clear();
        });
    }

    public override void Update(float frameTime)
    {
        for (var i = _checks.Count - 1; i >= 0; i--)
        {
            var check = _checks[i];
            if (_timing.CurTime < check.At)
                continue;

            _checks.RemoveAt(i);
            Judge(check);
        }
    }

    public bool TryGet(string? number, [NotNullWhen(true)] out VisitorPaper? paper)
    {
        paper = null;
        return number != null && _papers.TryGetValue(number, out paper);
    }

    /// <summary>
    /// The visitor paper this sheet carries, whoever printed or copied it.
    /// </summary>
    public bool TryRead(EntityUid sheet, [NotNullWhen(true)] out VisitorPaper? paper)
    {
        paper = null;
        return TryComp<PaperComponent>(sheet, out var comp) && TryGet(NumberOf(comp.Content), out paper);
    }

    private static string? NumberOf(string content)
    {
        var match = NumberPattern.Match(content);
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>
    /// Fills a form for this desk. A rewritten one keeps the facts and the subject, but gets a new number.
    /// </summary>
    public VisitorPaper Write(EntityUid uid, StationVisitorBeaconPurpose desk, VisitorPaper? old = null)
    {
        var paper = new VisitorPaper { Visitor = uid, Desk = desk };
        if (old == null)
            PickFacts(uid, paper);
        else
        {
            paper.Form = old.Form;
            paper.Facts = new Dictionary<string, string>(old.Facts);
            _papers.Remove(old.Number);
        }

        do
        {
            paper.Number = $"{Loc.GetString($"visitor-paper-code-{Key(desk)}")}-{_random.Next(10000, 100000)}";
        } while (_papers.ContainsKey(paper.Number));

        paper.Station = Comp<StationVisitorComponent>(uid).Station ?? _stations.GetOwningStation(uid);
        if (_random.Prob(old == null ? MistakeChance : RewriteMistakeChance))
        {
            AddMistake(paper);
            if (_random.Prob(SecondMistakeChance))
                AddMistake(paper);
        }

        _papers[paper.Number] = paper;
        return paper;
    }

    public EntityUid Print(VisitorPaper paper, EntityCoordinates place)
    {
        var sheet = Spawn(PaperPrototype, place);
        var written = new Dictionary<string, string>(paper.Facts);
        foreach (var mistake in paper.Mistakes)
        {
            written[mistake.Topic] = mistake.Wrong;
        }

        var args = written.Select(pair => (pair.Key, (object) pair.Value)).ToList();
        args.Add(("title", Center(Title(paper))));
        args.Add(("department", Loc.GetString($"visitor-paper-department-{Key(paper.Desk)}")));
        args.Add(("time", ShiftTime()));
        args.Add(("number", paper.Number));
        args.Add(("body", Loc.GetString($"{FormKey(paper)}-body", args.ToArray())));
        _paper.SetContent(sheet, Loc.GetString("visitor-paper-layout", args.ToArray()));
        _meta.SetEntityName(sheet, $"{Title(paper)} №{paper.Number}");
        return sheet;
    }

    public string Title(VisitorPaper paper)
    {
        return Loc.GetString($"{FormKey(paper)}-title");
    }

    /// <summary>
    /// The answer to a question about the paper. It is always the truth, whatever the paper says.
    /// </summary>
    public string Answer(VisitorPaper paper, string topic)
    {
        return topic == "reason" ? Loc.GetString($"{FormKey(paper)}-why") : Loc.GetString($"visitor-paper-answer-{topic}", ("value", paper.Facts[topic]));
    }

    public bool IsDenied(EntityUid sheet)
    {
        return TryComp<PaperComponent>(sheet, out var comp) && comp.StampedBy.Any(stamp => stamp.StampedName == Denied);
    }

    /// <summary>
    /// A stamp of the head, or the signature of anybody who may serve at this desk.
    /// </summary>
    public bool IsCertified(EntityUid sheet, VisitorPaper paper)
    {
        if (!TryComp<PaperComponent>(sheet, out var comp) || IsDenied(sheet))
            return false;

        string[] stamps = paper.Desk switch
        {
            StationVisitorBeaconPurpose.RndDesk => ["rd", "hop", "captain"],
            StationVisitorBeaconPurpose.CargoDesk => ["qm", "hop", "captain"],
            _ => ["hop", "captain"],
        };
        if (comp.StampedBy.Any(stamp => stamps.Any(name => stamp.StampedName == $"stamp-component-stamped-name-{name}")))
            return true;

        // A signature is put with a pen and Alt+click. It is a stamp with the name from the card, or from the person without one.
        var people = EntityQueryEnumerator<MindContainerComponent>();
        while (people.MoveNext(out var person, out var mind))
        {
            if (mind.Mind != null && HasSigned(comp, person) && _desks.ClerkRank(person, paper.Desk) > 0)
                return true;
        }

        return false;
    }

    private bool HasSigned(PaperComponent paper, EntityUid person)
    {
        var card = _idCards.TryFindIdCard(person, out var id) ? id.Comp.FullName : null;
        return paper.StampedBy.Any(stamp => stamp.StampedName == Name(person) || !string.IsNullOrWhiteSpace(card) && stamp.StampedName == card);
    }

    public bool HasMistakes(EntityUid sheet, VisitorPaper paper)
    {
        return Missed(sheet, paper).Count > 0;
    }

    /// <summary>
    /// Mistakes still in the text. One that was corrected by hand does not count.
    /// </summary>
    private List<VisitorPaperMistake> Missed(EntityUid sheet, VisitorPaper paper)
    {
        var content = CompOrNull<PaperComponent>(sheet)?.Content ?? string.Empty;
        return paper.Mistakes.Where(mistake => content.Contains(mistake.Wrong) || !content.Contains(mistake.Right)).ToList();
    }

    private static string Key(StationVisitorBeaconPurpose desk)
    {
        return StationVisitorDeskSystem.DeskKey(desk);
    }

    private static string FormKey(VisitorPaper paper)
    {
        return $"visitor-paper-{Key(paper.Desk)}-{paper.Form}";
    }

    private void PickFacts(EntityUid uid, VisitorPaper paper)
    {
        var forms = Count($"visitor-paper-{Key(paper.Desk)}", "-title");
        paper.Form = _random.Next(1, forms + 1);

        var today = _time.GetStationDate();
        var age = CompOrNull<HumanoidAppearanceComponent>(uid)?.Age ?? 30;
        var birth = today.AddYears(-age).AddDays(-_random.Next(1, 360));
        var count = _random.Next(2, 9);
        var price = _random.Next(3, 20) * 5;
        var visitor = Comp<StationVisitorComponent>(uid);
        var station = visitor.Station ?? _stations.GetOwningStation(uid);
        paper.Facts = new Dictionary<string, string>
        {
            ["name"] = Name(uid),
            ["birth"] = Date(birth),
            ["age"] = age.ToString(),
            ["origin"] = PickFrom("visitor-paper-origin"),
            ["job"] = visitor.JobName,
            ["date"] = Date(today),
            ["station"] = station is { } place ? Name(place) : Loc.GetString("visitor-paper-no-station"),
            ["sign"] = Name(uid),
            ["count"] = count.ToString(),
            ["price"] = price.ToString(),
            ["total"] = Money(count * price),
        };
    }

    private void AddMistake(VisitorPaper paper)
    {
        var topics = new List<string> { "name", "birth", "origin", "job", "date", "station", "sign", "total" };
        topics.RemoveAll(topic => paper.Mistakes.Any(mistake => mistake.Topic == topic));

        // A wrong name next to a wrong signature would leave nothing to compare.
        if (paper.Mistakes.Any(mistake => mistake.Topic is "name" or "sign"))
            topics.RemoveAll(topic => topic is "name" or "sign");

        var picked = _random.Pick(topics);
        var right = paper.Facts[picked];
        if (Spoil(paper, picked, right) is not { } wrong || wrong == right)
            return;
        paper.Mistakes.Add(new VisitorPaperMistake(picked, wrong, right));
    }

    private string? Spoil(VisitorPaper paper, string topic, string right)
    {
        switch (topic)
        {
            case "name":
                return Misspell(right);
            case "sign":
                return _random.Prob(0.5f) ? Loc.GetString("visitor-paper-no-signature") : PickFrom("visitor-paper-stranger");
            case "birth":
                var birth = DateTime.ParseExact(right, "dd.MM.yyyy", null);
                return Date(_random.Prob(0.5f) ? birth.AddYears(_random.Next(2, 15)) : birth.AddDays(_random.Next(20, 200)));
            case "date":
                var today = _time.GetStationDate();
                return _random.Next(3) switch
                {
                    0 => Date(today.AddDays(-_random.Next(40, 400))),
                    1 => Date(today.AddYears(1)),
                    _ => $"31.02.{today.Year}",
                };
            case "origin":
                return PickFrom("visitor-paper-origin", right);
            case "job":
                return PickFrom("visitor-paper-job", right);
            case "station":
                return PickFrom("visitor-paper-station", right);
            default:
                return Money(int.Parse(paper.Facts["count"]) * int.Parse(paper.Facts["price"]) + _random.Next(1, 10) * 10);
        }
    }

    /// <summary>
    /// Swaps two different letters inside the last word of a name.
    /// </summary>
    private string? Misspell(string name)
    {
        var start = name.LastIndexOf(' ') + 1;
        var spots = new List<int>();
        for (var i = start + 1; i < name.Length - 1; i++)
        {
            if (char.IsLetter(name[i]) && char.IsLetter(name[i + 1]) && name[i] != name[i + 1])
                spots.Add(i);
        }

        if (spots.Count == 0)
            return null;

        var spot = _random.Pick(spots);
        var letters = name.ToCharArray();
        (letters[spot], letters[spot + 1]) = (letters[spot + 1], letters[spot]);
        return new string(letters);
    }

    private string PickFrom(string prefix, string? except = null)
    {
        var lines = new List<string>();
        for (var i = 1; Loc.HasString($"{prefix}-{i}"); i++)
        {
            var line = Loc.GetString($"{prefix}-{i}");
            if (line != except)
                lines.Add(line);
        }

        return _random.Pick(lines);
    }

    private int Count(string prefix, string suffix)
    {
        var count = 0;
        while (Loc.HasString($"{prefix}-{count + 1}{suffix}"))
        {
            count++;
        }

        return count;
    }

    private string Money(int amount)
    {
        return Loc.GetString("visitor-paper-money", ("amount", amount.ToString()));
    }

    private string ShiftTime()
    {
        return (_timing.CurTime - _ticker.RoundStartTimeSpan).ToString(@"hh\:mm\:ss");
    }

    /// <summary>
    /// Capital letters in the middle of the sheet, as on every printed form. The font is not monospaced, so the indent is measured by eye.
    /// </summary>
    private static string Center(string title)
    {
        return new string(' ', Math.Max(2, (int) (42 - title.Length * 0.9f))) + title.ToUpperInvariant();
    }

    private static string Date(DateTime date)
    {
        return date.ToString("dd.MM.yyyy");
    }

    private void OnFaxSent(ref FaxSentEvent args)
    {
        if (args.Address != FaxConstants.CentcommOfficeAddress && !IsCentcommFax(args.Address))
            return;

        if (!TryRead(args.Paper, out var paper))
        {
            // The old fax of Central Command is read by people, and the office only takes papers of visitors.
            if (args.Address != FaxConstants.CentcommOfficeAddress || _brushedOff.GetValueOrDefault(args.Fax) > _timing.CurTime)
                return;

            _brushedOff[args.Fax] = _timing.CurTime + TimeSpan.FromMinutes(5);
            _checks.Add(new VisitorPaperCheck(_timing.CurTime + TimeSpan.FromSeconds(20), args.Fax, null, [], "visitor-letter-foreign"));
            return;
        }

        if (paper.Sent)
            return;

        if (!IsCertified(args.Paper, paper))
        {
            var reason = IsDenied(args.Paper) ? "visitor-letter-denied" : "visitor-letter-uncertified";
            _checks.Add(new VisitorPaperCheck(_timing.CurTime + TimeSpan.FromSeconds(30), args.Fax, paper, [], reason));
            return;
        }

        paper.Sent = true;
        var missed = Missed(args.Paper, paper);
        _desks.PaperSent(paper, args.Actor);
        if (missed.Count > 0)
            _checks.Add(new VisitorPaperCheck(_timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(60f, 150f)), args.Fax, paper, missed, "visitor-letter-fine"));
        Log.Info($"visitor paper {paper.Number} sent by {ToPrettyString(args.Actor)}, missed {missed.Count} of {paper.Mistakes.Count} mistakes");
    }

    private bool IsCentcommFax(string address)
    {
        var query = EntityQueryEnumerator<FaxMachineComponent, DeviceNetworkComponent>();
        while (query.MoveNext(out var uid, out _, out var device))
        {
            if (device.Address == address)
                return MetaData(uid).EntityPrototype?.ID == CentcommFax;
        }

        return false;
    }

    /// <summary>
    /// The pay is left even when the visitor has already gone.
    /// </summary>
    public void LeavePay(VisitorPaper paper)
    {
        if (paper.Pay > 0 && paper.Table is { } table && table.IsValid(EntityManager))
            _stacks.SpawnAtPosition(paper.Pay, "Credit", table);
    }

    private void Judge(VisitorPaperCheck check)
    {
        var fine = 0;
        if (check.Missed.Count > 0 && check.Paper?.Station is { } station && TryComp<StationBankAccountComponent>(station, out var bank))
        {
            fine = check.Missed.Count * FinePerMistake;
            _cargo.UpdateBankAccount((station, bank), -fine, bank.PrimaryAccount);
            Log.Info($"station {ToPrettyString(station)} fined {fine} for the paper {check.Paper.Number}");
        }

        if (!TryComp<FaxMachineComponent>(check.Fax, out var fax))
            return;

        var mistakes = string.Join("\n", check.Missed.Select(mistake => Loc.GetString(
            $"visitor-letter-mistake-{mistake.Topic}",
            ("wrong", mistake.Wrong),
            ("right", mistake.Right))));
        var body = Loc.GetString(
            check.Reason,
            ("number", check.Paper?.Number ?? string.Empty),
            ("name", check.Paper?.Facts["name"] ?? string.Empty),
            ("fine", fine.ToString()),
            ("mistakes", mistakes));
        var title = Loc.GetString($"{check.Reason}-title");
        var text = Loc.GetString("visitor-letter-layout", ("body", body), ("title", Center(title)), ("time", ShiftTime()), ("date", Date(_time.GetStationDate())));
        var stamp = new StampDisplayInfo
        {
            StampedName = "stamp-component-stamped-name-centcom",
            StampedColor = Color.FromHex("#006600"),
            StampLargeIcon = "large_stamp-centcom",
        };
        _fax.Receive(check.Fax, new FaxPrintout(text, title, null, PaperPrototype, "paper_stamp-centcom", [stamp], true), FaxConstants.CentcommOfficeAddress, fax);
    }
}

/// <summary>
/// A paper a visitor wants certified: the truth about the visitor and the mistakes in the text.
/// </summary>
public sealed class VisitorPaper
{
    public string Number = string.Empty;
    public EntityUid Visitor;
    public EntityUid? Station;
    public StationVisitorBeaconPurpose Desk;
    public int Form;
    public Dictionary<string, string> Facts = new();
    public List<VisitorPaperMistake> Mistakes = new();

    /// <summary>
    /// Central Command has accepted it.
    /// </summary>
    public bool Sent;

    /// <summary>
    /// Where the paper was put, and so where the money goes.
    /// </summary>
    public EntityCoordinates? Table;
    public int Pay;
}

public sealed record VisitorPaperMistake(string Topic, string Wrong, string Right);

public sealed record VisitorPaperCheck(TimeSpan At, EntityUid Fax, VisitorPaper? Paper, List<VisitorPaperMistake> Missed, string Reason);

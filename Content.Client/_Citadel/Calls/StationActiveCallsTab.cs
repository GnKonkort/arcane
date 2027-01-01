using Content.Shared._Citadel.Calls;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Citadel.Calls;

/// <summary>
/// Every hired team that is on the station now, each on its own row, with the time it has left.
/// </summary>
public sealed class StationActiveCallsTab : BoxContainer
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;

    private readonly BoxContainer _list = new() { Orientation = LayoutOrientation.Vertical, SeparationOverride = 6, HorizontalExpand = true };
    private readonly Label _empty = new() { Text = Loc.GetString("station-calls-none"), HorizontalAlignment = HAlignment.Center, Margin = new Thickness(0, 12) };
    private readonly List<(Label Label, TimeSpan Until)> _timers = new();

    public StationActiveCallsTab()
    {
        IoCManager.InjectDependencies(this);
        Orientation = LayoutOrientation.Vertical;
        VerticalExpand = true;
        HorizontalExpand = true;
        Margin = new Thickness(6);

        var scroll = new ScrollContainer { VerticalExpand = true, HorizontalExpand = true, HScrollEnabled = false };
        scroll.AddChild(_list);
        AddChild(_empty);
        AddChild(scroll);
    }

    public void Update(StationCallsState state)
    {
        _timers.Clear();
        _list.RemoveAllChildren();
        _empty.Visible = state.Active.Count == 0;
        foreach (var info in state.Active)
        {
            _list.AddChild(MakeRow(info));
        }

        UpdateTimers();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        UpdateTimers();
    }

    private void UpdateTimers()
    {
        foreach (var (label, until) in _timers)
        {
            var left = until - _timing.CurTime;
            label.Text = Loc.GetString("station-calls-left", ("time", (left < TimeSpan.Zero ? TimeSpan.Zero : left).ToString(@"mm\:ss")));
        }
    }

    private PanelContainer MakeRow(StationCallInfo info)
    {
        var root = new PanelContainer
        {
            HorizontalExpand = true,
            PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#1B1D26"), BorderColor = Color.FromHex("#3A4050"), BorderThickness = new Thickness(1) },
        };
        var body = new BoxContainer { Orientation = LayoutOrientation.Vertical, Margin = new Thickness(8, 6), SeparationOverride = 3, HorizontalExpand = true };
        root.AddChild(body);

        var time = new Label { FontColorOverride = Color.Gold };
        _timers.Add((time, info.Until));
        var head = new BoxContainer { Orientation = LayoutOrientation.Horizontal, HorizontalExpand = true };
        head.AddChild(new Label
        {
            Text = _proto.TryIndex<StationCallPrototype>(info.Call, out var call) ? Loc.GetString(call.Name) : info.Call,
            StyleClasses = { "LabelHeading" },
            HorizontalExpand = true,
            ClipText = true,
        });
        head.AddChild(time);
        body.AddChild(head);

        var lost = info.Able == 0 && info.Arriving == 0;
        var text = lost ? "station-calls-lost" : info.Arriving > 0 ? "station-calls-arriving" : "station-calls-members";
        body.AddChild(new Label
        {
            Text = Loc.GetString(text, ("able", info.Able), ("total", info.Total)),
            FontColorOverride = Color.FromHex(lost ? "#D0605E" : info.Able < info.Total && info.Arriving == 0 ? "#D8A85A" : "#9AA7B8"),
        });
        return root;
    }
}

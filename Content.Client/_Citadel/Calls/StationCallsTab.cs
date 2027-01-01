using System.Linq;
using Content.Client.UserInterface.Controls;
using Content.Shared._Citadel.Calls;
using Content.Shared.Cargo.Prototypes;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._Citadel.Calls;

/// <summary>
/// The list of teams the station can pay for. The rows stay the same while the window is open, so an update does not
/// take a button away from under the cursor.
/// </summary>
public sealed class StationCallsTab : BoxContainer
{
    [Dependency] private readonly IPrototypeManager _proto = default!;

    private readonly OptionButton _account = new() { HorizontalExpand = true };
    private readonly List<string> _accounts = new();
    private readonly List<Row> _rows = new();
    private StationCallsState? _state;
    private string _chosen = string.Empty;

    /// <summary>
    /// The call and the account that pays for it.
    /// </summary>
    public event Action<string, string>? OnCall;

    public StationCallsTab()
    {
        IoCManager.InjectDependencies(this);
        Orientation = LayoutOrientation.Vertical;
        VerticalExpand = true;
        HorizontalExpand = true;
        SeparationOverride = 6;
        Margin = new Thickness(6);

        var top = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 6 };
        top.AddChild(new Label { Text = Loc.GetString("station-calls-account") });
        top.AddChild(_account);
        AddChild(top);
        _account.OnItemSelected += args =>
        {
            _account.SelectId(args.Id);
            _chosen = _accounts[args.Id];
            Refresh();
        };

        var list = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 6, HorizontalExpand = true };
        var scroll = new ScrollContainer { VerticalExpand = true, HorizontalExpand = true, HScrollEnabled = false, MinHeight = 320 };
        scroll.AddChild(list);
        AddChild(scroll);
        foreach (var call in _proto.EnumeratePrototypes<StationCallPrototype>().OrderBy(call => call.Order))
        {
            var row = new Row(call);
            row.Button.OnPressed += _ => OnCall?.Invoke(call.ID, _chosen);
            list.AddChild(row.Root);
            _rows.Add(row);
        }
    }

    public void Update(StationCallsState state)
    {
        _state = state;
        _accounts.Clear();
        _account.Clear();
        foreach (var (id, balance) in state.Accounts.OrderBy(pair => pair.Key))
        {
            var name = _proto.TryIndex<CargoAccountPrototype>(id, out var account) ? Loc.GetString(account.Name) : id;
            _account.AddItem(Loc.GetString("station-calls-balance", ("account", name), ("balance", balance)), _accounts.Count);
            _accounts.Add(id);
        }

        if (_accounts.Count == 0)
        {
            _chosen = string.Empty;
        }
        else
        {
            if (!_accounts.Contains(_chosen))
                _chosen = _accounts.Contains("Command") ? "Command" : _accounts[0];
            _account.SelectId(_accounts.IndexOf(_chosen));
        }

        Refresh();
    }

    private void Refresh()
    {
        if (_state == null)
            return;

        var balance = _state.Accounts.GetValueOrDefault(_chosen);
        foreach (var row in _rows)
        {
            var here = _state.Active.Count(active => active.Call == row.Call.ID);
            var poor = balance < row.Call.Price;
            row.Button.Disabled = poor;
            row.Status.Text = poor ? Loc.GetString("station-calls-poor") : here > 0 ? Loc.GetString("station-calls-here", ("count", here)) : string.Empty;
        }
    }

    private sealed class Row
    {
        public readonly StationCallPrototype Call;
        public readonly PanelContainer Root;
        public readonly Label Status = new() { HorizontalExpand = true, FontColorOverride = Color.FromHex("#9AA7B8") };
        public readonly ConfirmButton Button = new() { Text = Loc.GetString("station-calls-button"), ConfirmationText = Loc.GetString("station-calls-confirm"), MinWidth = 130 };

        public Row(StationCallPrototype call)
        {
            Call = call;
            Root = new PanelContainer
            {
                HorizontalExpand = true,
                PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#1B1D26"), BorderColor = Color.FromHex("#3A4050"), BorderThickness = new Thickness(1) },
            };
            var body = new BoxContainer { Orientation = LayoutOrientation.Vertical, Margin = new Thickness(8, 6), SeparationOverride = 3, HorizontalExpand = true };
            Root.AddChild(body);

            var head = new BoxContainer { Orientation = LayoutOrientation.Horizontal, HorizontalExpand = true };
            head.AddChild(new Label { Text = Loc.GetString(call.Name), StyleClasses = { "LabelHeading" }, HorizontalExpand = true, ClipText = true });
            head.AddChild(new Label { Text = Loc.GetString("station-calls-price", ("price", call.Price)), FontColorOverride = Color.Gold });
            body.AddChild(head);

            var text = new RichTextLabel { HorizontalExpand = true };
            text.SetMessage(Loc.GetString(call.Description));
            body.AddChild(text);

            var foot = new BoxContainer { Orientation = LayoutOrientation.Horizontal, HorizontalExpand = true, SeparationOverride = 8 };
            foot.AddChild(new Label { Text = Loc.GetString("station-calls-duration", ("minutes", (int) call.Duration.TotalMinutes)) });
            foot.AddChild(Status);
            foot.AddChild(Button);
            body.AddChild(foot);
        }
    }
}

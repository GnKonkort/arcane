using Content.Shared._Citadel.Visitors;
using Robust.Client.UserInterface;

namespace Content.Client._Citadel.Visitors;

public sealed class StationVisitorBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private StationVisitorWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = new StationVisitorWindow();
        _window.OnAsk += () => SendMessage(new StationVisitorAskMessage());
        _window.OnTalk += () => SendMessage(new StationVisitorTalkMessage());
        _window.OnFollow += () => SendMessage(new StationVisitorFollowMessage());
        _window.OnStopFollow += () => SendMessage(new StationVisitorStopFollowMessage());
        _window.OnLeave += () => SendMessage(new StationVisitorLeaveMessage());
        _window.OnClose += Close;
        _window.OpenCentered();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (_window == null || state is not StationVisitorBuiState visitor)
            return;

        _window.UpdateState(visitor);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
            return;

        _window?.Close();
        _window = null;
    }
}

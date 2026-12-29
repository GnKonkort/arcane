using Content.Shared._Citadel.Visitors;
using Robust.Client.UserInterface;

namespace Content.Client._Citadel.Visitors;

public sealed class LodgerMonitorBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private LodgerMonitorWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = new LodgerMonitorWindow();
        _window.OnToggleAccept += () => SendMessage(new LodgerMonitorToggleMessage());
        _window.OnClose += Close;
        _window.OpenCentered();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (_window != null && state is LodgerMonitorBuiState monitor)
            _window.UpdateState(monitor);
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

using Content.Shared._Citadel.Visitors;
using Robust.Client.UserInterface;

namespace Content.Client._Citadel.Visitors;

public sealed class PrisonMonitorBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private PrisonMonitorWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = new PrisonMonitorWindow();
        _window.OnWithdraw += () => SendMessage(new PrisonMonitorWithdrawMessage());
        _window.OnRescan += () => SendMessage(new PrisonMonitorRescanMessage());
        _window.OnClose += Close;
        _window.OpenCentered();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (_window != null && state is PrisonMonitorBuiState monitor)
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

using System.Numerics;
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
        _window.OnChoice += id => SendMessage(new StationVisitorChoiceMessage(id));
        _window.OnClose += Close;
        _window.OpenCenteredAt(new Vector2(0.5f, 0.85f));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is StationVisitorBuiState visitor)
            _window?.UpdateState(visitor);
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

using Content.Shared._Citadel.Visitors;
using Robust.Client.UserInterface;

namespace Content.Client._Citadel.Visitors;

public sealed class VisitorOrderBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private VisitorOrderWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<VisitorOrderWindow>();
        _window.OnPrint += id => SendMessage(new VisitorOrderPrintMessage(id));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is VisitorOrderBuiState orders)
            _window?.UpdateState(orders);
    }
}

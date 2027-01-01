using Content.Shared._Citadel.Visitors;
using Robust.Client.UserInterface;

namespace Content.Client._Citadel.Visitors;

public sealed class StationVisitorConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private StationVisitorConsoleWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = new StationVisitorConsoleWindow();
        _window.OnRecall += () => SendMessage(new StationVisitorConsoleRecallMessage());
        _window.OnForceCall += () => SendMessage(new StationVisitorConsoleForceCallMessage());
        _window.OnToggleBan += () => SendMessage(new StationVisitorConsoleToggleBanMessage());
        _window.OnSpawnMode += mode => SendMessage(new StationVisitorConsoleSetSpawnMessage(mode));
        _window.OnLookMode += mode => SendMessage(new StationVisitorConsoleSetLookMessage(mode));
        _window.OnLimit += limit => SendMessage(new StationVisitorConsoleSetLimitMessage(limit));
        _window.OnClose += Close;
        _window.OpenCentered();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (_window == null || state is not StationVisitorConsoleBuiState console)
            return;

        _window.UpdateState(console);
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

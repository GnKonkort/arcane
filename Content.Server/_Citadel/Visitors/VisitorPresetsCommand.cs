using Content.Server.Administration;
using Content.Server.EUI;
using Robust.Shared.Console;

namespace Content.Server._Citadel.Visitors;

[AdminCommand(VisitorPresetsEui.Needed)]
public sealed class VisitorPresetsCommand : LocalizedEntityCommands
{
    [Dependency] private readonly EuiManager _eui = default!;

    public override string Command => "visitorpresets";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteLine(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        _eui.OpenEui(new VisitorPresetsEui(), player);
    }
}

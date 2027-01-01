using System.Linq;
using Content.Server.Administration;
using Content.Shared._Citadel.NPC;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Gives a visitor a hidden role by hand. The chance and the limit do not apply.
/// </summary>
[AdminCommand(AdminFlags.Fun)]
public sealed class StationVisitorTraitorCommand : LocalizedEntityCommands
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly StationVisitorTraitorSystem _traitors = default!;

    public override string Command => "visitortraitor";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is < 2 or > 3)
        {
            shell.WriteError(Loc.GetString("shell-wrong-arguments-number"));
            return;
        }

        if (!NetEntity.TryParse(args[0], out var net) || !EntityManager.TryGetEntity(net, out var uid) || !EntityManager.HasComponent<StationVisitorComponent>(uid))
        {
            shell.WriteError(Loc.GetString("cmd-visitortraitor-not-visitor"));
            return;
        }

        if (!_proto.TryIndex<NpcTraitorPrototype>(args[1], out var role))
        {
            shell.WriteError(Loc.GetString("cmd-visitortraitor-no-role", ("role", args[1])));
            return;
        }

        if (!_traitors.CanHave(uid.Value, role))
        {
            shell.WriteError(Loc.GetString("cmd-visitortraitor-wrong-species", ("role", role.ID)));
            return;
        }

        var seconds = 0;
        if (args.Length == 3 && (!int.TryParse(args[2], out seconds) || seconds < 0))
        {
            shell.WriteError(Loc.GetString("cmd-visitortraitor-bad-delay"));
            return;
        }

        _traitors.Assign(uid.Value, role, TimeSpan.FromSeconds(seconds));
        shell.WriteLine(Loc.GetString("cmd-visitortraitor-done", ("role", role.ID), ("seconds", seconds)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHintOptions(CompletionHelper.Components<StationVisitorComponent>(args[0]), Loc.GetString("cmd-visitortraitor-hint-visitor")),
            2 => CompletionResult.FromHintOptions(_proto.EnumeratePrototypes<NpcTraitorPrototype>().Select(role => role.ID).Order(), Loc.GetString("cmd-visitortraitor-hint-role")),
            3 => CompletionResult.FromHint(Loc.GetString("cmd-visitortraitor-hint-delay")),
            _ => CompletionResult.Empty,
        };
    }
}

using System.Linq;
using Content.Server.Administration;
using Content.Shared.Administration;
using Content.Shared.Station.Components;
using Robust.Shared.Console;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Declares the Syndicate's war without a saboteur, or brings the landing forward.
/// </summary>
[AdminCommand(AdminFlags.Fun)]
public sealed class NpcWarCommand : LocalizedEntityCommands
{
    private static readonly string[] Actions = ["declare", "land"];

    [Dependency] private readonly NpcWarSystem _wars = default!;

    public override string Command => "npcwar";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1 || !Actions.Contains(args[0]))
        {
            shell.WriteError(Loc.GetString("cmd-npcwar-help"));
            return;
        }

        var stations = new List<EntityUid>();
        var query = EntityManager.EntityQueryEnumerator<StationDataComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            stations.Add(uid);
        }

        if (stations.Count == 0)
        {
            shell.WriteError(Loc.GetString("cmd-npcwar-no-station"));
            return;
        }

        foreach (var station in stations)
        {
            var name = EntityManager.GetComponent<MetaDataComponent>(station).EntityName;
            if (args[0] == "declare")
                shell.WriteLine(Loc.GetString(_wars.Declare(station) ? "cmd-npcwar-declared" : "cmd-npcwar-already", ("station", name)));
            else
                shell.WriteLine(Loc.GetString(_wars.LandNow(station) ? "cmd-npcwar-landing" : "cmd-npcwar-not-declared", ("station", name)));
        }
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length == 1
            ? CompletionResult.FromHintOptions(Actions, Loc.GetString("cmd-npcwar-hint-action"))
            : CompletionResult.Empty;
    }
}

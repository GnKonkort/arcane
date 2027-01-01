using System.Linq;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Opens an invasion portal next to the admin, starts its waves by hand, or closes it.
/// </summary>
[AdminCommand(AdminFlags.Fun)]
public sealed class NpcInvasionPortalCommand : LocalizedEntityCommands
{
    private static readonly string[] Actions = ["open", "next", "stage", "close"];

    [Dependency] private readonly NpcInvasionPortalSystem _portals = default!;

    public override string Command => "npcportal";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is < 1 or > 2 || !Actions.Contains(args[0]))
        {
            shell.WriteError(Loc.GetString("cmd-npcportal-help"));
            return;
        }

        if (args[0] == "open")
        {
            if (shell.Player?.AttachedEntity is not { } player)
            {
                shell.WriteError(Loc.GetString("shell-must-be-attached-to-entity"));
                return;
            }

            _portals.Open(EntityManager.GetComponent<TransformComponent>(player).Coordinates, null);
            shell.WriteLine(Loc.GetString("cmd-npcportal-opened"));
            return;
        }

        var portals = new List<Entity<NpcInvasionPortalComponent>>();
        var query = EntityManager.EntityQueryEnumerator<NpcInvasionPortalComponent>();
        while (query.MoveNext(out var uid, out var portal))
        {
            portals.Add((uid, portal));
        }

        if (portals.Count == 0)
        {
            shell.WriteError(Loc.GetString("cmd-npcportal-none"));
            return;
        }

        var stage = 0;
        if (args[0] == "stage" && (args.Length != 2 || !int.TryParse(args[1], out stage)))
        {
            shell.WriteError(Loc.GetString("cmd-npcportal-help"));
            return;
        }

        foreach (var ent in portals)
        {
            switch (args[0])
            {
                case "close":
                    EntityManager.QueueDeleteEntity(ent);
                    shell.WriteLine(Loc.GetString("cmd-npcportal-closed"));
                    break;
                default:
                    var wave = args[0] == "next" ? ent.Comp.Wave : stage - 1;
                    shell.WriteLine(_portals.StartWave(ent, wave)
                        ? Loc.GetString("cmd-npcportal-started", ("stage", wave + 1))
                        : Loc.GetString("cmd-npcportal-no-stage", ("stage", wave + 1), ("count", ent.Comp.Waves.Count)));
                    break;
            }
        }
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        return args.Length switch
        {
            1 => CompletionResult.FromHintOptions(Actions, Loc.GetString("cmd-npcportal-hint-action")),
            2 when args[0] == "stage" => CompletionResult.FromHint(Loc.GetString("cmd-npcportal-hint-stage")),
            _ => CompletionResult.Empty,
        };
    }
}

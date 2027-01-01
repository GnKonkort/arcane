using Content.Server._Citadel.NPC;
using Content.Server.Access.Systems;
using Content.Server.Communications;
using Content.Server.Construction.Components;
using Content.Shared._Citadel.NPC;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.DoAfter;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The goal of the saboteur: call the Syndicate from the communications console, wait for the landing in a dark corner,
/// and join the squad at the bomb.
/// </summary>
public sealed partial class StationVisitorTraitorSystem
{
    private const int ConsoleReach = 1;
    private const int BombReach = 5;
    private static readonly TimeSpan SabotageTime = TimeSpan.FromSeconds(10);
    private static readonly SoundSpecifier TypingSound = new SoundCollectionSpecifier("Keyboard");

    /// <summary>
    /// Codes for the way to the console. They are not on the card, so the crew cannot take them.
    /// </summary>
    private static readonly ProtoId<AccessLevelPrototype>[] SabotageAccess = ["Maintenance", "External", "Command", "Captain", "HeadOfPersonnel"];

    [Dependency] private readonly AccessSystem _accessTags = default!;
    [Dependency] private readonly NpcSquadSystem _squads = default!;
    [Dependency] private readonly NpcWarSystem _wars = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    private void BecomeSaboteur(Entity<StationVisitorTraitorComponent> ent)
    {
        ent.Comp.Sabotage = SabotageStage.Console;
        EnsureComp<AccessComponent>(ent);
        _accessTags.TrySetTags(ent, SabotageAccess);
    }

    private bool IsLandingFor(Entity<StationVisitorTraitorComponent> ent)
    {
        return ent.Comp.Sabotage == SabotageStage.Hide && _mobState.IsAlive(ent) && _stations.GetOwningStation(ent) is { } station && _wars.HasLanded(station);
    }

    /// <summary>
    /// The squads are here: take out the weapon and go to the bomb.
    /// </summary>
    private void JoinLanding(Entity<StationVisitorTraitorComponent> ent)
    {
        ent.Comp.Sabotage = SabotageStage.Join;
        ent.Comp.NextSearch = TimeSpan.Zero;
        Expose(ent);
        _visitors.EndPlan(ent);
    }

    private bool FindSabotageSpot(Entity<StationVisitorTraitorComponent> ent, StationVisitorDriveComponent drive)
    {
        if (_stations.GetOwningStation(ent) is not { } station || _paths.GetReach(ent) is not { } reach)
            return false;

        // Somebody else may have declared the war already.
        if (ent.Comp.Sabotage == SabotageStage.Console && _wars.IsAtWar(station))
            ent.Comp.Sabotage = SabotageStage.Hide;

        var place = default(EntityCoordinates);
        EntityUid? near = null;
        switch (ent.Comp.Sabotage)
        {
            case SabotageStage.Console:
                var best = float.MaxValue;
                // Admin ghosts and the station AI have the console component too, so only real machines count.
                var query = EntityQueryEnumerator<CommunicationsConsoleComponent, ComputerComponent, TransformComponent>();
                while (query.MoveNext(out var uid, out _, out _, out var xform))
                {
                    if (_stations.GetOwningStation(uid, xform) != station ||
                        !_paths.TryFindNear(reach, xform.Coordinates, ConsoleReach, out var side, out var cost) ||
                        cost >= best)
                        continue;

                    best = cost;
                    place = side;
                    near = uid;
                }

                break;
            case SabotageStage.Hide:
                if (TryFindPortalSpot(ent, reach, out place, out var corner, out _))
                    near = corner;

                break;
            case SabotageStage.Join:
                // Without a bomb, or without a way to it, the fight starts here.
                if (_wars.GetBomb(station) is { } bomb && _paths.TryFindNear(reach, Transform(bomb).Coordinates, BombReach, out place, out _))
                    near = bomb;
                else
                    place = Transform(ent).Coordinates;

                break;
        }

        if (!place.IsValid(EntityManager))
        {
            _debug.LogAction(ent, "sabotage-no-place", extra: $"stage={ent.Comp.Sabotage}");
            return false;
        }

        ent.Comp.Console = ent.Comp.Sabotage == SabotageStage.Console ? near : null;
        _visitors.SetMoveTarget(ent, place);
        drive.Route = _paths.GetStops(reach, place, StopDistance);
        _debug.LogAction(ent, "sabotage-goal", near, $"stage={ent.Comp.Sabotage} walks={drive.Route.Count}");
        return true;
    }

    private VisitorStep SabotageStep(Entity<StationVisitorTraitorComponent> ent)
    {
        var (uid, traitor) = ent;
        if (_stations.GetOwningStation(uid) is not { } station)
            return VisitorStep.Failed;

        switch (traitor.Sabotage)
        {
            case SabotageStage.Console:
                return TypeStep(ent);
            case SabotageStage.Hide:
                // The landing ends this, see JoinLanding.
                return VisitorStep.Running;
            default:
                traitor.HasGoal = false;
                if (_wars.GetSquad(station, uid) is { } squad)
                    _squads.AddMember(squad, uid);

                _debug.LogAction(uid, "sabotage-joined");
                return VisitorStep.Done;
        }
    }

    private VisitorStep TypeStep(Entity<StationVisitorTraitorComponent> ent)
    {
        var (uid, traitor) = ent;
        if (traitor.Console is not { } console || TerminatingOrDeleted(console))
            return VisitorStep.Failed;

        if (traitor.Placing is { } typing)
        {
            if (typing is { Cancelled: false, Completed: false })
            {
                if (_timing.CurTime >= traitor.NextClick)
                {
                    traitor.NextClick = _timing.CurTime + TimeSpan.FromSeconds(_random.NextDouble() * 0.8 + 0.4);
                    _audio.PlayPvs(TypingSound, console);
                }

                return VisitorStep.Running;
            }

            traitor.Placing = null;
            return typing.Cancelled ? VisitorStep.Failed : VisitorStep.Done;
        }

        if (!_doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, uid, SabotageTime, new NpcSabotageDoAfterEvent(), uid, console)
            {
                BreakOnMove = true,
                BreakOnDamage = true,
                DistanceThreshold = 3f,
            }))
            return VisitorStep.Failed;

        traitor.Placing = FindAction<NpcSabotageDoAfterEvent>(uid);
        _debug.LogAction(uid, "sabotage-typing", console);
        return traitor.Placing != null ? VisitorStep.Running : VisitorStep.Failed;
    }

    private void OnSabotaged(Entity<StationVisitorTraitorComponent> ent, ref NpcSabotageDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || ent.Comp.Sabotage != SabotageStage.Console || _stations.GetOwningStation(ent) is not { } station)
            return;

        args.Handled = true;
        ent.Comp.Sabotage = SabotageStage.Hide;
        ent.Comp.NextSearch = TimeSpan.Zero;
        var declared = _wars.Declare(station);
        _debug.LogAction(ent, "sabotage-done", args.Target, $"declared={declared}");
    }
}

public enum SabotageStage : byte
{
    None,
    Console,
    Hide,
    Join,
}

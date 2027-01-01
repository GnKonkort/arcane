using Content.Server.Chat.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Server.Zombies;
using Content.Shared._Citadel.NPC;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Polymorph;
using Content.Shared.Zombies;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The infected visitor. It falls ill when its time comes, and somebody can still cure it with the usual medicine.
/// Otherwise it turns where it stands. The illness and the zombie are the ones of the game, only the moment is ours.
/// </summary>
public sealed partial class StationVisitorTraitorSystem
{
    private const int SickLines = 6;
    private static readonly TimeSpan MinSymptomPause = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan MaxSymptomPause = TimeSpan.FromSeconds(20);

    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly NPCSystem _npc = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;
    [Dependency] private readonly ZombieSystem _zombies = default!;

    private readonly HashSet<EntityUid> _turning = new();

    private void StartSickness(Entity<StationVisitorTraitorComponent, StationVisitorComponent> ent, NpcTraitorPrototype role)
    {
        // Somebody may have become immune since the role was given, for example by turning into a changeling.
        if (HasComp<ZombieImmuneComponent>(ent))
        {
            RemComp<StationVisitorTraitorComponent>(ent);
            return;
        }

        EnsureComp<PendingZombieComponent>(ent);
        EnsureComp<ZombifyOnDeathComponent>(ent);
        ent.Comp1.TurnAt = _timing.CurTime + role.SickTime;
        ent.Comp1.NextSymptom = _timing.CurTime;
        _debug.LogAction(ent, "infected-sick", extra: $"time={role.SickTime.TotalSeconds:0}s");
    }

    private void UpdateSickness(Entity<StationVisitorTraitorComponent, StationVisitorComponent> ent)
    {
        var (uid, traitor, visitor) = ent;
        if (!HasComp<PendingZombieComponent>(uid))
        {
            _debug.LogAction(uid, "infected-cured");
            RemComp<StationVisitorTraitorComponent>(uid);
            return;
        }

        var now = _timing.CurTime;
        if (now >= traitor.TurnAt)
        {
            _debug.LogAction(uid, "infected-turn");
            _visitors.DropMask((uid, visitor));
            _zombies.ZombifyEntity(uid);
            return;
        }

        if (now < traitor.NextSymptom || !_mobState.IsAlive(uid))
            return;

        traitor.NextSymptom = now + _random.Next(MinSymptomPause, MaxSymptomPause);
        if (_random.Prob(0.5f))
            _chat.TryEmoteWithChat(uid, "Cough", ignoreActionBlocker: true);
        else
            _speech.AnswerText(uid, Loc.GetString($"visitor-say-infected-{_random.Next(1, SickLines + 1)}"));
    }

    /// <summary>
    /// The game gives a zombie a new body. Death turns an infected visitor too, without asking this system.
    /// </summary>
    private void OnPolymorphed(Entity<StationVisitorTraitorComponent> ent, ref PolymorphedEvent args)
    {
        if (ent.Owner == args.OldEntity && ent.Comp.TurnAt != null)
            _turning.Add(args.NewEntity);
    }

    private void OnZombified(ref EntityZombifiedEvent args)
    {
        if (!_turning.Remove(args.Target))
            return;

        // Without this the zombie never thinks of forcing a door and stays in the room where it turned.
        _npc.SetBlackboard(args.Target, NPCBlackboard.NavPry, true);
        _debug.LogAction(args.Target, "infected-zombie");
    }
}

using System.Diagnostics;
using Content.Server._Citadel.Visitors;
using Content.Server.NPC.HTN;
using Content.Shared.Bed.Sleep;
using Content.Shared.Buckle.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.NPC;

/// <summary>
/// Gets NPCs back on their feet. When there is no room to stand, the game stops trying and waits for a key press, and an NPC has no keys.
/// </summary>
public sealed class NpcStandUpSystem : EntitySystem
{
    private const int TraceFrames = 24;
    private const int TraceNames = 4;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.5);

    /// <summary>
    /// The usual way takes two seconds. Whoever still lies after this long only lacks room, so it stands up where it is.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(7);

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly NpcGunDebugSystem _debug = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly StandingStateSystem _standing = default!;
    [Dependency] private readonly StationVisitorSpeechSystem _speech = default!;

    private readonly Dictionary<EntityUid, TimeSpan> _down = new();
    private readonly List<EntityUid> _fallen = new();
    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<HTNComponent, DownedEvent>(OnDowned);
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + CheckInterval;
        _fallen.Clear();
        var query = EntityQueryEnumerator<HTNComponent, StandingStateComponent>();
        while (query.MoveNext(out var uid, out _, out var standing))
        {
            if (standing.Standing)
                _down.Remove(uid);
            else
                _fallen.Add(uid);
        }

        foreach (var uid in _fallen)
        {
            if (WantsUp(uid))
                GetUp(uid);
            else
                _down.Remove(uid);
        }

        // Once in a while the deleted ones have to go.
        if (_down.Count > _fallen.Count)
        {
            foreach (var uid in new List<EntityUid>(_down.Keys))
            {
                if (TerminatingOrDeleted(uid))
                    _down.Remove(uid);
            }
        }
    }

    /// <summary>
    /// False for those who cannot stand and for those who lie on purpose.
    /// </summary>
    private bool WantsUp(EntityUid uid)
    {
        return _mobs.IsAlive(uid)
            && !HasComp<ActorComponent>(uid)
            && !HasComp<SleepingComponent>(uid)
            && !(TryComp<BuckleComponent>(uid, out var buckle) && buckle.Buckled)
            && !_speech.IsIntimate(uid);
    }

    private void GetUp(EntityUid uid)
    {
        // Nothing holds it down, it was only never told to stand. Lost legs and the like refuse here.
        if (!TryComp<KnockedDownComponent>(uid, out var knocked))
        {
            if (_standing.Stand(uid))
                _debug.LogAction(uid, "npc-stand", extra: "told");
            return;
        }

        if (knocked.DoAfterId == null && !_stun.CanStand((uid, knocked)))
        {
            _down.Remove(uid);
            return;
        }

        if (!_down.TryGetValue(uid, out var since))
        {
            _down[uid] = since = _timing.CurTime;
        }

        if (!knocked.AutoStand)
            _stun.SetAutoStand((uid, knocked), true);

        if (_timing.CurTime - since < Patience)
            return;

        _down.Remove(uid);
        _stun.CancelKnockdownDoAfter((uid, knocked));
        RemComp<KnockedDownComponent>(uid);
        _debug.LogAction(uid, "npc-stand", extra: "forced");
    }

    /// <summary>
    /// Writes down what has knocked the NPC over.
    /// </summary>
    private void OnDowned(Entity<HTNComponent> ent, ref DownedEvent args)
    {
        if (!_debug.Enabled || TryComp<BuckleComponent>(ent, out var buckle) && buckle.Buckled)
            return;

        var names = new List<string>();
        var trace = new StackTrace(1, false);
        for (var i = 0; i < Math.Min(trace.FrameCount, TraceFrames) && names.Count < TraceNames; i++)
        {
            if (trace.GetFrame(i)?.GetMethod() is not { DeclaringType: { } type } method
                || type.Namespace?.StartsWith("Content.", StringComparison.Ordinal) != true
                || type == typeof(NpcStandUpSystem)
                || type == typeof(StandingStateSystem))
                continue;

            names.Add($"{type.Name}.{method.Name}");
        }

        _debug.LogAction(ent, "npc-down", extra: $"by={string.Join('<', names)}");
    }
}

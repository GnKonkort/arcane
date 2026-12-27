using Content.Shared._Arcane.ERP;
using Content.Shared._Arcane.ErpPanel;
using Content.Shared._Citadel.TentacleKudzu;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.Humanoid;
using Content.Shared.Inventory.Events;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.TentacleKudzu;

/// <summary>
/// Worn tentacle clumps raise arousal up to their cap and sometimes use a vagina or anus panel interaction.
/// </summary>
public sealed class TentacleClumpSystem : EntitySystem
{
    [Dependency] private readonly ArousalSystem _arousal = default!;
    [Dependency] private readonly SharedErpPanelSystem _erp = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TentacleClumpComponent, ClothingGotEquippedEvent>(OnEquipped);
        SubscribeLocalEvent<TentacleClumpComponent, ClothingGotUnequippedEvent>(OnUnequipped);
        SubscribeLocalEvent<TentacleClumpComponent, BeingEquippedAttemptEvent>(OnEquipAttempt);
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<TentacleClumpComponent, ClothingComponent>();
        while (query.MoveNext(out var uid, out var clump, out var clothing))
        {
            if (clump.Wearer is not { } wearer || TerminatingOrDeleted(wearer))
                continue;

            UpdateArousal(uid, clump, wearer);
            TryInteract(uid, clump, clothing, wearer);
        }
    }

    private void OnEquipped(Entity<TentacleClumpComponent> ent, ref ClothingGotEquippedEvent args)
    {
        ent.Comp.Wearer = args.Wearer;
        ent.Comp.NextInteract = _timing.CurTime + ent.Comp.InteractCooldown;
        UpdateArousal(ent.Owner, ent.Comp, args.Wearer);
    }

    private void OnUnequipped(Entity<TentacleClumpComponent> ent, ref ClothingGotUnequippedEvent args)
    {
        _arousal.RemovePassiveSource(args.Wearer, SourceId(ent.Owner));
        ent.Comp.Wearer = null;
    }

    private void OnEquipAttempt(Entity<TentacleClumpComponent> ent, ref BeingEquippedAttemptEvent args)
    {
        if (args.Slot != "groin")
            return;

        if (TryComp<HumanoidAppearanceComponent>(args.EquipTarget, out var humanoid)
            && humanoid.Sex is Sex.Female or Sex.Futanari)
            return;

        args.Cancel();
        args.Reason = Loc.GetString("tentacle-clump-wrong-sex");
    }

    private void UpdateArousal(EntityUid uid, TentacleClumpComponent clump, EntityUid wearer)
    {
        if (!TryComp<ArousalComponent>(wearer, out var arousal))
            return;

        var source = SourceId(uid);
        var value = _arousal.GetArousal(arousal);
        if (value >= clump.ArousalCap)
        {
            if (arousal.PassiveSources.ContainsKey(source))
                _arousal.RemovePassiveSource(wearer, source, arousal);
            return;
        }

        if (!arousal.PassiveSources.ContainsKey(source))
            _arousal.SetPassiveSource(wearer, source, clump.PassiveRate, arousal);
    }

    private void TryInteract(EntityUid uid, TentacleClumpComponent clump, ClothingComponent clothing, EntityUid wearer)
    {
        if (_timing.CurTime < clump.NextInteract)
            return;

        clump.NextInteract = _timing.CurTime + clump.InteractCooldown;

        if (!_random.Prob(clump.InteractChance))
            return;

        if (_mobState.IsIncapacitated(wearer) || !_mobState.IsAlive(wearer))
            return;

        var interactions = clothing.InSlot switch
        {
            "groin" => clump.GroinInteractions,
            "plug" => clump.AnusInteractions,
            _ => null,
        };

        if (interactions == null || interactions.Count == 0)
            return;

        _erp.TryProccessForcedInteraction(uid, wearer, _random.Pick(interactions), ignoreTargetRequirements: true);
    }

    private static string SourceId(EntityUid uid) => $"tentacle-clump-{uid}";
}

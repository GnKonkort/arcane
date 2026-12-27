using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Examine;
using Content.Shared.Fluids;
using Content.Shared.Fluids.Components;
using Content.Shared.Interaction;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Slippery;
using Content.Shared.Verbs;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

using Content.Shared._Arcane.Stains;

namespace Content.Shared._Citadel.Stains;

public sealed class SharedBodyStainSystem : EntitySystem
{
    private static readonly FixedPoint2 BleachCleanCost = FixedPoint2.New(5f);
    private static readonly FixedPoint2 CleanerCleanCost = FixedPoint2.New(5f);
    private static readonly FixedPoint2 WaterCleanCost = FixedPoint2.New(15f);
    private static readonly FixedPoint2 DirtApplicationEfficiency = FixedPoint2.New(0.5f);
    private static readonly FixedPoint2 SelfSplashAmount = FixedPoint2.New(5f);

    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly OpenableSystem _openable = default!;
    [Dependency] private readonly ReactiveSystem _reactive = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly SharedPuddleSystem _puddle = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BodyStainComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<BodyStainComponent, SpilledOnEvent>(OnSpilledOn);
        SubscribeLocalEvent<BodyStainComponent, SlippedEvent>(OnSlipped);
        SubscribeLocalEvent<BodyStainComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<BodyStainComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<BodyStainComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<BodyWetComponent, ExaminedEvent>(OnWetExamined);
    }

    private void OnMapInit(Entity<BodyStainComponent> ent, ref MapInitEvent args)
    {
        EnsureBodySolution(ent);
    }

    private void OnSpilledOn(Entity<BodyStainComponent> ent, ref SpilledOnEvent args)
    {
        ApplyContact(ent, args.Solution);
    }

    private void OnSlipped(Entity<BodyStainComponent> ent, ref SlippedEvent args)
    {
        var ev = new GetStainableSolutionEvent(ent.Owner);
        RaiseLocalEvent(args.Slipper, ev);

        if (!ev.Handled || ev.Solution == null)
            return;

        ApplyContact(ent, ev.Solution);
    }

    private void OnInteractUsing(Entity<BodyStainComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || args.Target != args.User)
            return;

        if (TrySplashSelf(ent, args.User, args.Used))
            args.Handled = true;
    }

    private void OnGetVerbs(Entity<BodyStainComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.User != ent.Owner || args.Using is not { } used)
            return;

        if (!HasComp<SpillableComponent>(used))
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("body-stain-verb-splash-self"),
            Act = () => TrySplashSelf(ent, user, used),
        });
    }

    private void OnExamined(Entity<BodyStainComponent> ent, ref ExaminedEvent args)
    {
        if (!TryGetBodySolution(ent, out _, out var solution) || solution.Volume <= 0)
            return;

        args.PushMarkup(Loc.GetString("body-stain-examine-dirty"));
    }

    private void OnWetExamined(Entity<BodyWetComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString("body-stain-examine-wet"));
    }

    /// <summary>
    /// Same contact path clothing uses, but the body only takes the stain sometimes.
    /// Water and cleaners still wash the body every time.
    /// </summary>
    public void ApplyContact(EntityUid uid, Solution source)
    {
        if (!TryComp<BodyStainComponent>(uid, out var stain))
            return;

        ApplyContact((uid, stain), source);
    }

    public void ApplyContact(Entity<BodyStainComponent> ent, Solution source)
    {
        if (!EnsureBodySolution(ent, out var target, out _))
            return;

        // Clothing already consumes the original spill. Work from a copy so
        // clothes still stain every time and the body roll stays independent.
        var sample = source.Clone();
        CleanStains(target, sample);

        if (_random.Prob(ent.Comp.StainChance))
            TransferStain(target, sample, ent.Comp.StainVolume);

        _solution.UpdateChemicals(target);
    }

    public bool WashBody(EntityUid uid, bool spillToFloor = true)
    {
        if (!TryComp<BodyStainComponent>(uid, out var stain))
            return false;

        var ent = new Entity<BodyStainComponent>(uid, stain);
        if (!TryGetBodySolution(ent, out var target, out var solution))
            return false;

        var washed = solution.Volume > 0;
        if (washed)
        {
            var dumped = _solution.SplitSolution(target, solution.Volume);
            if (spillToFloor && !_puddle.TrySpillAt(uid, dumped, out _, sound: false) && _net.IsServer)
                _solution.AddSolution(target, dumped);
        }

        return washed;
    }

    public void SetWet(EntityUid uid, float durationSeconds = 20f)
    {
        var wet = EnsureComp<BodyWetComponent>(uid);
        wet.DryAt = _timing.CurTime + TimeSpan.FromSeconds(durationSeconds);
        Dirty(uid, wet);
    }

    public bool TryGetStainVisual(EntityUid uid, out Color color, out int degree)
    {
        color = Color.White;
        degree = 0;

        if (!TryComp<BodyStainComponent>(uid, out var stain))
            return false;

        if (!TryGetBodySolution((uid, stain), out _, out var solution) || solution.Volume <= 0)
            return false;

        color = solution.GetColor(_prototype);
        degree = solution.Volume < stain.Degree2Volume
            ? 1
            : solution.Volume < stain.Degree3Volume ? 2 : 3;
        return true;
    }

    private bool TrySplashSelf(Entity<BodyStainComponent> ent, EntityUid user, EntityUid used)
    {
        if (!HasComp<SpillableComponent>(used))
            return false;

        if (_openable.IsClosed(used, user, predicted: true))
            return false;

        if (!_solution.TryGetDrainableSolution(used, out var soln, out var solution) || solution.Volume <= 0)
            return false;

        var split = _solution.SplitSolution(soln.Value, FixedPoint2.Min(SelfSplashAmount, solution.Volume));
        var stainEv = new SpilledOnEvent(used, split.Clone());
        RaiseLocalEvent(ent.Owner, stainEv);
        _reactive.DoEntityReaction(ent.Owner, split, ReactionMethod.Touch);

        _popup.PopupClient(Loc.GetString("body-stain-splash-self", ("spillable", used)), user, user);
        return true;
    }

    private bool EnsureBodySolution(Entity<BodyStainComponent> ent)
    {
        return EnsureBodySolution(ent, out _, out _);
    }

    private bool EnsureBodySolution(
        Entity<BodyStainComponent> ent,
        out Entity<SolutionComponent> target,
        out Solution solution)
    {
        target = default;
        solution = default!;

        // After map init, EnsureSolution creates the solution entity on the server only.
        // The client must wait for that entity to replicate instead of calling EnsureSolution.
        if (_net.IsClient)
        {
            if (!TryGetBodySolution(ent, out target, out solution))
                return false;

            solution.CanReact = false;
            return true;
        }

        if (!_solution.EnsureSolution(ent.Owner, ent.Comp.SolutionId, out var ensured, ent.Comp.MaxVolume) || ensured == null)
            return false;

        if (!_solution.TryGetSolution(ent.Owner, ent.Comp.SolutionId, out var soln, out var sol) || soln == null || sol == null)
            return false;

        sol.CanReact = false;
        target = soln.Value;
        solution = sol;
        return true;
    }

    private bool TryGetBodySolution(
        Entity<BodyStainComponent> ent,
        out Entity<SolutionComponent> target,
        out Solution solution)
    {
        target = default;
        solution = default!;

        if (!_solution.TryGetSolution(ent.Owner, ent.Comp.SolutionId, out var soln, out var sol) || soln == null || sol == null)
            return false;

        target = soln.Value;
        solution = sol;
        return true;
    }

    private void TransferStain(Entity<SolutionComponent> target, Solution source, FixedPoint2 amount)
    {
        var transferAmount = FixedPoint2.Min(amount * DirtApplicationEfficiency, target.Comp.Solution.AvailableVolume);
        if (transferAmount <= 0)
            return;

        var taken = source.SplitSolution(transferAmount);

        for (var i = taken.Contents.Count - 1; i >= 0; i--)
        {
            var entry = taken.Contents[i];
            if (entry.Reagent.Prototype != "Water" &&
                entry.Reagent.Prototype != "Bleach" &&
                entry.Reagent.Prototype != "SpaceCleaner")
                continue;

            source.AddReagent(entry.Reagent, entry.Quantity);
            taken.RemoveReagent(entry.Reagent, entry.Quantity);
        }

        if (taken.Volume > 0)
            _solution.AddSolution(target, taken);
    }

    private void CleanStains(Entity<SolutionComponent> target, Solution source)
    {
        CleanStainWith(target, source, "Bleach", BleachCleanCost);
        CleanStainWith(target, source, "SpaceCleaner", CleanerCleanCost);
        CleanStainWith(target, source, "Water", WaterCleanCost);
    }

    private void CleanStainWith(
        Entity<SolutionComponent> target,
        Solution source,
        ProtoId<ReagentPrototype> reagent,
        FixedPoint2 costPerUnit)
    {
        var stainVolume = target.Comp.Solution.Volume;
        if (stainVolume <= 0)
            return;

        var available = source.GetTotalPrototypeQuantity(reagent);
        if (available <= 0)
            return;

        var dirtRemoved = FixedPoint2.Min(stainVolume, available / costPerUnit);
        if (dirtRemoved <= 0)
            return;

        source.RemoveReagent(new ReagentId(reagent.Id, null), dirtRemoved * costPerUnit, ignoreReagentData: true);
        _solution.SplitSolution(target, dirtRemoved);
    }
}

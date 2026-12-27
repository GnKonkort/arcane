using Content.Goobstation.Maths.FixedPoint;
using Content.Shared._Citadel.ERP;
using Content.Shared._Arcane.ErpPanel;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.DoAfter;
using Content.Shared.Fluids;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Inventory.Events;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._Citadel.ERP;

/// <summary>
/// Fills body cavities during sex or from a held container, leaks them onto the floor,
/// and moves part of the anal contents into the stomach.
/// </summary>
public sealed class BodyCavitySystem : EntitySystem
{
    private static readonly TimeSpan PenetrationWindow = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan LeakInterval = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan AbsorbInterval = TimeSpan.FromSeconds(4);
    private static readonly FixedPoint2 EjaculateVolume = 10;
    private static readonly FixedPoint2 FemaleEjaculateVolume = 4;
    private static readonly VerbCategory InsertCategory = new("body-cavity-verb-category", null);

    [Dependency] private readonly SharedBodyCavitySystem _cavity = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;
    [Dependency] private readonly SharedPuddleSystem _puddle = default!;
    [Dependency] private readonly StomachSystem _stomach = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BodyCavityComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<BodyCavityComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<BodyCavityComponent, SexChangedEvent>(OnSexChanged);
        SubscribeLocalEvent<BodyCavityComponent, ErpInteractionCompletedEvent>(OnInteraction);
        SubscribeLocalEvent<BodyCavityComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<BodyCavityComponent, BodyCavityInsertDoAfterEvent>(OnInsertDoAfter);
        SubscribeLocalEvent<BodyCavityComponent, DidEquipEvent>(OnEquipmentChanged);
        SubscribeLocalEvent<BodyCavityComponent, DidUnequipEvent>(OnEquipmentChanged);
    }

    private void OnEquipmentChanged(Entity<BodyCavityComponent> ent, ref DidEquipEvent args)
    {
        _cavity.RefreshDisplay(ent.Owner, ent.Comp);
    }

    private void OnEquipmentChanged(Entity<BodyCavityComponent> ent, ref DidUnequipEvent args)
    {
        _cavity.RefreshDisplay(ent.Owner, ent.Comp);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<BodyCavityComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (now >= comp.NextLeakAt)
            {
                comp.NextLeakAt = now + LeakInterval;
                Leak(uid, comp);
            }

            if (now >= comp.NextAbsorbAt)
            {
                comp.NextAbsorbAt = now + AbsorbInterval;
                AbsorbFromAnus(uid, comp);
            }
        }
    }

    /// <summary>
    /// Deposits ejaculate into a recently penetrated vessel. Returns how much was stored.
    /// </summary>
    public FixedPoint2 TryDepositEjaculation(EntityUid uid, Sex sex)
    {
        if (!TryComp<BodyCavityComponent>(uid, out var self))
            return FixedPoint2.Zero;

        if (sex is Sex.Female)
        {
            if (_timing.CurTime > self.LastReceivedAt + PenetrationWindow || self.LastReceivedCavity != BodyCavityKind.Vagina)
                return FixedPoint2.Zero;

            return Deposit(uid, BodyCavityKind.Vagina, "FemCum", FemaleEjaculateVolume);
        }

        if (sex is not (Sex.Male or Sex.Futanari))
            return FixedPoint2.Zero;

        if (self.LastReceiver is not { } receiver
            || TerminatingOrDeleted(receiver)
            || _timing.CurTime > self.LastPenetrationAt + PenetrationWindow)
            return FixedPoint2.Zero;

        return Deposit(receiver, self.LastCavity, "Semen", EjaculateVolume);
    }

    private void OnMapInit(Entity<BodyCavityComponent> ent, ref MapInitEvent args)
    {
        _cavity.EnsureVessels(ent.Owner, ent.Comp);
    }

    private void OnStartup(Entity<BodyCavityComponent> ent, ref ComponentStartup args)
    {
        _cavity.EnsureVessels(ent.Owner, ent.Comp);
    }

    private void OnSexChanged(Entity<BodyCavityComponent> ent, ref SexChangedEvent args)
    {
        var hadVagina = ent.Comp.HasVagina;
        _cavity.EnsureVessels(ent.Owner, ent.Comp);
        if (hadVagina && !ent.Comp.HasVagina)
            SpillAll(ent.Owner, BodyCavityKind.Vagina, ent.Comp);
    }

    private void OnInteraction(Entity<BodyCavityComponent> ent, ref ErpInteractionCompletedEvent args)
    {
        if (!_prototype.TryIndex<PanelInteractionPrototype>(args.InteractionId, out var interaction)
            || interaction.FillsCavity is not { } cavity)
            return;

        var receiver = interaction.ReceiverIsUser ? args.User : args.Target;
        var penetrator = interaction.ReceiverIsUser ? args.Target : args.User;
        if (!TryComp<BodyCavityComponent>(penetrator, out var penetratorCavity))
            return;

        if (!_cavity.HasCavity(receiver, cavity))
            return;

        penetratorCavity.LastReceiver = receiver;
        penetratorCavity.LastCavity = cavity;
        penetratorCavity.LastPenetrationAt = _timing.CurTime;

        if (TryComp<BodyCavityComponent>(receiver, out var receiverCavity))
        {
            receiverCavity.LastReceivedCavity = cavity;
            receiverCavity.LastReceivedAt = _timing.CurTime;
        }
    }

    private void OnGetVerbs(Entity<BodyCavityComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess)
            return;

        var user = args.User;
        var target = ent.Owner;
        if (user != target && !_interaction.InRangeUnobstructed(user, target))
            return;

        var item = args.Using ?? _hands.GetActiveItem(user);
        if (item == null || !TryGetHeldSource(user, item, out _, out _))
            return;

        AddInsertVerb(args, user, target, item.Value, BodyCavityKind.Anus);
        if (ent.Comp.HasVagina)
            AddInsertVerb(args, user, target, item.Value, BodyCavityKind.Vagina);
    }

    private void AddInsertVerb(GetVerbsEvent<AlternativeVerb> args, EntityUid user, EntityUid target, EntityUid source, BodyCavityKind cavity)
    {
        var text = Loc.GetString(cavity == BodyCavityKind.Vagina
            ? "body-cavity-verb-vagina"
            : "body-cavity-verb-anus");

        args.Verbs.Add(new AlternativeVerb
        {
            Text = text,
            Category = InsertCategory,
            Act = () => StartInsert(user, target, source, cavity),
            Icon = new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/dot.svg.192dpi.png")),
        });
    }

    private void StartInsert(EntityUid user, EntityUid target, EntityUid source, BodyCavityKind cavity)
    {
        if (!TryComp<BodyCavityComponent>(target, out var comp) || !_cavity.HasCavity(target, cavity, comp))
            return;

        if (!TryGetHeldSource(user, source, out _, out var available) || available <= FixedPoint2.Zero)
        {
            _popup.PopupEntity(Loc.GetString("body-cavity-empty-source"), user, user);
            return;
        }

        if (_cavity.GetFreeSpace(target, cavity, comp) <= FixedPoint2.Zero)
        {
            _popup.PopupEntity(Loc.GetString("body-cavity-full"), user, user);
            return;
        }

        var doAfter = new DoAfterArgs(EntityManager, user, TimeSpan.FromSeconds(2), new BodyCavityInsertDoAfterEvent(cavity), target, target, source)
        {
            BreakOnMove = true,
            NeedHand = true,
            BreakOnHandChange = true,
        };

        _doAfter.TryStartDoAfter(doAfter);
    }

    private void OnInsertDoAfter(Entity<BodyCavityComponent> ent, ref BodyCavityInsertDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.Used is not { } used)
            return;

        args.Handled = true;
        if (!TryGetHeldSource(args.User, used, out var sourceSoln, out var available) || sourceSoln == null || available <= FixedPoint2.Zero)
            return;

        var free = _cavity.GetFreeSpace(ent.Owner, args.Cavity, ent.Comp);
        if (free <= FixedPoint2.Zero)
            return;

        var amount = available;
        if (TryComp<InjectorComponent>(used, out var injector) && injector.CurrentTransferAmount is { } transfer)
            amount = FixedPoint2.Min(amount, transfer);

        amount = FixedPoint2.Min(amount, free);
        if (amount <= FixedPoint2.Zero)
            return;

        var split = _solution.SplitSolution(sourceSoln.Value, amount);
        var accepted = _cavity.TryAdd(ent.Owner, args.Cavity, split, ent.Comp);
        if (accepted < split.Volume)
        {
            var leftover = split.SplitSolution(split.Volume - accepted);
            _solution.TryAddSolution(sourceSoln.Value, leftover);
        }

        if (accepted <= FixedPoint2.Zero)
            return;

        var cavityName = Loc.GetString(args.Cavity == BodyCavityKind.Vagina
            ? "body-cavity-name-vagina"
            : "body-cavity-name-anus");
        _popup.PopupEntity(Loc.GetString("body-cavity-inserted", ("target", ent.Owner), ("cavity", cavityName), ("amount", accepted)), ent.Owner, args.User);
    }

    private void Leak(EntityUid uid, BodyCavityComponent comp)
    {
        LeakVessel(uid, BodyCavityKind.Vagina, comp);
        LeakVessel(uid, BodyCavityKind.Anus, comp);
        _cavity.RefreshDisplay(uid, comp);
    }

    private void LeakVessel(EntityUid uid, BodyCavityKind cavity, BodyCavityComponent comp)
    {
        if (!_cavity.TryGetSolution(uid, cavity, out var soln, out var solution, comp) || soln == null || solution == null)
            return;

        if (solution.Volume <= FixedPoint2.Zero)
            return;

        var scale = _cavity.LeakScale(uid, cavity);
        if (scale <= 0f)
            return;

        // Slow drain. A fuller vessel still leaks faster, but not as a flood.
        var amount = FixedPoint2.New((0.02f + solution.Volume.Float() * 0.003f) * scale);
        amount = FixedPoint2.Min(amount, solution.Volume);
        if (amount <= FixedPoint2.Zero)
            return;

        var split = _solution.SplitSolution(soln.Value, amount);
        _puddle.TrySpillAt(uid, split, out _, sound: false);
    }

    private void AbsorbFromAnus(EntityUid uid, BodyCavityComponent comp)
    {
        if (!_cavity.TryGetSolution(uid, BodyCavityKind.Anus, out var soln, out var solution, comp) || soln == null || solution == null)
            return;

        if (solution.Volume <= FixedPoint2.Zero)
            return;

        if (!_body.TryGetBodyOrganEntityComps<StomachComponent>((uid, null), out var stomachs) || stomachs.Count == 0)
            return;

        var amount = FixedPoint2.Min(FixedPoint2.New(1), solution.Volume * 0.25f);
        if (amount <= FixedPoint2.Zero)
            amount = solution.Volume;

        var portion = _solution.SplitSolution(soln.Value, amount);

        var stomach = stomachs[0];
        if (_stomach.TryTransferSolution(stomach.Owner, portion, stomach.Comp1))
        {
            _cavity.RefreshDisplay(uid, comp);
            return;
        }

        _solution.TryAddSolution(soln.Value, portion);
    }

    private FixedPoint2 Deposit(EntityUid uid, BodyCavityKind cavity, string reagent, FixedPoint2 amount)
    {
        if (!_cavity.HasCavity(uid, cavity))
            return FixedPoint2.Zero;

        var added = new Solution([new ReagentQuantity(reagent, amount)]);
        var accepted = _cavity.TryAdd(uid, cavity, added);
        var leftover = amount - accepted;
        if (leftover > FixedPoint2.Zero)
            _puddle.TrySpillAt(uid, new Solution([new ReagentQuantity(reagent, leftover)]), out _, sound: false);

        return accepted;
    }

    private void SpillAll(EntityUid uid, BodyCavityKind cavity, BodyCavityComponent comp)
    {
        if (!_cavity.TryGetSolution(uid, cavity, out var soln, out var solution, comp) || soln == null || solution == null)
            return;

        if (solution.Volume <= FixedPoint2.Zero)
            return;

        var split = _solution.SplitSolution(soln.Value, solution.Volume);
        _puddle.TrySpillAt(uid, split, out _, sound: false);
        _cavity.RefreshDisplay(uid, comp);
    }

    private bool TryGetHeldSource(EntityUid user, EntityUid? used, out Entity<SolutionComponent>? soln, out FixedPoint2 volume)
    {
        soln = null;
        volume = FixedPoint2.Zero;

        var item = used ?? _hands.GetActiveItem(user);
        if (item == null || !HasComp<SolutionContainerManagerComponent>(item.Value))
            return false;

        if (TryComp<InjectorComponent>(item.Value, out var injector)
            && _solution.TryGetSolution(item.Value, injector.SolutionName, out soln, out var injectorSolution)
            && injectorSolution.Volume > FixedPoint2.Zero)
        {
            volume = injectorSolution.Volume;
            return true;
        }

        if (_solution.TryGetDrainableSolution(item.Value, out soln, out var drainable) && drainable.Volume > FixedPoint2.Zero)
        {
            volume = drainable.Volume;
            return true;
        }

        if (!TryComp<SolutionContainerManagerComponent>(item.Value, out var manager))
            return false;

        foreach (var name in manager.Containers)
        {
            if (!_solution.TryGetSolution(item.Value, name, out var candidate, out var solution) || solution.Volume <= FixedPoint2.Zero)
                continue;

            soln = candidate;
            volume = solution.Volume;
            return true;
        }

        return false;
    }
}

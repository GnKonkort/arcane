using Content.Shared.Clothing.Components;
using Content.Shared.Examine;
using Content.Shared.Inventory;
using Content.Shared.Tag;
using Content.Shared.Verbs;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._Citadel.ERP;

/// <summary>
/// Lets pants jumpsuits unzip the fly. Skirts are excluded.
/// </summary>
public sealed class ErpJumpsuitFlySystem : EntitySystem
{
    private static readonly ProtoId<TagPrototype> SkirtTag = "Skirt";

    [Dependency] private readonly TagSystem _tag = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ErpJumpsuitFlyComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<ErpJumpsuitFlyComponent, ExaminedEvent>(OnExamined);
    }

    public bool IsFlyOpen(EntityUid uid)
    {
        return TryComp<ErpJumpsuitFlyComponent>(uid, out var fly) && fly.Open && !IsSkirt(uid);
    }

    /// <summary>
    /// Opens or closes the fly without a menu. False when this clothing has none or it is already so.
    /// </summary>
    public bool TrySetOpen(EntityUid uid, bool open)
    {
        if (!TryComp<ErpJumpsuitFlyComponent>(uid, out var fly) || fly.Open == open || IsSkirt(uid))
            return false;

        SetOpen((uid, fly), open);
        return true;
    }

    private void OnGetVerbs(Entity<ErpJumpsuitFlyComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null)
            return;

        if (IsSkirt(ent.Owner))
            return;

        if (!TryComp<ClothingComponent>(ent.Owner, out var clothing) ||
            clothing.InSlotFlag != SlotFlags.INNERCLOTHING)
        {
            return;
        }

        var open = ent.Comp.Open;
        args.Verbs.Add(new AlternativeVerb
        {
            Act = () => SetOpen(ent, !open),
            Text = Loc.GetString(open ? "erp-jumpsuit-fly-close" : "erp-jumpsuit-fly-open"),
            Icon = new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/fold.svg.192dpi.png")),
            Priority = 1,
        });
    }

    private void OnExamined(Entity<ErpJumpsuitFlyComponent> ent, ref ExaminedEvent args)
    {
        if (!ent.Comp.Open || IsSkirt(ent.Owner))
            return;

        args.PushMarkup(Loc.GetString("erp-jumpsuit-fly-open-examine"));
    }

    private void SetOpen(Entity<ErpJumpsuitFlyComponent> ent, bool open)
    {
        if (ent.Comp.Open == open)
            return;

        ent.Comp.Open = open;
        Dirty(ent);

        var wearer = Transform(ent.Owner).ParentUid;
        var ev = new ErpJumpsuitFlyChangedEvent(ent.Owner, open);
        RaiseLocalEvent(wearer, ref ev);
    }

    private bool IsSkirt(EntityUid uid) => _tag.HasTag(uid, SkirtTag);
}

/// <summary>
/// Raised on the wearer after a jumpsuit fly is opened or closed.
/// </summary>
[ByRefEvent]
public readonly record struct ErpJumpsuitFlyChangedEvent(EntityUid Clothing, bool Open);

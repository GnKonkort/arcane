using Content.Shared._Arcane.ERP;
using Content.Shared._Arcane.ERP.OrgansAppearance;
using Content.Shared._Arcane.ERP.Preferences;
using Content.Shared._Citadel.ERP;
using Content.Shared.Chat;
using Content.Shared.Humanoid;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Content.Shared.Popups;

namespace Content.Shared._Arcane.ErpPanel;
// ATTATION CAT AHEAD
//         .                 .
//        . .               . .
//       .   .             .   .
//      .     . . . . . . .     .
//      .                       .
//     .      ..         ..      .
//  . . .     ..         ..     . . .
//     .            .            .
//  . . .        .  .  .        . . .
//      .                       .
//        . .               . .
//            . . . . . . .
//          .               .
//        .                   .           .
//       .                     .         .
//       .                     .        .
//       .                     .      .
//        .   .           .   .   . .
//         . . . . . . . . . . . .
// Thank you for attaion
public sealed class SharedErpPanelSystem : EntitySystem
{
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _ticking = default!;
    [Dependency] private readonly ArousalSystem _arousal = default!;
    [Dependency] private readonly SharedChatSystem _chat = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;

    private static readonly EntProtoId HeartsProto = new("EffectHearts");

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ErpPanelOwnerComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ErpPanelOwnerComponent, ErpPanelOpenEvent>(OnOpenPanel);
        SubscribeLocalEvent<ErpPanelOwnerComponent, BoundUIClosedEvent>(OnBoundUIClosed);
        SubscribeLocalEvent<ErpPanelOwnerComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);

        Subs.BuiEvents<ErpPanelOwnerComponent>(ErpPanelKey.Key, subs =>
        {
            subs.Event<ErpPanelSendMessage>(OnSendMessage);
            subs.Event<ErpPanelSetMultipliersMessage>(OnSetMultipliers);
            // модифицированно Citadel
            subs.Event<ErpPanelToggleErectMessage>(OnToggleErect);
        });
    }

    private void OnMapInit(Entity<ErpPanelOwnerComponent> entity, ref MapInitEvent args)
    {
        var interfaceData = new InterfaceData(
            clientType: "Content.Client._Arcane.ErpPanel.ErpPanelWindowBUI"
        );

        _ui.SetUi(entity.Owner, ErpPanelKey.Key, interfaceData);
    }

    private void OnOpenPanel(Entity<ErpPanelOwnerComponent> entity, ref ErpPanelOpenEvent args)
    {
        if (!IsValidUi(entity.Owner, args.Target))
            return;

        if (!_interaction.IsAccessible(entity.Owner, args.Target))
            return;

        TryOpenPanel(entity.Owner, args.Target);
        entity.Comp.Target = args.Target;
    }

    private void OnBoundUIClosed(Entity<ErpPanelOwnerComponent> entity, ref BoundUIClosedEvent args)
    {
        if (args.UiKey is not ErpPanelKey.Key)
            return;

        entity.Comp.Target = null;
    }

    private void OnSendMessage(Entity<ErpPanelOwnerComponent> entity, ref ErpPanelSendMessage args)
    {
        var user = args.Actor;
        var target = entity.Comp.Target;
        if (target == null || user != entity.Owner)
            return;

        ProccessInteraction(user, target.Value, args.Interaction);
    }

    private void OnSetMultipliers(Entity<ErpPanelOwnerComponent> entity, ref ErpPanelSetMultipliersMessage args)
    {
        if (args.Actor != entity.Owner)
            return;

        entity.Comp.ArousalMultiplier = Math.Clamp(args.Arousal, 0, 300);
        entity.Comp.MoanMultiplier = Math.Clamp(args.Moaning, 0, 300);
        Dirty(entity);
    }

    // модифицированно Citadel
    private void OnToggleErect(Entity<ErpPanelOwnerComponent> entity, ref ErpPanelToggleErectMessage args)
    {
        if (args.Actor != entity.Owner)
            return;

        if (!TryComp<ErpOrganVisualsComponent>(entity.Owner, out var visuals)
            || !visuals.Organs.ContainsKey(ErpOrganSlots.Penis))
        {
            return;
        }

        visuals.ForceErect = !visuals.ForceErect;
        Dirty(entity.Owner, visuals);
    }

    private void OnGetVerbs(
        Entity<ErpPanelOwnerComponent> ent,
        ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!HasComp<ErpPanelOwnerComponent>(args.User))
            return;

        if (!HasComp<ArousalComponent>(args.User))
            return;

        if (!HasComp<ArousalComponent>(ent.Owner))
            return;

        var user = args.User;

        AlternativeVerb verb = new()
        {
            Act = () =>
            {
                var ev = new ErpPanelOpenEvent(ent.Owner);
                RaiseLocalEvent(user, ref ev);
            },
            Text = Loc.GetString("erp-panel-open-verb"),
            Icon = new SpriteSpecifier.Texture(
                new("/Textures/_Arcane/Interface/heartIcon.png")),
            Priority = 2
        };

        args.Verbs.Add(verb);
    }

    // модифицированно Citadel: returns whether it happened, because visitors act by the same rules as players.
    public bool ProccessInteraction(EntityUid user, EntityUid target, string interactionId)
    {
        if (!_prototype.TryIndex<PanelInteractionPrototype>(interactionId, out var interaction))
            return false;

        if (!IsValidInteraction(user, target, interaction))
            return false;

        if (!TryComp<ErpPanelOwnerComponent>(user, out var userPanel))
            return false;

        if (!CheckRequirements(user, target, interaction))
            return false;

        if (interaction.TargetArouse != 0 && TryComp<ArousalComponent>(target, out var targetArousalComp))
        {
            var targetDelta = interaction.TargetArouse * GetArousalMultiplier(target);
            var currentTargetArousal = _arousal.GetArousal(targetArousalComp);

            if (targetDelta < 0 && Math.Abs(targetDelta) > currentTargetArousal)
                targetDelta = -currentTargetArousal;

            if (targetDelta > 0)
                Spawn(HeartsProto, _transform.GetMapCoordinates(target));

            _arousal.AddArousal(target, targetDelta);
            ProccessMoan(target);
        }

        userPanel.Cooldowns[interaction.ID] = _ticking.CurTime;
        Dirty(user, userPanel);

        ProccessMessages(user, target, interaction);
        ProccessSounds(user, interaction);
        RaiseInteractionCompleted(user, target, interaction.ID); // модифицированно Citadel

        if (interaction.ChanceLickCum > 0f && TryComp<CumOverlayComponent>(target, out var cumComp))
        {
            if (_random.Prob(interaction.ChanceLickCum))
            {
                cumComp.Count--;
                Dirty(target, cumComp);

                if (cumComp.Count <= 0)
                {
                    RemComp(target, cumComp);
                    _popup.PopupEntity(Loc.GetString("erp-panel-lick-cum-success", ("user", user), ("target", target)), target);
                }
            }
        }

        if (user == target)
            return true;

        if (interaction.UserArouse != 0 && TryComp<ArousalComponent>(user, out var userArousalComp))
        {
            var userDelta = interaction.UserArouse * GetArousalMultiplier(user);
            var currentUserArousal = _arousal.GetArousal(userArousalComp);

            if (userDelta < 0 && Math.Abs(userDelta) > currentUserArousal)
                userDelta = -currentUserArousal;

            _arousal.AddArousal(user, userDelta);
            ProccessMoan(user);
        }

        return true;
    }

    public void ProccessMoan(EntityUid uid, float customMoaning = 100)
    {
        if (!TryComp<ArousalComponent>(uid, out var userArousal) || userArousal.LastValue <= 0 || userArousal.MaxArousal == 0)
            return;

        if (!TryComp<HumanoidAppearanceComponent>(uid, out var userHumanoid))
            return;

        if (TryComp<ErpPanelOwnerComponent>(uid, out var panel))
            customMoaning *= panel.MoanMultiplier / 100;

        var userMoanChance = userArousal.LastValue / userArousal.MaxArousal * customMoaning / 100f;
        userMoanChance = Math.Clamp(userMoanChance, 0f, 1f);

        if (_random.Prob(userMoanChance) && _arousal.TryMoan(uid, userArousal))
            MoanWithGender(uid, userHumanoid.Gender, userArousal.LastValue / userArousal.MaxArousal);
    }

    private float GetArousalMultiplier(EntityUid uid)
    {
        return TryComp<ErpPanelOwnerComponent>(uid, out var panel) ? panel.ArousalMultiplier / 100 : 1;
    }

    private void MoanWithGender(EntityUid uid, Gender userHumanoid, float arousalPercent)
    {
        var collection = ErpAudio.MoanSounds.GetValueOrDefault(userHumanoid, ErpAudio.MoanSounds[Gender.Female]);

        if (!_prototype.TryIndex(collection, out var soundCollection))
            return;

        if (soundCollection.PickFiles.Count == 0)
            return;

        arousalPercent = Math.Clamp(arousalPercent, 0f, 1f);

        var index = (int) Math.Ceiling(arousalPercent * soundCollection.PickFiles.Count) - 1; // WTF??????
        index += _random.Next(-2, 1);
        index = Math.Clamp(index, 0, soundCollection.PickFiles.Count - 1);

        var audioParams = new AudioParams()
        {
            Variation = 0.125f,
            MaxDistance = 4f,
        };

        _audio.PlayPvs(new ResolvedCollectionSpecifier(collection, index), uid, audioParams);

        _chat.TrySendInGameICMessage(uid, Loc.GetString("moan-message"), InGameICChatType.Emote, true, checkEmote: false);
    }

    private void ProccessMessages(EntityUid user, EntityUid target, PanelInteractionPrototype interaction)
    {
        var messagesCollection = user == target ? interaction.SelfMessages : interaction.Messages;

        var message = _random.Pick(messagesCollection)
            .Replace("$target", Identity.Name(target, EntityManager, user));

        _chat.TrySendInGameICMessage(user, message, InGameICChatType.Emote, false, checkEmote: false);
    }

    private void ProccessSounds(EntityUid user, PanelInteractionPrototype interaction)
    {
        if (interaction.Sounds.Count == 0)
            return;

        var resSound = _random.Pick(interaction.Sounds);
        var sound = new SoundPathSpecifier(resSound);
        _audio.PlayPvs(sound, user);
    }

    private void TryOpenPanel(EntityUid user, EntityUid target)
    {
        if (!IsValidUi(user, target))
            return;

        _ui.TryOpenUi(user, ErpPanelKey.Key, user);

        var state = new ErpPanelBuiState(GetNetEntity(user), GetNetEntity(target));
        _ui.SetUiState(user, ErpPanelKey.Key, state);
    }

    private bool IsValidUi(EntityUid user, EntityUid target)
    {
        if (!HasComp<ErpPanelOwnerComponent>(user))
            return false;

        if (!HasComp<ErpPanelOwnerComponent>(target))
            return false;

        if (_mobState.IsIncapacitated(target))
            return false;

        if (!HasComp<ArousalComponent>(user) || !HasComp<ArousalComponent>(target))
            return false;

        return true;
    }

    private bool IsValidInteraction(EntityUid user, EntityUid target, PanelInteractionPrototype interaction)
    {
        if (_mobState.IsIncapacitated(target))
            return false;

        if (!_interaction.InRangeAndAccessible(user, target, interaction.Range))
            return false;

        if (user == target && interaction.SelfMessages.Count == 0)
            return false;

        if (user != target && interaction.Messages.Count == 0)
            return false;

        if (!TryComp<ErpPanelOwnerComponent>(user, out var userPanel))
            return false;

        if (!HasComp<ErpPanelOwnerComponent>(target))
            return false;

        if (!HasComp<ArousalComponent>(user) || !HasComp<ArousalComponent>(target))
            return false;

        if (IsErpInteraction(interaction) && !CanUseErp(user, target))
            return false;

        if (userPanel.Cooldowns.TryGetValue(interaction.ID, out var lastUse) && lastUse + interaction.Cooldown > _ticking.CurTime)
            return false;

        return true;
    }

    private static bool IsErpInteraction(PanelInteractionPrototype interaction)
    {
        return interaction.Tags.Contains(ErpPanelConstants.ErpInteractionTag);
    }

    private bool CanUseErp(EntityUid user, EntityUid target)
    {
        if (TryComp<ErpStatusComponent>(user, out var userStatus) && userStatus.Preference == ErpPreference.No)
            return false;

        if (user != target &&
            TryComp<ErpStatusComponent>(target, out var targetStatus) &&
            targetStatus.Preference == ErpPreference.No)
            return false;

        return true;
    }

    private bool CheckRequirements(EntityUid user, EntityUid target, PanelInteractionPrototype interaction)
    {
        var passed = true;

        if (interaction.UserRequirements != null)
        {
            foreach (var requirement in interaction.UserRequirements)
            {
                if (!requirement.IsAvailable(user, EntityManager))
                    passed = false;
            }
        }

        if (interaction.TargetRequirements != null)
        {
            foreach (var requirement in interaction.TargetRequirements)
            {
                if (!requirement.IsAvailable(target, EntityManager))
                    passed = false;
            }
        }

        return passed;
    }

    /// <summary>
    /// Runs a panel interaction for a non-human actor, such as tentacle kudzu.
    /// The actor does not need a panel, arousal, or the interaction's user requirements.
    /// Target requirements, ERP preference, range, and the incapacitated check still apply.
    /// Worn tentacle clumps can skip target requirements so the inserted knot still interacts.
    /// </summary>
    public bool TryProccessForcedInteraction(EntityUid user, EntityUid target, string interactionId, bool ignoreTargetRequirements = false)
    {
        if (!_prototype.TryIndex<PanelInteractionPrototype>(interactionId, out var interaction))
            return false;

        if (_mobState.IsIncapacitated(target))
            return false;

        if (!_interaction.InRangeUnobstructed(user, target, interaction.Range))
            return false;

        if (user != target && interaction.Messages.Count == 0)
            return false;

        if (!HasComp<ErpPanelOwnerComponent>(target) || !HasComp<ArousalComponent>(target))
            return false;

        if (IsErpInteraction(interaction) &&
            TryComp<ErpStatusComponent>(target, out var targetStatus) &&
            targetStatus.Preference == ErpPreference.No)
            return false;

        if (!ignoreTargetRequirements && interaction.TargetRequirements != null)
        {
            foreach (var requirement in interaction.TargetRequirements)
            {
                if (!requirement.IsAvailable(target, EntityManager))
                    return false;
            }
        }

        if (interaction.TargetArouse != 0 && TryComp<ArousalComponent>(target, out var targetArousalComp))
        {
            var targetDelta = interaction.TargetArouse * GetArousalMultiplier(target);
            var currentTargetArousal = _arousal.GetArousal(targetArousalComp);

            if (targetDelta < 0 && Math.Abs(targetDelta) > currentTargetArousal)
                targetDelta = -currentTargetArousal;

            if (targetDelta > 0)
                Spawn(HeartsProto, _transform.GetMapCoordinates(target));

            _arousal.AddArousal(target, targetDelta);
            ProccessMoan(target);
        }

        ProccessMessages(user, target, interaction);
        ProccessSounds(user, interaction);
        RaiseInteractionCompleted(user, target, interaction.ID);
        return true;
    }

    private void RaiseInteractionCompleted(EntityUid user, EntityUid target, string interactionId)
    {
        var ev = new ErpInteractionCompletedEvent(user, target, interactionId);
        RaiseLocalEvent(target, ref ev);
        if (user != target)
            RaiseLocalEvent(user, ref ev);

        // модифицированно Citadel
        var witness = new Content.Shared._Citadel.ERP.ErpInteractionWitnessEvent(user, target, interactionId);
        RaiseLocalEvent(witness);
    }

    /// <summary>
    /// True when the target meets this interaction's target requirements.
    /// </summary>
    public bool TargetMeetsRequirements(EntityUid target, string interactionId)
    {
        if (!_prototype.TryIndex<PanelInteractionPrototype>(interactionId, out var interaction))
            return false;

        if (interaction.TargetRequirements == null)
            return true;

        foreach (var requirement in interaction.TargetRequirements)
        {
            if (!requirement.IsAvailable(target, EntityManager))
                return false;
        }

        return true;
    }
}

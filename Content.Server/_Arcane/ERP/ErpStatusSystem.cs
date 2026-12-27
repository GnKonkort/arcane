using Content.Server.Preferences.Managers;
using Content.Shared._Arcane.ERP;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;
using Robust.Shared.GameObjects;
using Robust.Shared.Player;

namespace Content.Server._Arcane.ERP;

public sealed class ErpStatusSystem : EntitySystem
{
    [Dependency] private readonly IServerPreferencesManager _prefs = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<HumanoidAppearanceComponent, PlayerAttachedEvent>(OnPlayerAttached);
        // модифицированно Citadel
        SubscribeLocalEvent<HumanoidAppearanceComponent, MapInitEvent>(OnHumanoidMapInit);
    }

    // модифицированно Citadel
    private void OnHumanoidMapInit(Entity<HumanoidAppearanceComponent> ent, ref MapInitEvent args)
    {
        EnsureComp<Content.Shared._Arcane.ErpPanel.ErpPanelOwnerComponent>(ent);
        EnsureComp<ArousalComponent>(ent);
        EnsureComp<ErpAllowedComponent>(ent);
        EnsureComp<ErpStatusComponent>(ent);
        _ui.SetUi(ent.Owner, Content.Shared._Arcane.ErpPanel.ErpPanelKey.Key, new Robust.Shared.GameObjects.InterfaceData("Content.Client._Arcane.ErpPanel.ErpPanelWindowBUI"));
    }

    private void OnPlayerAttached(Entity<HumanoidAppearanceComponent> ent, ref PlayerAttachedEvent args)
    {
        if (!HasComp<ErpAllowedComponent>(ent))
            return;

        var profile = _prefs.GetPreferencesOrNull(args.Player.UserId)?.SelectedCharacter as HumanoidCharacterProfile;
        var preference = profile?.ErpPreference ?? ErpPreference.Ask;

        EnsureComp<ArousalComponent>(ent);

        var comp = EnsureComp<ErpStatusComponent>(ent);
        var oldPreference = comp.Preference;
        comp.Preference = preference;
        Dirty(ent, comp);

        if (oldPreference != preference)
            RaiseLocalEvent(ent, new ErpPreferenceChangedEvent(oldPreference, preference));
    }
}

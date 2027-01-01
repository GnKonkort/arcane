using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Administration;
using Content.Shared.Eui;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// The window where administrators make visitors. It reaches only what <see cref="VisitorPresetSystem"/> keeps.
/// </summary>
public sealed class VisitorPresetsEui : BaseEui
{
    public const AdminFlags Needed = AdminFlags.Fun;

    [Dependency] private readonly IAdminManager _admins = default!;
    [Dependency] private readonly IEntityManager _entities = default!;

    private readonly VisitorPresetSystem _presets;
    private readonly StationVisitorSystem _visitors;

    public VisitorPresetsEui()
    {
        IoCManager.InjectDependencies(this);
        _presets = _entities.System<VisitorPresetSystem>();
        _visitors = _entities.System<StationVisitorSystem>();
    }

    public override void Opened()
    {
        base.Opened();
        _presets.Changed += StateDirty;
        _admins.OnPermsChanged += OnPermsChanged;
        StateDirty();
    }

    public override void Closed()
    {
        base.Closed();
        _presets.Changed -= StateDirty;
        _admins.OnPermsChanged -= OnPermsChanged;
    }

    public override EuiStateBase GetNewState()
    {
        return new VisitorPresetsEuiState(_presets.ListLooks(), _presets.ListOutfits());
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);
        if (IsShutDown || !_admins.HasAdminFlag(Player, Needed))
            return;

        switch (msg)
        {
            case VisitorPresetsEuiMsg.OpenLook open when _presets.TryGetLook(open.Id, out var look):
                SendMessage(new VisitorPresetsEuiMsg.Look(look));
                break;
            case VisitorPresetsEuiMsg.Look { Preset: { Profile: not null } look }:
                var lookSaved = _presets.TrySave(look, Player, out var lookText);
                if (lookSaved)
                    SendMessage(new VisitorPresetsEuiMsg.Look(look));
                Tell(lookText, !lookSaved);
                break;
            case VisitorPresetsEuiMsg.Outfit { Preset: { } outfit }:
                var outfitSaved = _presets.TrySave(outfit, Player, out var outfitText);
                if (outfitSaved)
                    SendMessage(new VisitorPresetsEuiMsg.Outfit(outfit));
                Tell(outfitText, !outfitSaved);
                break;
            case VisitorPresetsEuiMsg.Delete delete:
                var deleted = _presets.TryDelete(delete.Id, delete.IsOutfit, Player);
                Tell(Loc.GetString(deleted ? "visitor-presets-deleted" : "visitor-presets-delete-failed"), !deleted);
                break;
            case VisitorPresetsEuiMsg.Spawn spawn:
                Spawn(spawn.Id);
                break;
        }
    }

    private void Spawn(string id)
    {
        if (!_presets.TryGetLook(id, out var look) || Player.AttachedEntity is not { } user)
            return;

        var left = new List<string>();
        if (_visitors.SpawnVisitor(_entities.GetComponent<TransformComponent>(user).Coordinates, _visitors.StationAt(user), _presets.Arrive(look), left) == null)
        {
            Tell(Loc.GetString("visitor-presets-spawn-failed"), true);
            return;
        }

        if (left.Count == 0)
            Tell(Loc.GetString("visitor-presets-spawned"), false);
        else
            Tell(Loc.GetString("visitor-presets-left-out", ("items", string.Join(", ", left))), true);
    }

    private void Tell(string text, bool error)
    {
        SendMessage(new VisitorPresetsEuiMsg.Notice(text, error));
    }

    private void OnPermsChanged(AdminPermsChangedEventArgs args)
    {
        if (args.Player == Player && !_admins.HasAdminFlag(Player, Needed))
            Close();
    }
}

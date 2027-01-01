using Content.Client.Eui;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Eui;
using JetBrains.Annotations;

namespace Content.Client._Citadel.Visitors;

[UsedImplicitly]
public sealed class VisitorPresetsEui : BaseEui
{
    private readonly VisitorPresetsWindow _window = new();

    public VisitorPresetsEui()
    {
        _window.OnOpenLook += id => SendMessage(new VisitorPresetsEuiMsg.OpenLook(id));
        _window.OnSaveLook += look => SendMessage(new VisitorPresetsEuiMsg.Look(look));
        _window.OnSaveOutfit += outfit => SendMessage(new VisitorPresetsEuiMsg.Outfit(outfit));
        _window.OnDelete += (id, outfit) => SendMessage(new VisitorPresetsEuiMsg.Delete(id, outfit));
        _window.OnSpawn += id => SendMessage(new VisitorPresetsEuiMsg.Spawn(id));
        _window.OnClose += OnWindowClosed;
    }

    public override void Opened()
    {
        base.Opened();
        _window.OpenCentered();
    }

    public override void Closed()
    {
        base.Closed();
        _window.OnClose -= OnWindowClosed;
        _window.Close();
        _window.CleanUp();
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is VisitorPresetsEuiState presets)
            _window.UpdateState(presets);
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        switch (msg)
        {
            case VisitorPresetsEuiMsg.Look look:
                _window.ShowLook(look.Preset);
                break;
            case VisitorPresetsEuiMsg.Outfit outfit:
                _window.ShowOutfit(outfit.Preset);
                break;
            case VisitorPresetsEuiMsg.Notice notice:
                _window.ShowNotice(notice.Text, notice.Error);
                break;
        }
    }

    private void OnWindowClosed()
    {
        SendMessage(new CloseEuiMessage());
    }
}

using Robust.Client.UserInterface.Controls;

// The editor is one class, so this part lives in its namespace.
namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    /// <summary>
    /// Leaves only what makes sense for a visitor. Jobs, roles, and saving to a character slot belong to players.
    /// </summary>
    public void SetVisitorMode()
    {
        SaveButton.Visible = false;
        ResetButton.Visible = false;
        WarningLabel.Visible = false;
        SpawnPriorityButton.Parent!.Visible = false;
        ErpPreferenceButton.Parent!.Visible = false;
        TabContainer.SetTabVisible(PreferenceUnavailableButton.Parent!, false);
        TabContainer.SetTabVisible(AntagList.Parent!.Parent!, false);
    }

    /// <summary>
    /// Removes the character from the preview when the window with the editor is gone.
    /// </summary>
    public void EndVisitorMode()
    {
        _speciesWindow?.Close();
        _entManager.DeleteEntity(PreviewDummy);
        PreviewDummy = EntityUid.Invalid;
    }
}

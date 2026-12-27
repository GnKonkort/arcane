using Robust.Shared.GameStates;

namespace Content.Shared._Citadel.ERP;

/// <summary>
/// Pants jumpsuit fly. Open fly uncovers the groin while the uniform stays on.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ErpJumpsuitFlyComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Open;
}

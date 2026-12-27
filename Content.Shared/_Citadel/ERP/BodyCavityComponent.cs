using Content.Goobstation.Maths.FixedPoint;
using Robust.Shared.GameStates;

namespace Content.Shared._Citadel.ERP;

public enum BodyCavityKind : byte
{
    Vagina,
    Anus,
}

/// <summary>
/// Internal fluid vessels. Everyone has an anus. Females and futanari also have a vagina.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class BodyCavityComponent : Component
{
    public const string VaginaSolution = "vagina";
    public const string AnusSolution = "anus";

    [DataField]
    public FixedPoint2 MaxVolume = 100;

    [DataField, AutoNetworkedField]
    public bool HasVagina;

    [DataField, AutoNetworkedField]
    public FixedPoint2 VaginaVolume;

    [DataField, AutoNetworkedField]
    public FixedPoint2 AnusVolume;

    [DataField, AutoNetworkedField]
    public Color VaginaColor = Color.Transparent;

    [DataField, AutoNetworkedField]
    public Color AnusColor = Color.Transparent;

    /// <summary>
    /// Visible leak strength. 0 when the vessel holds less than 10 or the leak is sealed.
    /// </summary>
    [DataField, AutoNetworkedField]
    public float VaginaLeak;

    [DataField, AutoNetworkedField]
    public float AnusLeak;

    [DataField, AutoNetworkedField]
    public string VaginaContents = string.Empty;

    [DataField, AutoNetworkedField]
    public string AnusContents = string.Empty;

    /// <summary>
    /// Who this person last penetrated, and where. Used to deposit ejaculate.
    /// </summary>
    [ViewVariables]
    public EntityUid? LastReceiver;

    [ViewVariables]
    public BodyCavityKind LastCavity;

    [ViewVariables]
    public TimeSpan LastPenetrationAt;

    [ViewVariables]
    public BodyCavityKind LastReceivedCavity;

    [ViewVariables]
    public TimeSpan LastReceivedAt;

    [ViewVariables]
    public TimeSpan NextLeakAt;

    [ViewVariables]
    public TimeSpan NextAbsorbAt;
}

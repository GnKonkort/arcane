using Robust.Shared.Configuration;

namespace Content.Shared._Citadel.CCVars;

[CVarDefs]
public sealed partial class CitadelCCVars
{
    /// <summary>
    /// Maximum distance in tiles between two corridor beacons that can be linked.
    /// </summary>
    public static readonly CVarDef<float> VisitorCorridorLink =
        CVarDef.Create("citadel.visitor_corridor_link", 32f, CVar.SERVERONLY);
}

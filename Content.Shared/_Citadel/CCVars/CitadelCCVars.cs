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

    /// <summary>
    /// Chance that an arriving visitor is a hidden traitor. The game keeps it below three percent.
    /// </summary>
    public static readonly CVarDef<float> VisitorTraitorChance =
        CVarDef.Create("citadel.visitor_traitor_chance", 0.025f, CVar.SERVERONLY);

    /// <summary>
    /// How many hidden and revealed traitors can be among the visitors of one station at once.
    /// </summary>
    public static readonly CVarDef<int> VisitorTraitorLimit =
        CVarDef.Create("citadel.visitor_traitor_limit", 2, CVar.SERVERONLY);

    /// <summary>
    /// Logs NPC gun and inventory actions to the server console and logs/npc-gun-debug.txt.
    /// </summary>
    public static readonly CVarDef<bool> NpcGunDebug =
        CVarDef.Create("citadel.npc_gun_debug", true, CVar.SERVERONLY);

    /// <summary>
    /// Logs client gun pickup attempts, including aghost, to the client console and logs/npc-gun-debug-client.txt.
    /// </summary>
    public static readonly CVarDef<bool> GunPickupDebugClient =
        CVarDef.Create("citadel.gun_pickup_debug_client", true, CVar.CLIENTONLY);
}

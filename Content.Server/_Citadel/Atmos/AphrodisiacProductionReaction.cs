using Content.Server.Atmos;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Reactions;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Reactions;
using JetBrains.Annotations;

namespace Content.Server._Citadel.Atmos;

/// <summary>
/// One part of plasma and one part of frezon become two parts of aphrodisiac. Needs no catalyst and gives no heat.
/// The temperature limit lives in the prototype.
/// </summary>
[UsedImplicitly]
public sealed partial class AphrodisiacProductionReaction : IGasReactionEffect
{
    /// <summary>
    /// The part of the scarcer gas that reacts each tick.
    /// </summary>
    [DataField]
    public float Rate = 0.05f;

    /// <summary>
    /// At least this much reacts, so the last remains do not linger forever.
    /// </summary>
    [DataField]
    public float MinimumMoles = 0.05f;

    public ReactionResult React(GasMixture mixture, IGasMixtureHolder? holder, AtmosphereSystem atmosphereSystem, float heatScale)
    {
        var available = Math.Min(mixture.GetMoles(Gas.Plasma), mixture.GetMoles(Gas.Frezon));
        if (available <= 0f)
            return ReactionResult.NoReaction;

        var used = Math.Min(available, Math.Max(available * Rate, MinimumMoles));
        mixture.AdjustMoles(Gas.Plasma, -used);
        mixture.AdjustMoles(Gas.Frezon, -used);
        mixture.AdjustMoles(Gas.Aphrodisiac, used * 2f);
        return ReactionResult.Reacting;
    }
}

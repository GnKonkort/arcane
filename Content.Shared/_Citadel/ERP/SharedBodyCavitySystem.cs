using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Robust.Shared.Prototypes;

namespace Content.Shared._Citadel.ERP;

/// <summary>
/// Shared access to the vaginal and anal vessels.
/// </summary>
public sealed class SharedBodyCavitySystem : EntitySystem
{
    public const float VisibleLeakVolume = 10f;
    private const float OccupiedLeakScale = 0.2f;

    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;

    public bool HasCavity(EntityUid uid, BodyCavityKind cavity, BodyCavityComponent? comp = null)
    {
        if (!Resolve(uid, ref comp, false))
            return false;

        return cavity != BodyCavityKind.Vagina || comp.HasVagina;
    }

    public bool TryGetSolution(EntityUid uid, BodyCavityKind cavity, out Entity<SolutionComponent>? soln, out Solution? solution, BodyCavityComponent? comp = null)
    {
        soln = null;
        solution = null;
        if (!Resolve(uid, ref comp, false) || !HasCavity(uid, cavity, comp))
            return false;

        var name = cavity == BodyCavityKind.Vagina ? BodyCavityComponent.VaginaSolution : BodyCavityComponent.AnusSolution;
        return _solution.TryGetSolution(uid, name, out soln, out solution);
    }

    public FixedPoint2 GetFreeSpace(EntityUid uid, BodyCavityKind cavity, BodyCavityComponent? comp = null)
    {
        if (!TryGetSolution(uid, cavity, out _, out var solution, comp) || solution == null)
            return FixedPoint2.Zero;

        return solution.AvailableVolume;
    }

    /// <summary>
    /// Adds as much of <paramref name="added"/> as fits. Returns the amount accepted.
    /// </summary>
    public FixedPoint2 TryAdd(EntityUid uid, BodyCavityKind cavity, Solution added, BodyCavityComponent? comp = null)
    {
        if (added.Volume <= FixedPoint2.Zero || !Resolve(uid, ref comp, false))
            return FixedPoint2.Zero;

        if (!TryGetSolution(uid, cavity, out var soln, out _, comp) || soln == null)
            return FixedPoint2.Zero;

        var accepted = _solution.AddSolution(soln.Value, added);
        RefreshDisplay(uid, comp);
        return accepted;
    }

    public void RefreshDisplay(EntityUid uid, BodyCavityComponent? comp = null)
    {
        if (!Resolve(uid, ref comp, false))
            return;

        comp.HasVagina = TryComp<HumanoidAppearanceComponent>(uid, out var humanoid)
                         && humanoid.Sex is Sex.Female or Sex.Futanari;

        ReadVessel(uid, BodyCavityKind.Vagina, comp, out var vaginaVol, out var vaginaColor, out var vaginaText);
        ReadVessel(uid, BodyCavityKind.Anus, comp, out var anusVol, out var anusColor, out var anusText);

        comp.VaginaVolume = vaginaVol;
        comp.AnusVolume = anusVol;
        comp.VaginaColor = vaginaColor;
        comp.AnusColor = anusColor;
        comp.VaginaContents = vaginaText;
        comp.AnusContents = anusText;

        comp.VaginaLeak = VisibleLeak(vaginaVol, comp.MaxVolume, IsSlotOccupied(uid, "groin"));
        comp.AnusLeak = IsAnusSealed(uid) ? 0f : VisibleLeak(anusVol, comp.MaxVolume, IsSlotOccupied(uid, "plug"));
        Dirty(uid, comp);
    }

    public float LeakScale(EntityUid uid, BodyCavityKind cavity)
    {
        if (cavity == BodyCavityKind.Anus && IsAnusSealed(uid))
            return 0f;

        var slot = cavity == BodyCavityKind.Vagina ? "groin" : "plug";
        return IsSlotOccupied(uid, slot) ? OccupiedLeakScale : 1f;
    }

    public bool IsAnusSealed(EntityUid uid)
    {
        return _inventory.TryGetSlotEntity(uid, "plug", out var item)
               && HasComp<CavitySealComponent>(item.Value);
    }

    private bool IsSlotOccupied(EntityUid uid, string slot)
    {
        return _inventory.TryGetSlotEntity(uid, slot, out _);
    }

    private static float VisibleLeak(FixedPoint2 volume, FixedPoint2 max, bool slowed)
    {
        if (volume.Float() < VisibleLeakVolume)
            return 0f;

        var intensity = Math.Clamp(volume.Float() / max.Float(), 0.12f, 1f);
        return slowed ? intensity * 0.55f : intensity;
    }

    public void EnsureVessels(EntityUid uid, BodyCavityComponent? comp = null)
    {
        if (!Resolve(uid, ref comp, false))
            return;

        comp.HasVagina = TryComp<HumanoidAppearanceComponent>(uid, out var humanoid)
                         && humanoid.Sex is Sex.Female or Sex.Futanari;

        _solution.EnsureSolutionEntity((uid, null), BodyCavityComponent.AnusSolution, out _, comp.MaxVolume);
        if (comp.HasVagina)
            _solution.EnsureSolutionEntity((uid, null), BodyCavityComponent.VaginaSolution, out _, comp.MaxVolume);

        RefreshDisplay(uid, comp);
    }

    private void ReadVessel(EntityUid uid, BodyCavityKind cavity, BodyCavityComponent comp, out FixedPoint2 volume, out Color color, out string text)
    {
        volume = FixedPoint2.Zero;
        color = Color.Transparent;
        text = string.Empty;

        if (!TryGetSolution(uid, cavity, out _, out var solution, comp) || solution == null || solution.Volume <= FixedPoint2.Zero)
            return;

        volume = solution.Volume;
        color = solution.GetColor(_prototype);

        var parts = new List<string>();
        foreach (var reagent in solution.Contents)
            parts.Add($"{reagent.Reagent.Prototype}:{reagent.Quantity}");
        text = string.Join(", ", parts);
    }
}

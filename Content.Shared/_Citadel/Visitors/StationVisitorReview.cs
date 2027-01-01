using Robust.Shared.Serialization;

namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// What a visitor says about the station when it leaves.
/// </summary>
[Serializable, NetSerializable]
public sealed class StationVisitorReview(int number, string name, int stars, string text)
{
    public int Number { get; } = number;
    public string Name { get; } = name;
    public int Stars { get; } = stars;
    public string Text { get; } = text;
}

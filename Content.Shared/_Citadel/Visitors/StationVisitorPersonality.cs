namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// One temperament per visitor. It colors comments and ordinary behavior.
/// </summary>
public enum StationVisitorCharacter : byte
{
    Shy,
    Lively,
    Cheerful,
    Aggressive,
    Calm,
    Curious,
}

/// <summary>
/// Extra modifiers layered on top of a visitor's character.
/// </summary>
[Flags]
public enum StationVisitorTrait : byte
{
    None = 0,
    Horny = 1,
    Alcoholic = 2,
    Bookworm = 4,
}

public static class StationVisitorPersonality
{
    public static string Key(StationVisitorCharacter character)
    {
        return character switch
        {
            StationVisitorCharacter.Shy => "shy",
            StationVisitorCharacter.Lively => "lively",
            StationVisitorCharacter.Cheerful => "cheerful",
            StationVisitorCharacter.Aggressive => "aggressive",
            StationVisitorCharacter.Calm => "calm",
            _ => "curious",
        };
    }

    public static bool Has(StationVisitorTrait traits, StationVisitorTrait trait)
    {
        return (traits & trait) != 0;
    }
}

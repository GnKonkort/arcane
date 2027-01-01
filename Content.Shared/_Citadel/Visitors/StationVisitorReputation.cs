namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Personal visitor reputation bounds and the values chosen for this round.
/// Station reputation is the existing 0-100 popularity and only sets the starting personal value.
/// </summary>
public static class StationVisitorReputation
{
    public const int Min = -100;
    public const int Max = 100;
    public const int Hostile = -75;
    public const int Disliked = -20;
    public const int Friend = 40;
    public const int Close = 75;
    public const int AcceptErp = 10;

    public const int Talk = 4;
    public const int Friendly = 1;
    public const int Orgasm = 10;
    public const int GiftMin = 1;
    public const int GiftMax = 12;
    public const int Quest = 12;
    public const int Order = 4;
    public const int Task = 6;
    public const int Heal = 5;
    public const int Inject = 4;
    public const int Poison = -15;
    public const int FirstHit = -6;
    public const int SawAttack = -8;
    public const int SawKill = -25;
    public const int SawHelp = 2;
    public const int Strip = -3;
    public const int Revive = 18;
    public const int Rough = -14;
    public const int NegativeErp = -10;

    public static readonly TimeSpan TalkCooldown = TimeSpan.FromMinutes(3);
    public static readonly TimeSpan FriendlyCooldown = TimeSpan.FromSeconds(25);
    /// <summary>
    /// The same favor within this pause is a part of the previous one.
    /// </summary>
    public static readonly TimeSpan FavorPause = TimeSpan.FromSeconds(30);

    /// <summary>
    /// After this long the same favor is worth its full value again.
    /// </summary>
    public static readonly TimeSpan FavorMemory = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Hits by the same person with shorter gaps are one assault.
    /// </summary>
    public static readonly TimeSpan AssaultGap = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan OrgasmWindow = TimeSpan.FromSeconds(30);

    public static int Clamp(int value)
    {
        return Math.Clamp(value, Min, Max);
    }

    public static int Starting(int stationPopularity)
    {
        if (stationPopularity >= 75)
            return 20;
        if (stationPopularity >= 50)
            return 10;
        return stationPopularity < 15 ? -10 : 0;
    }

    public static int Gift(double price)
    {
        if (price <= 0)
            return GiftMin;

        return Math.Clamp((int) Math.Floor(price / 40d), GiftMin, GiftMax);
    }

    public static int Damage(float amount)
    {
        return -Math.Min(18, (int) Math.Ceiling(amount / 2f));
    }

    /// <summary>
    /// What a favor is worth when it has been done several times in a row.
    /// </summary>
    public static int Favor(int value, int repeats)
    {
        return repeats >= 5 ? 0 : (int) Math.Ceiling(value / (1f + repeats));
    }

    /// <summary>
    /// The end of the locale key for a level of acquaintance.
    /// </summary>
    public static string Rank(int value)
    {
        return value switch
        {
            <= Hostile => "enemy",
            <= Disliked => "disliked",
            >= Close => "close",
            >= Friend => "friend",
            _ => "acquaintance",
        };
    }
}

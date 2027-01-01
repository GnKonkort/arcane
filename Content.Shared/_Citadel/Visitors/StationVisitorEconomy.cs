namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Visitor pay and arrival size from station popularity.
/// </summary>
public static class StationVisitorEconomy
{
    public const int MaxPopularity = 100;
    public const int StartingPopularity = 50;
    public const int AssaultPopularity = 2;
    public const int KillPopularity = 12;
    public const int DeathPopularity = 6;
    public const int HighestLimit = 99;
    public static readonly TimeSpan ForceCallCooldown = TimeSpan.FromMinutes(5);

    public static int BasePay(int popularity)
    {
        if (popularity > 75)
            return 1250;
        if (popularity > 50)
            return 750;
        if (popularity > 25)
            return 500;
        return 250;
    }

    public static int PayMultiplier(StationVisitorNeed need)
    {
        return need switch
        {
            StationVisitorNeed.Medicine => 5,
            StationVisitorNeed.Transport => 3,
            StationVisitorNeed.Production => 2,
            _ => 1,
        };
    }

    public static int ServicePay(int popularity, StationVisitorNeed need)
    {
        return BasePay(popularity) * PayMultiplier(need);
    }

    public static int MaxVisitors(int popularity)
    {
        return Math.Clamp(2 + popularity / 15, 2, 8);
    }

    /// <summary>
    /// What a lodger pays for a while in a room. A cosy room and a good mood are worth more.
    /// </summary>
    public static int Rent(int comfort, int mood)
    {
        return Math.Max(50, 100 + comfort * 4 + mood * 2);
    }

    /// <summary>
    /// What the keeping of one prisoner brings in five minutes. Misery pays less, and a famous station gets more.
    /// </summary>
    public static float PrisonPay(int popularity, int mood)
    {
        return 150f * Math.Clamp(1f + Math.Min(mood, 0) / 60f, 0.2f, 1f) * BasePay(popularity) / BasePay(StartingPopularity);
    }

    public static int ArrivalGroupSize(int popularity)
    {
        return Math.Clamp(1 + popularity / 20, 1, 5);
    }

    /// <summary>
    /// How a review moves the popularity. A famous station gains less, an unknown one loses less, so both ends can be left.
    /// </summary>
    public static int ReviewChange(int stars, int popularity)
    {
        var change = stars switch
        {
            5 => 5,
            4 => 3,
            2 => -3,
            <= 1 => -6,
            _ => 0,
        };
        var room = (change > 0 ? MaxPopularity - popularity : popularity) / 50f;
        return Math.Sign(change) * (int) Math.Ceiling(Math.Abs(change) * Math.Min(1f, room));
    }

    public static int ClampPopularity(int popularity)
    {
        return Math.Clamp(popularity, 0, MaxPopularity);
    }
}

namespace Content.Shared._Citadel.Visitors;

/// <summary>
/// Visitor pay and arrival size from station popularity.
/// </summary>
public static class StationVisitorEconomy
{
    public const int MaxPopularity = 100;
    public const int StartingPopularity = 50;
    public const int SuccessPopularity = 4;
    public const int FailurePopularity = 3;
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

    public static int ArrivalGroupSize(int popularity)
    {
        return Math.Clamp(1 + popularity / 20, 1, 5);
    }

    public static int ClampPopularity(int popularity)
    {
        return Math.Clamp(popularity, 0, MaxPopularity);
    }
}

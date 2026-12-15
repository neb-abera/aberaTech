namespace aberaTech.Fitness.Domain;

/// <summary>
/// Where a VO2max sits among men of the same decade of age: FRIEND's measured
/// treadmill percentiles (Kaminsky, Arena, and Myers 2015, Table 3, "Men from
/// FRIEND"). VDOT is a VO2max read from race times at average running economy,
/// so placing a VDOT here is an approximation.
/// </summary>
public static class FitnessNorms
{
    /// <summary>The percentiles each row gives.</summary>
    public static readonly double[] Percentiles = [5, 10, 25, 50, 75, 90, 95];

    /// <summary>Men, mL/kg/min, by decade starting at the key.</summary>
    private static readonly SortedDictionary<int, double[]> Men = new()
    {
        [20] = [29.0, 32.1, 40.1, 48.0, 55.2, 61.8, 66.3],
        [30] = [27.2, 30.2, 35.9, 42.4, 49.2, 56.5, 59.8],
        [40] = [24.2, 26.8, 31.9, 37.8, 45.0, 52.1, 55.6],
        [50] = [20.9, 22.8, 27.1, 32.6, 39.7, 45.6, 50.7],
        [60] = [17.4, 19.8, 23.7, 28.2, 34.5, 40.3, 43.0],
        [70] = [16.3, 17.1, 20.4, 24.4, 30.4, 36.6, 39.7],
    };

    /// <summary>The decade row for an age, clamped to the table's 20 to 79.</summary>
    public static (int Decade, double[] Values) RowFor(int age)
    {
        var decade = Math.Clamp(age / 10 * 10, 20, 70);
        return (decade, Men[decade]);
    }

    /// <summary>
    /// The percentile of a VO2max among men of that age, interpolated between
    /// the table's columns; null below the 5th or above the 95th.
    /// </summary>
    public static double? PercentileOf(double vo2max, int age)
    {
        var row = RowFor(age).Values;
        if (vo2max < row[0] || vo2max > row[^1]) return null;
        for (var i = 1; i < row.Length; i++)
        {
            if (vo2max <= row[i])
            {
                var t = (vo2max - row[i - 1]) / (row[i] - row[i - 1]);
                return Percentiles[i - 1] + t * (Percentiles[i] - Percentiles[i - 1]);
            }
        }

        return Percentiles[^1];
    }

    /// <summary>"about the 45th percentile", or which end of the table it is past.</summary>
    public static string Describe(double vo2max, int age)
    {
        var row = RowFor(age).Values;
        if (vo2max < row[0]) return "below the 5th percentile";
        if (vo2max > row[^1]) return "above the 95th percentile";
        var p = (int)Math.Round(PercentileOf(vo2max, age)!.Value);
        var suffix = (p % 100) is 11 or 12 or 13 ? "th" : (p % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return $"about the {p}{suffix} percentile";
    }
}

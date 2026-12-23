namespace MES.Application;

public readonly record struct Interval(DateTimeOffset Start, DateTimeOffset End)
{
    public double Seconds => (End - Start).TotalSeconds;

    public static List<Interval> Union(IEnumerable<Interval> items)
    {
        var result = new List<Interval>();
        foreach (var i in items.Where(i => i.End > i.Start).OrderBy(i => i.Start))
        {
            if (result.Count > 0 && i.Start <= result[^1].End)
                result[^1] = new(result[^1].Start, i.End > result[^1].End ? i.End : result[^1].End);
            else result.Add(i);
        }
        return result;
    }

    /// <summary>Seconds of the (already unioned) intervals that fall inside this one.</summary>
    public double Overlap(IEnumerable<Interval> others)
    {
        var self = this;
        return others.Sum(o => Math.Max(0, ((o.End < self.End ? o.End : self.End) - (o.Start > self.Start ? o.Start : self.Start)).TotalSeconds));
    }
}

/// <summary>Raw totals. Totals from several lines or days add up; ratios are computed only at the end.</summary>
public record OeeTotals(double PlannedSeconds, double OperatingSeconds, double IdealSeconds, decimal Total, decimal Good)
{
    public static readonly OeeTotals Zero = new(0, 0, 0, 0, 0);
    public OeeTotals Add(OeeTotals o) => new(PlannedSeconds + o.PlannedSeconds, OperatingSeconds + o.OperatingSeconds, IdealSeconds + o.IdealSeconds, Total + o.Total, Good + o.Good);
    private double AvailabilityRatio => PlannedSeconds <= 0 ? 0 : OperatingSeconds / PlannedSeconds;
    private double PerformanceRatio => OperatingSeconds <= 0 ? 0 : IdealSeconds / OperatingSeconds;
    private double QualityRatio => Total <= 0 ? 0 : (double)(Good / Total);
    private static double Percent(double r) => Math.Round(r * 100, 2);
    public double Availability => Percent(AvailabilityRatio);
    /// <summary>Above 100 means the configured ideal cycle time is too slow.</summary>
    public double Performance => Percent(PerformanceRatio);
    public double Quality => Percent(QualityRatio);
    public double Oee => Percent(AvailabilityRatio * PerformanceRatio * QualityRatio);
}

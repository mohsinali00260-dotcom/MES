using MES.Domain;
namespace MES.Application;

public record AnalyticsFilter(DateOnly From, DateOnly To, Guid? PlantId = null, Guid? DepartmentId = null, Guid? LineId = null, Guid? ShiftId = null);

public record LineKpi(Guid Id, string Code, string Name, decimal Good, decimal Total, decimal Rejected, decimal Scrap, decimal Target,
    double PlannedHours, double DowntimeHours, double Availability, double Performance, double Quality, double Oee, double Achievement);
public record DayKpi(DateOnly Date, decimal Good, decimal Total, double Oee);
public record MachineKpi(Guid Id, string Code, string Name, double Utilization, double Availability, double DowntimeHours);
public record Kpis(decimal TotalProduction, decimal GoodProduction, decimal Target, double Achievement, double Oee, double Availability,
    double Performance, double Quality, double RejectionRate, double DowntimeHours);
public record Dashboard(Kpis Current, Kpis Previous, List<LineKpi> Lines, List<DayKpi> Trend);

public class AnalyticsService(IStore store, ShiftCalendar calendar, AlertOptions options, TimeProvider clock)
{
    private static void Check(AnalyticsFilter f)
    {
        Fail.When(f.To < f.From, "The end date must not be before the start date.");
        Fail.When(f.To.DayNumber - f.From.DayNumber > 366, "Choose a range of one year or less.");
    }

    private async Task<List<ProductionLine>> LinesAsync(AnalyticsFilter f)
    {
        var departments = await store.AllAsync<Department>();
        var allowed = departments.Where(d => (f.PlantId == null || d.PlantId == f.PlantId) && (f.DepartmentId == null || d.Id == f.DepartmentId)).Select(d => d.Id).ToHashSet();
        return (await store.ListAsync(store.Query<ProductionLine>().OrderBy(l => l.Code)))
            .Where(l => l.IsActive && allowed.Contains(l.DepartmentId) && (f.LineId == null || l.Id == f.LineId)).ToList();
    }

    /// <summary>Elapsed part of each shift in the range.</summary>
    private async Task<List<ShiftWindow>> WindowsAsync(ProductionLine line, AnalyticsFilter f)
    {
        var now = clock.GetUtcNow();
        var plant = await calendar.PlantOfLineAsync(line.Id);
        return (await calendar.WindowsAsync(plant, f.From, f.To))
            .Where(w => (f.ShiftId == null || w.Shift.Id == f.ShiftId) && w.Start < now)
            .Select(w => w with { End = w.End < now ? w.End : now }).ToList();
    }

    private record LineData(LineKpi Kpi, OeeTotals Totals, Dictionary<DateOnly, OeeTotals> Days);

    private async Task<LineData> LineAsync(ProductionLine line, AnalyticsFilter f)
    {
        var plant = await calendar.PlantOfLineAsync(line.Id);
        var settings = await store.FirstAsync(store.Query<OeeSettings>().Where(s => s.PlantId == plant.Id)) ?? new OeeSettings();
        var windows = await WindowsAsync(line, f);
        var records = await store.ListAsync(store.Query<ProductionRecord>().Where(r => r.ProductionLineId == line.Id &&
            r.ShiftDate >= f.From && r.ShiftDate <= f.To && (f.ShiftId == null || r.ShiftId == f.ShiftId)));
        var orderIds = records.Select(r => r.OrderId).Distinct().ToList();
        var orders = (await store.ListAsync(store.Query<ProductionOrder>().Where(o => orderIds.Contains(o.Id)))).ToDictionary(o => o.Id, o => o.ProductId);
        var cycles = (await store.AllAsync<Product>()).ToDictionary(p => p.Id, p => (double)p.IdealCycleSeconds);

        var now = clock.GetUtcNow();
        var rangeStart = windows.Count > 0 ? windows.Min(w => w.Start) : now;
        var downtime = await store.ListAsync(store.Query<DowntimeRecord>().Where(d => d.ProductionLineId == line.Id && (d.EndedAt == null || d.EndedAt > rangeStart)));
        var planned = (await store.AllAsync<DowntimeReason>()).Where(r => r.IsPlanned).Select(r => r.Id).ToHashSet();
        var all = Interval.Union(downtime.Select(d => new Interval(d.StartedAt, d.EndedAt ?? now)));
        var plannedStops = Interval.Union(downtime.Where(d => d.ReasonId is { } r && planned.Contains(r)).Select(d => new Interval(d.StartedAt, d.EndedAt ?? now)));

        var days = new Dictionary<DateOnly, OeeTotals>();
        double downtimeSeconds = 0;
        foreach (var w in windows)
        {
            var window = new Interval(w.Start, w.End);
            var full = (w.Shift.EndTime - w.Shift.StartTime).TotalSeconds;
            if (full == 0) full = 86400;
            var workShare = settings.ExcludeBreaks ? Math.Min(1, w.Shift.PlannedMinutes * 60 / full) : 1;
            var total = window.Seconds * workShare;
            var allStops = window.Overlap(all);
            var plannedStop = window.Overlap(plannedStops);
            var plannedTime = Math.Max(0, total - (settings.ExcludePlannedDowntime ? plannedStop : 0));
            var lost = settings.ExcludePlannedDowntime ? allStops - plannedStop : allStops;
            downtimeSeconds += allStops;
            var day = new OeeTotals(plannedTime, Math.Max(0, plannedTime - lost), 0, 0, 0);
            days[w.Date] = days.GetValueOrDefault(w.Date, OeeTotals.Zero).Add(day);
        }
        foreach (var r in records)
        {
            var qty = r.GoodQuantity + r.RejectedQuantity + r.ScrapQuantity;
            var output = new OeeTotals(0, 0, cycles[orders[r.OrderId]] * (double)qty, qty, r.GoodQuantity);
            days[r.ShiftDate] = days.GetValueOrDefault(r.ShiftDate, OeeTotals.Zero).Add(output);
        }

        var t = days.Values.Aggregate(OeeTotals.Zero, (a, b) => a.Add(b));
        var good = records.Sum(r => r.GoodQuantity);
        var target = Math.Round(line.HourlyTarget * (decimal)(t.PlannedSeconds / 3600), 0);
        var kpi = new LineKpi(line.Id, line.Code, line.Name, good, t.Total, records.Sum(r => r.RejectedQuantity), records.Sum(r => r.ScrapQuantity), target,
            Math.Round(t.PlannedSeconds / 3600, 2), Math.Round(downtimeSeconds / 3600, 2), t.Availability, t.Performance, t.Quality, t.Oee,
            target == 0 ? 0 : Math.Round((double)(good / target) * 100, 1));
        return new(kpi, t, days);
    }

    private async Task<(Kpis Kpis, List<LineData> Lines)> SummaryAsync(AnalyticsFilter f)
    {
        var lines = new List<LineData>();
        foreach (var line in await LinesAsync(f)) lines.Add(await LineAsync(line, f));
        var t = lines.Aggregate(OeeTotals.Zero, (a, l) => a.Add(l.Totals));
        var target = lines.Sum(l => l.Kpi.Target);
        var targetedGood = lines.Where(l => l.Kpi.Target > 0).Sum(l => l.Kpi.Good);
        return (new Kpis(t.Total, t.Good, target, target == 0 ? 0 : Math.Round((double)(targetedGood / target) * 100, 1), t.Oee, t.Availability, t.Performance,
            t.Quality, t.Total == 0 ? 0 : Math.Round((double)(lines.Sum(l => l.Kpi.Rejected) / t.Total) * 100, 2),
            Math.Round(lines.Sum(l => l.Kpi.DowntimeHours), 2)), lines);
    }

    public async Task<Dashboard> DashboardAsync(AnalyticsFilter f)
    {
        Check(f);
        var (current, lines) = await SummaryAsync(f);
        var length = f.To.DayNumber - f.From.DayNumber + 1;
        var (previous, _) = await SummaryAsync(f with { From = f.From.AddDays(-length), To = f.From.AddDays(-1) });
        var trend = lines.SelectMany(l => l.Days).GroupBy(d => d.Key).OrderBy(g => g.Key).Select(g =>
        {
            var t = g.Aggregate(OeeTotals.Zero, (a, x) => a.Add(x.Value));
            return new DayKpi(g.Key, t.Good, t.Total, t.Oee);
        }).ToList();
        return new(current, previous, lines.Select(l => l.Kpi).ToList(), trend);
    }

    public async Task<List<LineKpi>> LineKpisAsync(AnalyticsFilter f) { Check(f); return (await SummaryAsync(f)).Lines.Select(l => l.Kpi).ToList(); }

    /// <summary>Utilization = time reported Running / planned time. Availability = 1 - machine downtime / planned time.</summary>
    public async Task<List<MachineKpi>> MachinesAsync(AnalyticsFilter f)
    {
        Check(f);
        var result = new List<MachineKpi>();
        var now = clock.GetUtcNow();
        foreach (var line in await LinesAsync(f))
        {
            var windows = await WindowsAsync(line, f);
            if (windows.Count == 0) continue;
            var start = windows.Min(w => w.Start); var end = windows.Max(w => w.End);
            var plannedSeconds = windows.Sum(w => new Interval(w.Start, w.End).Seconds);
            foreach (var m in await store.ListAsync(store.Query<Machine>().Where(m => m.ProductionLineId == line.Id && m.IsActive).OrderBy(m => m.Code)))
            {
                var since = start.AddDays(-1);
                var events = await store.ListAsync(store.Query<MachineEvent>().Where(e => e.MachineId == m.Id && e.Timestamp >= since && e.Timestamp < end).OrderBy(e => e.Timestamp));
                var running = events.Select((e, i) =>
                {
                    var until = i + 1 < events.Count ? events[i + 1].Timestamp : now;
                    // A silent gateway must not count as running; a manual status holds until changed.
                    var limit = e.Timestamp.AddMinutes(options.OfflineAfterMinutes);
                    if (e.Source != "manual" && until > limit) until = limit;
                    return (e.Status, Span: new Interval(e.Timestamp, until));
                }).Where(x => x.Status == MachineStatus.Running).Select(x => x.Span);
                var run = Interval.Union(running);
                var down = Interval.Union((await store.ListAsync(store.Query<DowntimeRecord>().Where(d => d.MachineId == m.Id && (d.EndedAt == null || d.EndedAt > start))))
                    .Select(d => new Interval(d.StartedAt, d.EndedAt ?? now)));
                var runSeconds = windows.Sum(w => new Interval(w.Start, w.End).Overlap(run));
                var downSeconds = windows.Sum(w => new Interval(w.Start, w.End).Overlap(down));
                result.Add(new(m.Id, m.Code, m.Name, Math.Round(runSeconds / plannedSeconds * 100, 1),
                    Math.Round((1 - downSeconds / plannedSeconds) * 100, 1), Math.Round(downSeconds / 3600, 2)));
            }
        }
        return result;
    }
}

public class OeeSettingsInput : IInput<OeeSettings>
{
    public Guid PlantId { get; set; }
    public bool ExcludePlannedDowntime { get; set; } = true;
    public bool ExcludeBreaks { get; set; } = true;
    public async Task ApplyAsync(OeeSettings e, IStore s)
    {
        await s.GetAsync<Plant>(PlantId);
        e.PlantId = PlantId; e.ExcludePlannedDowntime = ExcludePlannedDowntime; e.ExcludeBreaks = ExcludeBreaks;
    }
}

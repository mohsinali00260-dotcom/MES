using MES.Domain;
namespace MES.Application;

public class ReportService(IStore store, AnalyticsService analytics, MaintenanceService maintenance)
{
    public static readonly string[] Names = ["production", "shift", "operator", "machine", "downtime", "downtime-reasons", "quality", "rejection", "oee", "material", "maintenance", "audit"];

    private static Report Make(string title, string[] columns, IEnumerable<object?[]> rows) => new(title, columns, rows.ToList());

    public async Task<Report> BuildAsync(string name, AnalyticsFilter f)
    {
        Fail.When(f.To < f.From || f.To.DayNumber - f.From.DayNumber > 366, "Choose a valid range of one year or less.");
        var from = new DateTimeOffset(f.From.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var to = new DateTimeOffset(f.To.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var period = $"{f.From:yyyy-MM-dd} to {f.To:yyyy-MM-dd}";

        async Task<Dictionary<Guid, T>> Map<T>() where T : Entity => (await store.AllAsync<T>()).ToDictionary(x => x.Id);
        Task<List<ProductionRecord>> Records() => store.ListAsync(store.Query<ProductionRecord>().Where(r =>
            r.ShiftDate >= f.From && r.ShiftDate <= f.To && (f.LineId == null || r.ProductionLineId == f.LineId) && (f.ShiftId == null || r.ShiftId == f.ShiftId)));

        switch (name)
        {
            case "production":
            {
                var records = await Records(); var orders = await Map<ProductionOrder>(); var lines = await Map<ProductionLine>(); var products = await Map<Product>();
                return Make($"Production summary {period}", ["Order", "Product", "Line", "Status", "Planned", "Good", "Rejected", "Scrap"],
                    records.GroupBy(r => r.OrderId).Select(g =>
                    {
                        var o = orders[g.Key];
                        return new object?[] { o.OrderNumber, products[o.ProductId].Code, lines[o.ProductionLineId].Code, o.Status.ToString(), o.PlannedQuantity,
                            g.Sum(r => r.GoodQuantity), g.Sum(r => r.RejectedQuantity), g.Sum(r => r.ScrapQuantity) };
                    }).OrderBy(r => (string)r[0]!));
            }
            case "shift":
            {
                var records = await Records(); var lines = await Map<ProductionLine>(); var shifts = await Map<Shift>();
                return Make($"Shift production {period}", ["Date", "Shift", "Line", "Good", "Rejected", "Scrap"],
                    records.GroupBy(r => (r.ShiftDate, r.ShiftId, r.ProductionLineId)).OrderBy(g => g.Key.ShiftDate).Select(g => new object?[]
                    { g.Key.ShiftDate, shifts[g.Key.ShiftId].Name, lines[g.Key.ProductionLineId].Code, g.Sum(r => r.GoodQuantity), g.Sum(r => r.RejectedQuantity), g.Sum(r => r.ScrapQuantity) }));
            }
            case "operator":
            {
                var records = (await Records()).Where(r => !r.IsAutomatic);
                return Make($"Operator production {period}", ["Entered by", "Entries", "Good", "Rejected", "Scrap"],
                    records.GroupBy(r => r.CreatedBy).OrderBy(g => g.Key).Select(g => new object?[]
                    { g.Key, g.Count(), g.Sum(r => r.GoodQuantity), g.Sum(r => r.RejectedQuantity), g.Sum(r => r.ScrapQuantity) }));
            }
            case "machine":
                return Make($"Machine performance {period}", ["Machine", "Name", "Utilization %", "Availability %", "Downtime h"],
                    (await analytics.MachinesAsync(f)).Select(m => new object?[] { m.Code, m.Name, m.Utilization, m.Availability, m.DowntimeHours }));
            case "oee":
                return Make($"OEE {period}", ["Line", "Name", "Availability %", "Performance %", "Quality %", "OEE %", "Planned h", "Downtime h"],
                    (await analytics.LineKpisAsync(f)).Select(l => new object?[] { l.Code, l.Name, l.Availability, l.Performance, l.Quality, l.Oee, l.PlannedHours, l.DowntimeHours }));
            case "downtime":
            case "downtime-reasons":
            {
                var rows = await store.ListAsync(store.Query<DowntimeRecord>().Where(d => d.StartedAt >= from && d.StartedAt < to && (f.LineId == null || d.ProductionLineId == f.LineId)).OrderBy(d => d.StartedAt));
                var lines = await Map<ProductionLine>(); var machines = await Map<Machine>(); var reasons = await Map<DowntimeReason>();
                double Minutes(DowntimeRecord d) => d.EndedAt is { } e ? Math.Round((e - d.StartedAt).TotalMinutes, 1) : 0;
                string Reason(Guid? id) => id is { } g ? reasons[g].Name : "Not classified";
                if (name == "downtime-reasons")
                    return Make($"Frequent downtime reasons {period} (closed entries)", ["Reason", "Occurrences", "Minutes"],
                        rows.Where(d => d.EndedAt != null).GroupBy(d => Reason(d.ReasonId)).Select(g => new object?[] { g.Key, g.Count(), Math.Round(g.Sum(Minutes), 1) })
                            .OrderByDescending(r => (double)r[2]!));
                return Make($"Downtime {period}", ["Line", "Machine", "Reason", "Start", "End", "Minutes", "Responsibility", "Description"], rows.Select(d => new object?[]
                { lines[d.ProductionLineId].Code, d.MachineId is { } m ? machines[m].Code : "", Reason(d.ReasonId), d.StartedAt, d.EndedAt, Minutes(d), d.Responsibility, d.Description }));
            }
            case "quality":
            {
                var rows = await store.ListAsync(store.Query<Inspection>().Where(i => i.CreatedAt >= from && i.CreatedAt < to).OrderBy(i => i.CreatedAt));
                var templates = await Map<InspectionTemplate>(); var orders = await Map<ProductionOrder>();
                return Make($"Quality inspections {period}", ["Number", "When", "Template", "Type", "Order", "Lot", "Result", "Approval", "Inspector"], rows.Select(i => new object?[]
                { i.Number, i.CreatedAt, templates[i.TemplateId].Name, i.Type.ToString(), i.OrderId is { } o ? orders[o].OrderNumber : "", i.LotNumber, i.Outcome.ToString(), i.Approval.ToString(), i.CreatedBy }));
            }
            case "rejection":
            {
                var records = await Records(); var lines = await Map<ProductionLine>();
                return Make($"Rejection and scrap {period}", ["Line", "Total", "Rejected", "Scrap", "Rejection %"], records.GroupBy(r => r.ProductionLineId).Select(g =>
                {
                    var rejected = g.Sum(r => r.RejectedQuantity); var scrap = g.Sum(r => r.ScrapQuantity); var total = g.Sum(r => r.GoodQuantity) + rejected + scrap;
                    return new object?[] { lines[g.Key].Code, total, rejected, scrap, total == 0 ? 0m : Math.Round(rejected / total * 100, 2) };
                }));
            }
            case "material":
            {
                var rows = await store.ListAsync(store.Query<MaterialTransaction>().Where(t => t.CreatedAt >= from && t.CreatedAt < to &&
                    (t.Type == TransactionType.Consumption || t.Type == TransactionType.Waste)));
                var materials = await Map<Material>(); var orders = await Map<ProductionOrder>();
                return Make($"Material consumption {period}", ["Order", "Material", "Consumed", "Wasted"], rows.GroupBy(t => (t.OrderId, t.MaterialId)).Select(g => new object?[]
                { g.Key.OrderId is { } o ? orders[o].OrderNumber : "Maintenance", materials[g.Key.MaterialId].Code,
                  g.Where(t => t.Type == TransactionType.Consumption).Sum(t => t.Quantity), g.Where(t => t.Type == TransactionType.Waste).Sum(t => t.Quantity) }));
            }
            case "maintenance":
            {
                var rows = await store.ListAsync(store.Query<MaintenanceOrder>().Where(o => o.ReportedAt >= from && o.ReportedAt < to).OrderBy(o => o.ReportedAt));
                var machines = await Map<Machine>();
                var reliability = (await maintenance.ReliabilityAsync(from, to)).ToDictionary(r => r.Id);
                return Make($"Maintenance history {period}", ["Number", "Machine", "Type", "Status", "Reported", "Completed", "Description", "Machine MTBF h", "Machine MTTR h"], rows.Select(o => new object?[]
                { o.Number, machines[o.MachineId].Code, o.Type.ToString(), o.Status.ToString(), o.ReportedAt, o.CompletedAt, o.Description, reliability[o.MachineId].MtbfHours, reliability[o.MachineId].MttrHours }));
            }
            case "audit":
            {
                var rows = await store.ListAsync(store.Query<AuditLog>().Where(a => a.CreatedAt >= from && a.CreatedAt < to).OrderByDescending(a => a.CreatedAt).Take(10000));
                return Make($"Audit {period} (latest 10000)", ["When", "User", "Action", "Record", "Id", "Old", "New"],
                    rows.Select(a => new object?[] { a.CreatedAt, a.CreatedBy, a.Action, a.EntityType, a.EntityId.ToString(), a.OldValues, a.NewValues }));
            }
            default: throw Fail.NotFound("Report");
        }
    }
}

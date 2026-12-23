using System.IO.Compression;
using MES.Application;
using MES.Domain;

public static class Phase6Tests
{
    public static Task Srs_oee_example()
    {
        // Availability 90 %, performance 95 %, quality 98 %  ->  83.79 %
        var t = new OeeTotals(1000, 900, 855, 1000, 980);
        Assert.Equal(90d, t.Availability); Assert.Equal(95d, t.Performance); Assert.Equal(98d, t.Quality); Assert.Equal(83.79, t.Oee);
        return Task.CompletedTask;
    }

    public static async Task Line_oee_from_shift_downtime_and_output()
    {
        var w = await World.CreateAsync();                       // 23 Dec 2026 is a Wednesday, shift 08:00-16:00, 30 min break
        var order = await Phase2Tests.Released(w);
        w.Clock.Now = w.Clock.Now.AddHours(8);                   // 16:00
        var lunch = new DowntimeReason { Code = "CO", Name = "Changeover", IsPlanned = true };
        w.Store.Add(lunch);
        var day = w.Clock.Now.AddHours(-8);
        w.Store.Add(new DowntimeRecord { ProductionLineId = w.Line.Id, ReasonId = lunch.Id, StartedAt = day.AddHours(1), EndedAt = day.AddHours(1.5) });
        w.Store.Add(new DowntimeRecord { ProductionLineId = w.Line.Id, StartedAt = day.AddHours(2), EndedAt = day.AddHours(3) });
        w.Store.Add(new DowntimeRecord { ProductionLineId = w.Line.Id, MachineId = w.Machine.Id, StartedAt = day.AddHours(2.5), EndedAt = day.AddHours(3) }); // overlaps
        await w.Store.SaveAsync();
        var entry = Phase2Tests.Entry(w, order, 700, 20);
        entry.StartedAt = day; entry.EndedAt = day.AddHours(7);
        await Phase2Tests.Service(w).RecordAsync(entry);
        var analytics = new AnalyticsService(w.Store, new ShiftCalendar(w.Store), new AlertOptions(), w.Clock);
        var date = DateOnly.FromDateTime(day.UtcDateTime);
        var line = (await analytics.LineKpisAsync(new(date, date))).Single();
        Assert.Equal(7d, line.PlannedHours);                     // 7.5 h less 0.5 h planned stop
        Assert.Equal(1.5, line.DowntimeHours);
        Assert.Equal(85.71, line.Availability);                  // 6 of 7 h
        Assert.Equal(100d, line.Performance);                    // 720 x 30 s = 6 h
        Assert.Equal(97.22, line.Quality);

        var reports = new ReportService(w.Store, analytics, new MaintenanceService(w.Store, w.Audit,
            new NotificationService(w.Store, w.Clock, new AlertOptions(), new NoRealtime()), w.Clock));
        foreach (var name in ReportService.Names)
        {
            var report = await reports.BuildAsync(name, new(date, date));
            using var zip = new ZipArchive(new MemoryStream(Export.Xlsx(report)));
            System.Xml.Linq.XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            Assert.True(Export.Pdf(report).Length > 200);
        }
        var sample = await reports.BuildAsync("production", new(date, date));
        var dir = Environment.GetEnvironmentVariable("MES_SAMPLE_DIR");
        if (dir is not null) { File.WriteAllBytes($"{dir}/r.xlsx", Export.Xlsx(sample)); File.WriteAllBytes($"{dir}/r.pdf", Export.Pdf(sample)); }
    }
}

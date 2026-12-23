using MES.Application;
using MES.Domain;

public static class Phase4Tests
{
    private static QualityService Quality(World w) =>
        new(w.Store, w.Audit, new NotificationService(w.Store, w.Clock, new AlertOptions(), new NoRealtime()), w.Clock, w.User);

    public static async Task Failed_inspection_needs_defect_and_closes_through_capa()
    {
        var w = await World.CreateAsync();
        var order = await Phase2Tests.Released(w);
        var template = new InspectionTemplate { Code = "T", Name = "Length", Type = InspectionType.InProcess };
        var length = new InspectionParameter { TemplateId = template.Id, Name = "Length", Minimum = 49, Maximum = 51 };
        var user = new User { Email = "q@x.com", FullName = "Q" };
        w.Store.Add(template); w.Store.Add(length); w.Store.Add(user); await w.Store.SaveAsync();
        var s = Quality(w);
        var input = new InspectionInput { TemplateId = template.Id, OrderId = order.Id, Results = [new(length.Id, 51.8m)] };
        await Assert.Fails(() => s.InspectAsync(input), 400);
        input.Defects = [new() { Code = "LEN", Description = "Too long" }];
        var inspection = await s.InspectAsync(input);
        Assert.Equal(InspectionOutcome.Fail, inspection.Outcome);
        await Assert.Fails(() => s.DecideAsync(inspection.Id, true), 409); // own inspection
        var ncr = await s.RaiseNcrAsync(inspection.Id);
        await Assert.Fails(() => s.CloseAsync(ncr.Id), 400);
        var action = await s.AssignAsync(ncr.Id, new() { Title = "Adjust die", AssigneeId = user.Id, DueDate = new(2027, 1, 1) });
        await s.CompleteActionAsync(action.Id, new() { Notes = "done" });
        Assert.Equal(NcrStatus.Closed, (await s.CloseAsync(ncr.Id)).Status);
    }

    public static async Task Downtime_is_automatic_and_cannot_overlap()
    {
        var w = await World.CreateAsync();
        var downtime = new DowntimeService(w.Store, w.Audit, w.Clock);
        var m = Phase3Tests.Service(w, downtime);
        async Task Send(int ago, MachineStatus s) => await m.IngestAsync(new() { MachineCode = "MCH-001", Status = s, EventTimestamp = w.Clock.Now.AddMinutes(-ago) });
        await Send(60, MachineStatus.Running);
        await Send(50, MachineStatus.Stopped);
        await Send(30, MachineStatus.Running);
        var d = w.Store.Query<DowntimeRecord>().Single();
        Assert.Equal(TimeSpan.FromMinutes(20), d.EndedAt!.Value - d.StartedAt);
        var manual = new DowntimeInput { ProductionLineId = w.Line.Id, MachineId = w.Machine.Id, StartedAt = w.Clock.Now.AddMinutes(-40), EndedAt = w.Clock.Now.AddMinutes(-35) };
        await Assert.Fails(() => downtime.SaveAsync(null, manual), 400);
        manual.StartedAt = w.Clock.Now; manual.EndedAt = w.Clock.Now.AddMinutes(-1);
        await Assert.Fails(() => downtime.SaveAsync(null, manual), 400);
    }
}

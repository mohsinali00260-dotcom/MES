using MES.Application;
using MES.Domain;

public static class Phase3Tests
{
    public static MonitoringService Service(World w, params IStatusChangeHandler[] handlers)
    {
        var options = new AlertOptions();
        return new(w.Store, new ShiftCalendar(w.Store), Phase2Tests.Service(w), new NotificationService(w.Store, w.Clock, options, new NoRealtime()),
            new NoRealtime(), options, w.Clock, handlers);
    }
    private static MachineEventInput Event(World w, int minute, long good, MachineStatus status = MachineStatus.Running) =>
        new() { MachineCode = "mch-001", Status = status, EventTimestamp = w.Clock.Now.AddMinutes(minute - 30), GoodCount = good, RejectedCount = 0, Temperature = 75 };

    public static async Task Counters_record_output_once_and_survive_reset_and_disorder()
    {
        var w = await World.CreateAsync();
        w.Clock.Now = w.Clock.Now.AddHours(2);
        var order = await Phase2Tests.Released(w);
        await Phase2Tests.Service(w).TransitionAsync(order.Id, "start");
        var m = Service(w);
        (await m.StateAsync(w.Machine.Id)).CountsLineOutput = true;
        await m.IngestAsync(Event(w, 1, 1000));                 // baseline
        await m.IngestAsync(Event(w, 2, 1050));
        Assert.True((await m.IngestAsync(Event(w, 2, 1050))).Duplicate);
        await m.IngestAsync(Event(w, 4, 1100));
        await m.IngestAsync(Event(w, 3, 1070));                 // late arrival: already included
        await m.IngestAsync(Event(w, 5, 8));                    // counter restarted
        Assert.Equal(108m, order.GoodQuantity);
        Assert.Equal(MachineStatus.Running, w.Machine.Status);
        Assert.Equal(LineStatus.Running, w.Line.Status);
    }

    public static async Task Future_timestamps_are_rejected()
    {
        var w = await World.CreateAsync();
        await Assert.Fails(() => Service(w).IngestAsync(Event(w, 60, 1)), 400);
    }

    public static async Task Thresholds_alert_once_and_silence_goes_offline()
    {
        var w = await World.CreateAsync();
        w.Store.Add(new User { Email = "m@x.com", FullName = "M", Role = Role.MaintenanceEngineer });
        w.Store.Add(new MachineThreshold { MachineId = w.Machine.Id, Parameter = "temperature", Maximum = 70 });
        await w.Store.SaveAsync();
        var m = Service(w);
        await m.IngestAsync(Event(w, 1, 1));
        await m.IngestAsync(Event(w, 2, 2));
        Assert.Equal(1, w.Store.Query<Notification>().Count());
        w.Clock.Now = w.Clock.Now.AddMinutes(10);
        await m.SweepAsync();
        Assert.Equal(MachineStatus.Offline, w.Machine.Status);
    }
}

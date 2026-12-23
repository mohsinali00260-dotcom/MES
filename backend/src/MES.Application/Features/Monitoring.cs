using System.ComponentModel.DataAnnotations;
using MES.Domain;
namespace MES.Application;

/// <summary>Machine event payload, matching SRS section 9.</summary>
public class MachineEventInput
{
    /// <summary>Unique per event. When omitted it is derived from machine and timestamp.</summary>
    [MaxLength(100)] public string? EventId { get; set; }
    [Required] public string MachineCode { get; set; } = "";
    [Required] public MachineStatus? Status { get; set; }
    public DateTimeOffset EventTimestamp { get; set; }
    public decimal? Temperature { get; set; }
    public decimal? Pressure { get; set; }
    public decimal? Speed { get; set; }
    public Dictionary<string, decimal>? Parameters { get; set; }
    public long? TotalCount { get; set; }
    public long? GoodCount { get; set; }
    public long? RejectedCount { get; set; }
    [MaxLength(50)] public string? FaultCode { get; set; }
}

public record IngestResult(bool Duplicate, string Status);

public record StatusChange(Machine Machine, MachineStatus From, MachineStatus To, DateTimeOffset At, string? FaultCode);
/// <summary>Lets other modules react to machine status changes (for example, automatic downtime).</summary>
public interface IStatusChangeHandler { Task HandleAsync(StatusChange change); }

public class MonitoringService(IStore store, ShiftCalendar calendar, ProductionService production, NotificationService alerts,
    IRealtime realtime, AlertOptions options, TimeProvider clock, IEnumerable<IStatusChangeHandler> handlers)
{
    public async Task<MachineState> StateAsync(Guid machineId)
    {
        var state = await store.FirstAsync(store.Query<MachineState>().Where(s => s.MachineId == machineId));
        if (state is not null) return state;
        await store.GetAsync<Machine>(machineId);
        state = new MachineState { MachineId = machineId };
        store.Add(state);
        await store.SaveAsync();
        return state;
    }

    private static long Delta(long? previous, long? current) =>
        previous is null || current is null ? 0 : current >= previous ? current.Value - previous.Value : current.Value; // smaller = counter reset

    /// <summary>The event, live state, output record and downtime are committed together, so a retry is safe.</summary>
    public Task<IngestResult> IngestAsync(MachineEventInput e, string source = "gateway") => store.AtomicAsync(() => ProcessAsync(e, source));

    private async Task<IngestResult> ProcessAsync(MachineEventInput e, string source)
    {
        Validation.Validate(e);
        var now = clock.GetUtcNow();
        var at = e.EventTimestamp.ToUniversalTime();
        Fail.When(at > now.AddMinutes(5), "Event timestamp is in the future.");
        Fail.When(at < now.AddDays(-options.MaxEventAgeDays), "Event timestamp is too old.");
        Fail.When(e.TotalCount < 0 || e.GoodCount < 0 || e.RejectedCount < 0, "Counters cannot be negative.");
        var code = e.MachineCode.Trim().ToUpperInvariant();
        var machine = await store.FirstAsync(store.Query<Machine>().Where(m => m.Code == code && m.IsActive))
                      ?? throw Fail.NotFound($"Machine {code}");
        var eventId = e.EventId ?? $"{code}:{at.UtcTicks}";
        if (await store.AnyAsync(store.Query<MachineEvent>().Where(x => x.EventId == eventId)))
            return new(true, machine.Status.ToString());

        var state = await StateAsync(machine.Id);
        var status = e.Status!.Value;
        store.Add(new MachineEvent
        {
            EventId = eventId, MachineId = machine.Id, Timestamp = at, Status = status, TotalCount = e.TotalCount,
            GoodCount = e.GoodCount, RejectedCount = e.RejectedCount, FaultCode = e.FaultCode, Source = source
        });

        var readings = new Dictionary<string, decimal>(e.Parameters ?? [], StringComparer.OrdinalIgnoreCase);
        if (e.Temperature is { } t) readings["temperature"] = t;
        if (e.Pressure is { } p) readings["pressure"] = p;
        if (e.Speed is { } sp) readings["speed"] = sp;
        Fail.When(readings.Count > 50 || readings.Keys.Any(k => k.Length > 50), "Too many or too long parameters.");
        foreach (var (name, value) in readings)
            store.Add(new MachineTelemetry { MachineId = machine.Id, Timestamp = at, Parameter = name.ToLowerInvariant(), Value = value });

        // Events buffered offline can arrive out of order; only newer ones change the live state.
        var newer = state.LastEventAt is null || at > state.LastEventAt;
        var previous = machine.Status;
        long good = 0, rejected = 0;
        state.LastSeenAt = now;
        if (newer)
        {
            if (previous == MachineStatus.Running && state.LastEventAt is { } last)
                state.OperatingSeconds += (long)Math.Min((at - last).TotalSeconds, options.OfflineAfterMinutes * 60);
            good = Delta(state.LastGoodCount, e.GoodCount);
            rejected = Delta(state.LastRejectedCount, e.RejectedCount);
            state.LastGoodCount = e.GoodCount ?? state.LastGoodCount;
            state.LastRejectedCount = e.RejectedCount ?? state.LastRejectedCount;
            state.LastTotalCount = e.TotalCount ?? state.LastTotalCount;
            state.LastEventAt = at;
            state.FaultCode = e.FaultCode;
            machine.Status = status;
        }
        await store.SaveAsync();

        if (newer)
        {
            if (state.CountsLineOutput && good + rejected > 0) await CountAsync(machine, eventId, at, good, rejected);
            await RefreshLineAsync(machine.ProductionLineId);
            if (previous != status)
            {
                foreach (var h in handlers) await h.HandleAsync(new(machine, previous, status, at, e.FaultCode));
                if (status == MachineStatus.Stopped && e.FaultCode is not null)
                    await alerts.RaiseAsync("breakdown", Severity.Critical, $"{machine.Code} stopped", $"{machine.Name} stopped with fault {e.FaultCode}.",
                        machine.Id, Role.MaintenanceEngineer, Role.ProductionSupervisor);
            }
            await CheckThresholdsAsync(machine, readings);
            await realtime.PublishAsync("machine", new
            {
                machine.Id, machine.Code, Status = machine.Status.ToString(), Readings = readings,
                e.TotalCount, e.GoodCount, e.RejectedCount, Timestamp = at
            });
        }
        return new(false, machine.Status.ToString());
    }

    /// <summary>Turns counter increases into a production record for the running order.</summary>
    private async Task CountAsync(Machine machine, string eventId, DateTimeOffset at, long good, long rejected)
    {
        if (machine.ProductionLineId is not { } lineId) return;
        var order = await store.FirstAsync(store.Query<ProductionOrder>().Where(o => o.ProductionLineId == lineId && o.Status == OrderStatus.InProgress));
        var window = await calendar.CurrentAsync(lineId, at);
        if (order is null || window is null)
        {
            await alerts.RaiseAsync("uncounted", Severity.Warning, $"Uncounted output on {machine.Code}",
                $"{good} good and {rejected} rejected units arrived with no running order or shift.", machine.Id, Role.ProductionSupervisor);
            return;
        }
        var clientId = new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(eventId)).AsSpan(0, 16));
        await production.RecordAsync(new()
        {
            ClientId = clientId, OrderId = order.Id, ShiftId = window.Shift.Id, MachineId = machine.Id,
            GoodQuantity = good, RejectedQuantity = rejected, StartedAt = at, EndedAt = at
        }, automatic: true);
    }

    private async Task CheckThresholdsAsync(Machine machine, Dictionary<string, decimal> readings)
    {
        if (readings.Count == 0) return;
        foreach (var t in await store.ListAsync(store.Query<MachineThreshold>().Where(x => x.MachineId == machine.Id)))
        {
            if (!readings.TryGetValue(t.Parameter, out var v) || !(v < t.Minimum || v > t.Maximum)) continue;
            await alerts.RaiseAsync($"threshold:{t.Parameter}", Severity.Warning, $"{machine.Code} {t.Parameter} out of range",
                $"{t.Parameter} is {v} (allowed {t.Minimum} to {t.Maximum}).", machine.Id, Role.MaintenanceEngineer, Role.ProductionSupervisor);
        }
    }

    public async Task RefreshLineAsync(Guid? lineId)
    {
        if (lineId is not { } id) return;
        var line = await store.GetAsync<ProductionLine>(id);
        var states = (await store.ListAsync(store.Query<Machine>().Where(m => m.ProductionLineId == id && m.IsActive))).Select(m => m.Status).ToHashSet();
        var status = states.Contains(MachineStatus.Stopped) ? LineStatus.Stopped
            : states.Contains(MachineStatus.Maintenance) ? LineStatus.Maintenance
            : states.Contains(MachineStatus.Running) ? LineStatus.Running
            : states.Contains(MachineStatus.Idle) ? LineStatus.Idle : LineStatus.Offline;
        if (line.Status == status) return;
        line.Status = status;
        await store.SaveAsync();
        await realtime.PublishAsync("line", new { line.Id, line.Code, Status = status.ToString() });
    }

    /// <summary>Marks silent machines offline and raises target deviation alerts. Run periodically.</summary>
    public async Task SweepAsync()
    {
        var now = clock.GetUtcNow();
        var cutoff = now.AddMinutes(-options.OfflineAfterMinutes);
        var stale = await store.ListAsync(store.Query<MachineState>().Where(s => s.LastSeenAt != null && s.LastSeenAt < cutoff));
        foreach (var state in stale)
        {
            var machine = await store.GetAsync<Machine>(state.MachineId);
            if (machine.Status is MachineStatus.Offline or MachineStatus.Maintenance) continue;
            machine.Status = MachineStatus.Offline;
            await store.SaveAsync();
            await RefreshLineAsync(machine.ProductionLineId);
            await realtime.PublishAsync("machine", new { machine.Id, machine.Code, Status = "Offline" });
            await alerts.RaiseAsync("offline", Severity.Warning, $"{machine.Code} is offline", "No data has been received.", machine.Id, Role.MaintenanceEngineer);
        }
        foreach (var o in await store.ListAsync(store.Query<ProductionOrder>().Where(o => o.Status == OrderStatus.InProgress)))
        {
            var duration = (o.PlannedEnd - o.PlannedStart).TotalSeconds;
            var elapsed = Math.Clamp((now - o.PlannedStart).TotalSeconds / duration, 0, 1);
            var expected = o.PlannedQuantity * (decimal)elapsed;
            if (expected > 0 && o.GoodQuantity < expected * (1 - options.TargetDeviationPercent / 100))
                await alerts.RaiseAsync("target", Severity.Warning, $"{o.OrderNumber} is behind target",
                    $"Produced {o.GoodQuantity:0.##}, expected about {expected:0}.", o.Id, Role.ProductionSupervisor, Role.ProductionManager);
        }
    }

    public async Task<List<LineBoard>> BoardAsync()
    {
        var now = clock.GetUtcNow();
        var lines = await store.ListAsync(store.Query<ProductionLine>().Where(l => l.IsActive).OrderBy(l => l.Code));
        var result = new List<LineBoard>();
        foreach (var l in lines)
        {
            var order = await store.FirstAsync(store.Query<ProductionOrder>().Where(o => o.ProductionLineId == l.Id &&
                (o.Status == OrderStatus.InProgress || o.Status == OrderStatus.Paused)).OrderByDescending(o => o.ActualStart));
            var window = await calendar.CurrentAsync(l.Id, now);
            var machines = await store.ListAsync(store.Query<Machine>().Where(m => m.ProductionLineId == l.Id && m.IsActive).OrderBy(m => m.Code));
            var machineIds = machines.Select(m => m.Id).ToList();
            var unread = await store.CountAsync(store.Query<Notification>().Where(n => n.SubjectId != null &&
                n.CreatedAt > now.AddHours(-8) && (n.SubjectId == l.Id || machineIds.Contains(n.SubjectId.Value))));
            result.Add(new(l.Id, l.Code, l.Name, l.Status.ToString(), order?.OrderNumber, order?.Status.ToString(), order?.PlannedQuantity ?? 0,
                order?.GoodQuantity ?? 0, order?.RejectedQuantity ?? 0, order?.AchievementPercent ?? 0, window?.Shift.Name, unread,
                machines.Select(m => new MachineBoard(m.Id, m.Code, m.Name, m.Status.ToString())).ToList()));
        }
        return result;
    }
}

public record MachineBoard(Guid Id, string Code, string Name, string Status);
public record LineBoard(Guid Id, string Code, string Name, string Status, string? Order, string? OrderStatus, decimal Planned, decimal Good,
    decimal Rejected, decimal Achievement, string? Shift, int Alerts, List<MachineBoard> Machines);

public class ThresholdInput : IInput<MachineThreshold>
{
    public Guid MachineId { get; set; }
    [Required, MaxLength(50)] public string Parameter { get; set; } = "";
    public decimal? Minimum { get; set; }
    public decimal? Maximum { get; set; }
    public async Task ApplyAsync(MachineThreshold e, IStore s)
    {
        await s.GetAsync<Machine>(MachineId);
        Fail.When(Minimum is null && Maximum is null, "Set a minimum, a maximum or both.");
        Fail.When(Minimum > Maximum, "Minimum cannot exceed maximum.");
        e.MachineId = MachineId; e.Parameter = Parameter.Trim().ToLowerInvariant(); e.Minimum = Minimum; e.Maximum = Maximum;
    }
}

using System.ComponentModel.DataAnnotations;
using MES.Domain;
namespace MES.Application;

public class ReasonInput : MasterInput, IInput<DowntimeReason>
{
    public DowntimeCategory Category { get; set; }
    public bool IsPlanned { get; set; }
    public Task ApplyAsync(DowntimeReason e, IStore s) { Base(e); e.Category = Category; e.IsPlanned = IsPlanned; return Task.CompletedTask; }
}
public class DowntimeInput
{
    public Guid? ClientId { get; set; }
    public Guid ProductionLineId { get; set; }
    public Guid? MachineId { get; set; }
    public Guid? ReasonId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    [MaxLength(1000)] public string? Description { get; set; }
    [MaxLength(100)] public string? Responsibility { get; set; }
}

public class DowntimeService(IStore store, Audit audit, TimeProvider clock) : IStatusChangeHandler
{
    public async Task<DowntimeRecord> SaveAsync(Guid? id, DowntimeInput r)
    {
        Validation.Validate(r);
        if (id is null && r.ClientId is { } cid)
        {
            var same = await store.FirstAsync(store.Query<DowntimeRecord>().Where(x => x.ClientId == cid));
            if (same is not null) return same;
        }
        var d = id is null ? new DowntimeRecord { ClientId = r.ClientId ?? Guid.NewGuid() } : await store.GetAsync<DowntimeRecord>(id.Value);
        await store.GetAsync<ProductionLine>(r.ProductionLineId);
        if (r.MachineId is { } m)
            Fail.When((await store.GetAsync<Machine>(m)).ProductionLineId != r.ProductionLineId, "The machine is not on that line.");
        if (r.ReasonId is { } reason) await store.GetAsync<DowntimeReason>(reason);
        var start = r.StartedAt.ToUniversalTime();
        var end = r.EndedAt?.ToUniversalTime();
        var now = clock.GetUtcNow();
        Fail.When(start == default || start > now.AddMinutes(5), "A valid start time is required.");
        Fail.When(end <= start, "End time must be after start time.");
        Fail.When(end > now.AddMinutes(5), "End time cannot be in the future.");

        // Overlapping entries for the same machine (or the same line-wide stop) would double count.
        var others = await store.ListAsync(store.Query<DowntimeRecord>().Where(x =>
            x.ProductionLineId == r.ProductionLineId && x.MachineId == r.MachineId && x.Id != d.Id && (x.EndedAt == null || x.EndedAt > start)));
        Fail.When(others.Any(x => end == null || x.StartedAt < end), "This overlaps another downtime entry.");

        var before = Audit.Snapshot(d);
        d.ProductionLineId = r.ProductionLineId; d.MachineId = r.MachineId; d.ReasonId = r.ReasonId;
        d.StartedAt = start; d.EndedAt = end; d.Description = r.Description; d.Responsibility = r.Responsibility;
        if (id is null) { store.Add(d); audit.Created(d); } else audit.Updated(d, before);
        await store.SaveAsync();
        return d;
    }

    public async Task<DowntimeRecord> CloseAsync(Guid id)
    {
        var d = await store.GetAsync<DowntimeRecord>(id);
        if (d.EndedAt is not null) throw Fail.Conflict("Downtime is already closed.");
        var before = Audit.Snapshot(d);
        var now = clock.GetUtcNow();
        d.EndedAt = now > d.StartedAt ? now : d.StartedAt.AddSeconds(1);
        audit.Updated(d, before, "Close");
        await store.SaveAsync();
        return d;
    }

    /// <summary>Opens downtime when a running machine stops and closes it when it runs again (FR-08.01).</summary>
    public async Task HandleAsync(StatusChange c)
    {
        if (c.Machine.ProductionLineId is not { } lineId) return;
        var open = await store.FirstAsync(store.Query<DowntimeRecord>().Where(d => d.MachineId == c.Machine.Id && d.EndedAt == null));
        if (c.To == MachineStatus.Running)
        {
            if (open is { IsAutomatic: true } && c.At > open.StartedAt) { open.EndedAt = c.At; await store.SaveAsync(); }
        }
        else if (open is null && c.From == MachineStatus.Running && c.To is MachineStatus.Stopped or MachineStatus.Maintenance)
        {
            store.Add(new DowntimeRecord
            {
                ProductionLineId = lineId, MachineId = c.Machine.Id, StartedAt = c.At, IsAutomatic = true,
                Description = c.FaultCode is null ? $"Machine {c.To}" : $"Fault {c.FaultCode}"
            });
            await store.SaveAsync();
        }
    }
}

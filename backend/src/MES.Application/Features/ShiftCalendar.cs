using MES.Domain;
namespace MES.Application;

/// <summary>A concrete occurrence of a shift.</summary>
public record ShiftWindow(Shift Shift, DateOnly Date, DateTimeOffset Start, DateTimeOffset End)
{
    public bool Contains(DateTimeOffset t) => t >= Start && t < End;
}

/// <summary>Turns shift definitions and the working calendar into real time windows in the plant's time zone.</summary>
public class ShiftCalendar(IStore store)
{
    public async Task<Plant> PlantOfLineAsync(Guid lineId)
    {
        var line = await store.GetAsync<ProductionLine>(lineId);
        var department = await store.GetAsync<Department>(line.DepartmentId);
        return await store.GetAsync<Plant>(department.PlantId);
    }

    public static DateTimeOffset ToUtc(DateOnly date, TimeOnly time, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local)) local = local.AddHours(1); // skipped by daylight saving
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    public async Task<List<ShiftWindow>> WindowsAsync(Plant plant, DateOnly from, DateOnly to)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(plant.TimeZoneId);
        var shifts = await store.ListAsync(store.Query<Shift>().Where(s => s.PlantId == plant.Id && s.IsActive));
        var exceptions = (await store.ListAsync(store.Query<CalendarException>()
            .Where(c => c.PlantId == plant.Id && c.Date >= from && c.Date <= to))).ToDictionary(c => c.Date, c => c.IsWorkingDay);
        var result = new List<ShiftWindow>();
        for (var date = from; date <= to; date = date.AddDays(1))
            foreach (var shift in shifts)
            {
                var day = date.DayOfWeek.ToString()[..3];
                var working = exceptions.TryGetValue(date, out var w) ? w : shift.WorkingDays.Contains(day, StringComparison.OrdinalIgnoreCase);
                if (!working) continue;
                var endDate = shift.EndTime <= shift.StartTime ? date.AddDays(1) : date;
                result.Add(new(shift, date, ToUtc(date, shift.StartTime, zone), ToUtc(endDate, shift.EndTime, zone)));
            }
        return result.OrderBy(x => x.Start).ToList();
    }

    public async Task<ShiftWindow?> CurrentAsync(Guid lineId, DateTimeOffset at)
    {
        var plant = await PlantOfLineAsync(lineId);
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, TimeZoneInfo.FindSystemTimeZoneById(plant.TimeZoneId)).DateTime);
        return (await WindowsAsync(plant, date.AddDays(-1), date)).LastOrDefault(w => w.Contains(at));
    }

    /// <summary>The date a shift occurrence started, even if it is recorded after it ended or after midnight.</summary>
    public async Task<DateOnly> ShiftDateAsync(Guid lineId, Shift shift, DateTimeOffset at)
    {
        var plant = await PlantOfLineAsync(lineId);
        var local = TimeZoneInfo.ConvertTime(at, TimeZoneInfo.FindSystemTimeZoneById(plant.TimeZoneId)).DateTime;
        var date = DateOnly.FromDateTime(local);
        var overnight = shift.EndTime <= shift.StartTime;
        return overnight && TimeOnly.FromDateTime(local) < shift.StartTime ? date.AddDays(-1) : date;
    }
}

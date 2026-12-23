using MES.Domain;
namespace MES.Application;

public interface IRealtime { Task PublishAsync(string type, object payload); }
public class NoRealtime : IRealtime { public Task PublishAsync(string type, object payload) => Task.CompletedTask; }

public class AlertOptions
{
    public int RepeatSuppressionMinutes { get; set; } = 30;
    public int OfflineAfterMinutes { get; set; } = 5;
    public int CriticalDowntimeMinutes { get; set; } = 30;
    public decimal TargetDeviationPercent { get; set; } = 10;
    public int MaxEventAgeDays { get; set; } = 7;
}

public class NotificationService(IStore store, TimeProvider clock, AlertOptions options, IRealtime realtime)
{
    /// <summary>Stores an alert for every active user in the given roles, unless the same one was just raised.</summary>
    public async Task RaiseAsync(string type, Severity severity, string title, string message, Guid? subject, params Role[] roles)
    {
        var since = clock.GetUtcNow().AddMinutes(-options.RepeatSuppressionMinutes);
        if (await store.AnyAsync(store.Query<Notification>().Where(n => n.Type == type && n.SubjectId == subject && n.CreatedAt > since))) return;
        var n = new Notification { Type = type, Severity = severity, Title = title, Message = message, SubjectId = subject };
        store.Add(n);
        var users = await store.ListAsync(store.Query<User>().Where(u => u.IsActive));
        foreach (var u in users.Where(u => u.Role == Role.SuperAdmin || roles.Contains(u.Role)))
            store.Add(new NotificationRecipient { NotificationId = n.Id, UserId = u.Id });
        await store.SaveAsync();
        await realtime.PublishAsync("notification", new { n.Id, n.Type } /* recipients fetch details */);
    }
}

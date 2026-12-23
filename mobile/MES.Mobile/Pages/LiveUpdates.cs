using Microsoft.AspNetCore.SignalR.Client;
using MES.Client;
namespace MES.Mobile.Pages;

/// <summary>Reloads a list when the server pushes machine, line or alert changes.</summary>
public sealed class LiveUpdates : IAsyncDisposable
{
    private readonly HubConnection _hub;
    public LiveUpdates(ApiClient api, Func<Task> onChange)
    {
        _hub = new HubConnectionBuilder()
            .WithUrl($"{api.BaseUrl!.TrimEnd('/')}/hubs/mes", o => o.AccessTokenProvider = () => Task.FromResult(api.Session?.Token))
            .WithAutomaticReconnect().Build();
        var pending = false;
        async Task Changed()
        {
            if (pending) return;
            pending = true;
            await Task.Delay(1000);
            pending = false;
            await MainThread.InvokeOnMainThreadAsync(onChange);
        }
        foreach (var name in new[] { "machine", "line", "notification" }) _hub.On<object>(name, _ => Changed());
    }
    public async Task StartAsync()
    {
        try { await _hub.StartAsync(); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException) { /* pull to refresh still works */ }
    }
    public ValueTask DisposeAsync() => _hub.DisposeAsync();
}

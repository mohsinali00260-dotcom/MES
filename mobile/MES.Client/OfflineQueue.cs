using System.Text.Json;
using System.Text.Json.Nodes;
namespace MES.Client;

public record Pending(string Path, string Body, Guid UserId);

/// <summary>
/// Holds operator entries while the server is unreachable. Each entry carries a clientId, so
/// resending one the server already accepted does not count it twice.
/// </summary>
public class OfflineQueue(ApiClient api, string file)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    public List<string> Rejected { get; } = [];
    private List<Pending> Read() => File.Exists(file) ? JsonSerializer.Deserialize<List<Pending>>(File.ReadAllText(file)) ?? [] : [];
    private void Write(List<Pending> items)
    {
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(items));
        File.Move(file + ".tmp", file, true);
    }
    public int Count => Read().Count;

    /// <returns>True when sent now; false when saved for later.</returns>
    public async Task<bool> PostAsync(string path, JsonObject body)
    {
        body["clientId"] ??= Guid.NewGuid().ToString();
        try { await api.PostAsync(path, body.DeepClone()); return true; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            await _gate.WaitAsync();
            try { var items = Read(); items.Add(new(path, body.ToJsonString(), api.Session!.UserId)); Write(items); }
            finally { _gate.Release(); }
            return false;
        }
    }

    /// <summary>Sends queued entries of the signed-in user in order.</summary>
    public async Task<int> FlushAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var items = Read();
            var sent = 0;
            foreach (var item in items.Where(i => i.UserId == api.Session?.UserId).ToList())
            {
                try { await api.PostAsync(item.Path, JsonNode.Parse(item.Body)); sent++; }
                catch (ApiException e) when ((int)e.Status is >= 400 and < 500 and not (401 or 408 or 429))
                {
                    Rejected.Add($"{item.Path}: {e.Message}"); // resending would never succeed
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or ApiException) { break; }
                items.Remove(item);
                Write(items);
            }
            return sent;
        }
        finally { _gate.Release(); }
    }
}

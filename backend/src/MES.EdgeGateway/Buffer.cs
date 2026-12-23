using System.Text;
namespace MES.EdgeGateway;

/// <summary>Store-and-forward: every event is written to disk before it is sent (NFR-04).</summary>
public class EventBuffer
{
    private readonly string _pending, _rejected;
    private long _sequence;
    public EventBuffer(string folder)
    {
        _pending = Directory.CreateDirectory(Path.Combine(folder, "pending")).FullName;
        _rejected = Directory.CreateDirectory(Path.Combine(folder, "rejected")).FullName;
    }

    public void Add(string json)
    {
        var name = $"{DateTime.UtcNow.Ticks:D19}-{Interlocked.Increment(ref _sequence):D9}";
        var temp = Path.Combine(_pending, name + ".tmp");
        File.WriteAllText(temp, json);
        File.Move(temp, Path.Combine(_pending, name + ".json"));
    }

    public async Task ForwardAsync(HttpClient http, CancellationToken stop)
    {
        var delay = 1;
        while (!stop.IsCancellationRequested)
        {
            var next = Directory.EnumerateFiles(_pending, "*.json").Order().FirstOrDefault();
            if (next is null) { await Task.Delay(500, stop); continue; }
            try
            {
                using var body = new StringContent(await File.ReadAllTextAsync(next, stop), Encoding.UTF8, "application/json");
                using var response = await http.PostAsync("api/v1/machine-events", body, stop);
                var code = (int)response.StatusCode;
                if (response.IsSuccessStatusCode) { File.Delete(next); delay = 1; continue; }
                if (code is 400 or 404 or 413 or 415)
                {
                    Console.Error.WriteLine($"Rejected ({code}): {await response.Content.ReadAsStringAsync(stop)}");
                    File.Move(next, Path.Combine(_rejected, Path.GetFileName(next)), true);
                    continue;
                }
                Console.Error.WriteLine($"Server answered {code}; retrying in {delay}s");
            }
            catch (HttpRequestException e) { Console.Error.WriteLine($"Server unreachable ({e.Message}); retrying in {delay}s"); }
            catch (TaskCanceledException) when (!stop.IsCancellationRequested) { Console.Error.WriteLine("Request timed out"); }
            await Task.Delay(TimeSpan.FromSeconds(delay), stop);
            delay = Math.Min(delay * 2, 60);
        }
    }
}

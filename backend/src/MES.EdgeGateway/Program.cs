using System.Text.Json;
using System.Text.Json.Nodes;
using MES.EdgeGateway;

static string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
var url = Env("MES_URL") ?? "https://localhost:5001";
var key = Env("MES_API_KEY") ?? throw new InvalidOperationException("Set MES_API_KEY.");
var mode = Env("SOURCE") ?? "simulate";

var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };

var buffer = new EventBuffer(Env("BUFFER_DIR") ?? "gateway-buffer");
using var http = new HttpClient { BaseAddress = new Uri(url.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(15) };
http.DefaultRequestHeaders.Add("X-Api-Key", key);
var forward = buffer.ForwardAsync(http, stop.Token);

void Accept(string payload)
{
    // Stamp events now so that delayed delivery keeps the real time.
    try
    {
        if (JsonNode.Parse(payload) is not JsonObject o) throw new JsonException("not an object");
        o["eventTimestamp"] ??= DateTimeOffset.UtcNow;
        buffer.Add(o.ToJsonString());
    }
    catch (JsonException e) { Console.Error.WriteLine($"Ignored invalid payload: {e.Message}"); }
}

try
{
    switch (mode)
    {
        case "stdin": // one JSON event per line, e.g. piped from a PLC or OPC UA bridge
            while (await Console.In.ReadLineAsync(stop.Token) is { } line) if (line.Length > 0) Accept(line);
            await Task.Delay(Timeout.Infinite, stop.Token);
            break;
        case "mqtt":
            var mqtt = new MqttSubscriber(Env("MQTT_HOST") ?? "localhost", int.Parse(Env("MQTT_PORT") ?? "1883"), Env("MQTT_TLS") == "true",
                Env("MQTT_CLIENT_ID") ?? "mes-gateway", Env("MQTT_TOPIC") ?? "factory/+/events", Env("MQTT_USER"), Env("MQTT_PASSWORD"));
            while (!stop.IsCancellationRequested)
            {
                try { await mqtt.RunAsync(Accept, stop.Token); }
                catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or OperationCanceledException && !stop.IsCancellationRequested)
                {
                    Console.Error.WriteLine($"MQTT connection lost: {e.Message}");
                    await Task.Delay(5000, stop.Token);
                }
            }
            break;
        default: // simulator for demos and load checks
            var counts = (Env("MACHINES") ?? "MCH-001").Split(',').ToDictionary(c => c, _ => 0);
            while (!stop.IsCancellationRequested)
            {
                foreach (var code in counts.Keys.ToList())
                {
                    counts[code] += Random.Shared.Next(1, 5);
                    Accept(JsonSerializer.Serialize(new
                    {
                        machineCode = code, status = Random.Shared.Next(20) == 0 ? "Stopped" : "Running",
                        temperature = Math.Round(70 + Random.Shared.NextDouble() * 10, 1), speed = 120, goodCount = counts[code], rejectedCount = 0
                    }));
                }
                await Task.Delay(TimeSpan.FromSeconds(int.Parse(Env("INTERVAL_SECONDS") ?? "10")), stop.Token);
            }
            break;
    }
    await forward;
}
catch (OperationCanceledException) when (stop.IsCancellationRequested) { Console.WriteLine("Stopped. Unsent events stay in the buffer."); }

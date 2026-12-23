using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
namespace MES.Client;

public class ApiException(HttpStatusCode status, string message) : Exception(message) { public HttpStatusCode Status { get; } = status; }

public record Session(string Token, DateTimeOffset Expires, Guid UserId, string FullName, string Role, List<string> Permissions);

public class ApiClient(HttpClient http)
{
    public Session? Session { get; set; }
    public string? BaseUrl { get; set; }
    public event Action? SessionExpired;
    public bool Can(string permission) => Session?.Permissions.Contains(permission) == true;

    private async Task<JsonNode?> SendAsync(HttpMethod method, string path, JsonNode? body)
    {
        var root = (BaseUrl ?? throw new InvalidOperationException("Server address is not set.")).TrimEnd('/');
        using var request = new HttpRequestMessage(method, $"{root}/api/v1{path}");
        if (body is not null) request.Content = JsonContent.Create(body);
        if (Session is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Session.Token);
        using var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            if (response.StatusCode == HttpStatusCode.Unauthorized && Session is not null) { Session = null; SessionExpired?.Invoke(); }
            string? message = null;
            try { message = JsonNode.Parse(text)?["title"]?.GetValue<string>(); } catch (System.Text.Json.JsonException) { }
            throw new ApiException(response.StatusCode, message ?? $"Request failed ({(int)response.StatusCode}).");
        }
        return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
    }

    public Task<JsonNode?> GetAsync(string path) => SendAsync(HttpMethod.Get, path, null);
    public Task<JsonNode?> PostAsync(string path, JsonNode? body = null) => SendAsync(HttpMethod.Post, path, body);
    public Task<JsonNode?> PutAsync(string path, JsonNode body) => SendAsync(HttpMethod.Put, path, body);

    /// <summary>Returns the rows of either a paged result or a plain array.</summary>
    public async Task<List<JsonObject>> ListAsync(string path)
    {
        var node = await GetAsync(path);
        var array = node as JsonArray ?? node?["items"] as JsonArray;
        return array?.OfType<JsonObject>().ToList() ?? [];
    }

    public async Task LoginAsync(string email, string password)
    {
        Session = null;
        var node = await PostAsync("/auth/login", new JsonObject { ["email"] = email, ["password"] = password });
        Session = System.Text.Json.JsonSerializer.Deserialize<Session>(node!.ToJsonString(), System.Text.Json.JsonSerializerOptions.Web);
    }

    public async Task LogoutAsync()
    {
        try { await PostAsync("/auth/logout"); }
        catch (Exception e) when (e is ApiException or HttpRequestException) { }
        finally { Session = null; }
    }
}

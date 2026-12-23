using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using MES.Client;

const string email = "admin@example.com", password = "Integration-Passw0rd";
if (args is ["serve", ..]) // for manual UI testing only
{
    var server = await TestHost.StartAsync("http://localhost:5001", email, password);
    await server.WaitForShutdownAsync();
    return 0;
}

await using var app = await TestHost.StartAsync("http://127.0.0.1:0", email, password);
var url = app.Urls.First();
var api = new ApiClient(new HttpClient()) { BaseUrl = url };
var raw = new HttpClient { BaseAddress = new Uri(url) };
var checks = 0;
void Check(bool ok, string what) { if (!ok) throw new Exception("FAILED: " + what); checks++; }
async Task<HttpStatusCode> Status(Func<Task> call) { try { await call(); return HttpStatusCode.OK; } catch (ApiException e) { return e.Status; } }

Check((await raw.GetAsync("/api/v1/plants")).StatusCode == HttpStatusCode.Unauthorized, "anonymous is rejected");
await api.LoginAsync(email, password);

async Task<string> Add(string path, object body) => (await api.PostAsync(path, System.Text.Json.JsonSerializer.SerializeToNode(body)))!["id"]!.GetValue<string>();
var unit = await Add("/units", new { code = "PCS", name = "Pieces" });
var plant = await Add("/plants", new { code = "P1", name = "Main plant", timeZoneId = "UTC" });
var dept = await Add("/departments", new { code = "D1", name = "Assembly", plantId = plant });
var line = await Add("/production-lines", new { code = "LINE-01", name = "Line 1", departmentId = dept, hourlyTarget = 100 });
var type = await Add("/machine-types", new { code = "PRESS", name = "Press" });
var machine = await Add("/machines", new { code = "MCH-001", name = "Press 1", machineTypeId = type, productionLineId = line });
var product = await Add("/products", new { code = "WIDGET", name = "Widget", unitId = unit, idealCycleSeconds = 30 });
var shift = await Add("/shifts", new { code = "ALL", name = "Round the clock", plantId = plant, startTime = "00:00:00", endTime = "00:00:00", breakMinutes = 0, workingDays = "Mon,Tue,Wed,Thu,Fri,Sat,Sun" });
var order = await Add("/production-orders", new { orderNumber = "PO-100", productId = product, productionLineId = line, shiftId = shift, plannedQuantity = 500,
    plannedStart = DateTimeOffset.UtcNow.AddHours(-1), plannedEnd = DateTimeOffset.UtcNow.AddHours(7) });
foreach (var action in new[] { "plan", "release", "start" }) await api.PostAsync($"/production-orders/{order}/{action}");

var search = await api.ListAsync("/production-orders?search=po-1&sort=orderNumber&pageSize=5");
Check(search.Count == 1, "search, sort and paging");
Check(await Status(() => Add("/units", new { code = "PCS", name = "Again" })) == HttpStatusCode.Conflict, "duplicate code");
Check(await Status(() => api.PostAsync("/units", new JsonObject())) == HttpStatusCode.BadRequest, "validation");

var entry = new JsonObject { ["orderId"] = order, ["shiftId"] = shift, ["goodQuantity"] = 40, ["rejectedQuantity"] = 2, ["scrapQuantity"] = 0, ["clientId"] = Guid.NewGuid().ToString() };
await api.PostAsync("/production-records", entry.DeepClone());
await api.PostAsync("/production-records", entry.DeepClone());
Check((await api.GetAsync($"/production-orders/{order}"))!["goodQuantity"]!.GetValue<decimal>() == 40, "idempotent entry");

// Machine integration with an API key.
var evt = new { machineCode = "MCH-001", status = "Running", temperature = 75.5, speed = 120, goodCount = 100, rejectedCount = 1, eventTimestamp = DateTimeOffset.UtcNow };
Check((await raw.PostAsJsonAsync("/api/v1/machine-events", evt)).StatusCode == HttpStatusCode.Unauthorized, "gateway needs a key");
raw.DefaultRequestHeaders.Add("X-Api-Key", TestHost.ApiKey);
Check((await raw.PostAsJsonAsync("/api/v1/machine-events", evt)).IsSuccessStatusCode, "gateway event accepted");
Check((await api.ListAsync("/monitoring/lines"))[0]["status"]!.GetValue<string>() == "Running", "line shows running");

// Every screen the mobile app offers must load.
foreach (var spec in ScreenRegistry.For(api))
{
    var vm = new ListViewModel(api, spec);
    Check(await vm.LoadAsync(), $"mobile screen {spec.Title}: {vm.Error}");
}
var dashboard = new DashboardViewModel(api);
Check(await dashboard.LoadAsync(7) && dashboard.Tiles.Count == 7, "mobile dashboard " + dashboard.Error);

var template = await Add("/inspection-templates", new { code = "LEN", name = "Length", type = "InProcess", sampleSize = 1 });
await Add("/inspection-parameters", new { templateId = template, name = "Length", minimum = 49, maximum = 51 });
var inspection = new InspectionViewModel(api) { OrderId = order, DefectCode = "LEN", DefectDescription = "Too long" };
await inspection.ChooseAsync((await api.ListAsync("/inspection-templates"))[0]);
inspection.Checks[0].Entry = "51.8";
Check(await inspection.SubmitAsync(), "mobile inspection " + inspection.Error);
var form = new FormViewModel(api, ScreenRegistry.For(api).First(s => s.Title == "Downtime").CreateFields!);
form.Values["productionLineId"] = line;
await api.PostAsync("/downtime", form.Body());
Check((await api.ListAsync("/downtime")).Count == 1, "mobile downtime form");

// Offline queue keeps the entry and sends it once.
var file = Path.Combine(Path.GetTempPath(), $"mes-{Guid.NewGuid():N}.json");
var queue = new OfflineQueue(api, file);
var real = api.BaseUrl;
api.BaseUrl = "http://127.0.0.1:1";
var queued = (JsonObject)entry.DeepClone(); queued.Remove("clientId");
Check(!await queue.PostAsync("/production-records", queued) && queue.Count == 1, "queued while offline");
api.BaseUrl = real;
Check(await queue.FlushAsync() == 1 && queue.Count == 0, "flushed when online");
File.Delete(file);

foreach (var name in MES.Application.ReportService.Names)
    foreach (var format in new[] { "json", "xlsx", "pdf" })
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{url}/api/v1/reports/{name}?format={format}");
        request.Headers.Authorization = new("Bearer", api.Session!.Token);
        Check((await raw.SendAsync(request)).IsSuccessStatusCode, $"report {name}.{format}");
    }
foreach (var path in new[] { "/users", "/users/roles", "/audit-logs", "/login-activity", "/staff", "/machine-event-history?sort=timestamp&desc=true", $"/machines/{machine}/status",
    $"/machines/{machine}/telemetry", "/notifications", "/inventory/stock", "/inventory/wip", "/inventory/finished-goods", "/maintenance/orders", "/maintenance/reliability", "/analytics/oee", $"/production-orders/{order}/history" })
    Check(await Status(() => api.GetAsync(path)) == HttpStatusCode.OK, "GET " + path);

// Permissions and session revocation.
await Add("/users", new { email = "op@example.com", fullName = "Operator", role = "MachineOperator", password = "Operator-Passw0rd" });
var op = new ApiClient(new HttpClient()) { BaseUrl = url };
await op.LoginAsync("op@example.com", "Operator-Passw0rd");
Check(await Status(() => op.GetAsync("/users")) == HttpStatusCode.Forbidden, "operator cannot manage users");
Check(await Status(() => op.GetAsync("/reports/audit")) == HttpStatusCode.Forbidden, "operator cannot read audit");
var token = op.Session!;
await op.LogoutAsync();
op.Session = token;
Check(await Status(() => op.GetAsync("/plants")) == HttpStatusCode.Unauthorized, "token is dead after logout");

Console.WriteLine($"{checks} integration checks passed");
await app.StopAsync();
return 0;

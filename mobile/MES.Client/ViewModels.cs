using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
namespace MES.Client;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value; Raise(name); return true;
    }
}

public abstract class BusyViewModel : Observable
{
    private bool _busy; private string _error = "";
    public bool IsBusy { get => _busy; private set => Set(ref _busy, value); }
    public string Error { get => _error; protected set => Set(ref _error, value); }

    public async Task<bool> RunAsync(Func<Task> work)
    {
        if (IsBusy) return false;
        IsBusy = true; Error = "";
        try { await work(); return true; }
        catch (ApiException e) { Error = e.Message; }
        catch (HttpRequestException) { Error = "Cannot reach the server. Check the network and server address."; }
        catch (TaskCanceledException) { Error = "The server took too long to respond."; }
        catch (Exception e) when (e is FormatException or InvalidOperationException or System.Text.Json.JsonException) { Error = e.Message; }
        finally { IsBusy = false; }
        return false;
    }
}

public record RowItem(JsonObject Data, string Heading, string Detail);

public class ListViewModel(ApiClient api, ScreenSpec spec) : BusyViewModel
{
    public ScreenSpec Spec => spec;
    public ObservableCollection<RowItem> Rows { get; } = [];
    public bool CanCreate => spec.CreateFields is not null && api.Can(spec.CreatePermission ?? spec.Permission);
    public Task<bool> LoadAsync() => RunAsync(async () =>
    {
        var sep = spec.Endpoint.Contains('?') ? '&' : '?';
        var rows = await api.ListAsync($"{spec.Endpoint}{sep}pageSize=100");
        Rows.Clear();
        foreach (var r in rows) Rows.Add(new(r, spec.Heading(r), spec.Detail(r)));
    });
    public IEnumerable<RowAction> ActionsFor(RowItem row) => spec.Actions.Where(a => api.Can(a.Permission) && (a.Show?.Invoke(row.Data) ?? true));
}

public record Choice(string Value, string Label) { public override string ToString() => Label; }

public class FormViewModel(ApiClient api, Field[] fields) : BusyViewModel
{
    public Field[] Fields => fields;
    public Dictionary<string, string?> Values { get; } = fields.ToDictionary(f => f.Key, f => f.Default switch
    {
        "now" => DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture),
        "today" => DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        var d => d
    });

    public async Task<List<Choice>> ChoicesAsync(Field f)
    {
        if (f.Options is not null) return f.Options.Select(o => new Choice(o, o)).ToList();
        var rows = await api.ListAsync(f.Lookup + (f.Lookup!.Contains('?') ? "&" : "?") + "pageSize=500");
        return rows.Select(r => new Choice(r.S("id"),
            r.S("code") != "" ? $"{r.S("code")} – {r.S("name")}" : new[] { "orderNumber", "number", "fullName", "name" }.Select(r.S).FirstOrDefault(v => v != "") ?? r.S("id"))).ToList();
    }

    /// <summary>Builds the request body; throws FormatException with a readable message when input is wrong.</summary>
    public JsonObject Body()
    {
        var body = new JsonObject();
        foreach (var f in fields)
        {
            var v = Values[f.Key]?.Trim();
            if (f.Type == FieldType.Bool) { body[f.Key] = v == "true"; continue; }
            if (string.IsNullOrEmpty(v))
            {
                if (f.Required) throw new FormatException($"{f.Label} is required.");
                if (f.Type != FieldType.Number) body[f.Key] = null;
                continue;
            }
            if (f.Type != FieldType.Number) { body[f.Key] = v; continue; }
            if (!decimal.TryParse(v, NumberStyles.Number, CultureInfo.CurrentCulture, out var n)) throw new FormatException($"{f.Label} must be a number.");
            body[f.Key] = n;
        }
        return body;
    }
}

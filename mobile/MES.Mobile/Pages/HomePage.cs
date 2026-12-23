using MES.Client;
namespace MES.Mobile.Pages;

public class HomePage : ContentPage
{
    private readonly ApiClient _api;
    private readonly OfflineQueue _queue;
    private readonly Label _status = new();

    public HomePage(ApiClient api, OfflineQueue queue, App app)
    {
        _api = api; _queue = queue;
        Title = "MES";
        var menu = new VerticalStackLayout { Padding = 16, Spacing = 10 };
        menu.Add(new Label { Text = $"{api.Session!.FullName} ({api.Session.Role})", FontAttributes = FontAttributes.Bold });
        menu.Add(_status);
        if (api.Can("production.view"))
        {
            var dashboard = new Button { Text = "Dashboard" };
            dashboard.Clicked += async (_, _) => await Navigation.PushAsync(new DashboardPage(api));
            menu.Add(dashboard);
        }
        foreach (var spec in ScreenRegistry.For(api))
        {
            var b = new Button { Text = spec.Title };
            b.Clicked += async (_, _) => await Navigation.PushAsync(new ListPage(api, queue, spec));
            menu.Add(b);
        }
        var sync = new Button { Text = "Send queued entries", BackgroundColor = Colors.Gray };
        sync.Clicked += async (_, _) => await SyncAsync();
        var logout = new Button { Text = "Sign out", BackgroundColor = Colors.Gray };
        logout.Clicked += async (_, _) => { await api.LogoutAsync(); app.ShowLogin(); };
        menu.Add(sync); menu.Add(logout);
        Content = new ScrollView { Content = menu };
    }

    protected override async void OnAppearing() { base.OnAppearing(); await SyncAsync(); }

    private async Task SyncAsync()
    {
        var vm = new FormViewModel(_api, []);
        await vm.RunAsync(async () => await _queue.FlushAsync());
        _status.Text = vm.Error != "" ? vm.Error : _queue.Count > 0 ? $"{_queue.Count} entries waiting to be sent" : "All entries sent";
        if (_queue.Rejected.Count > 0)
        {
            await DisplayAlertAsync("Entries rejected by server", string.Join("\n", _queue.Rejected), "OK");
            _queue.Rejected.Clear();
        }
    }
}

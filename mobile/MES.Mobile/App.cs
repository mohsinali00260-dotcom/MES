using MES.Client;
using MES.Mobile.Pages;
namespace MES.Mobile;

public class App : Application
{
    private readonly IServiceProvider _services;
    private Window? _window;
    public App(IServiceProvider services)
    {
        _services = services;
        services.GetRequiredService<ApiClient>().SessionExpired += () => MainThread.BeginInvokeOnMainThread(ShowLogin);
    }
    protected override Window CreateWindow(IActivationState? state) => _window = new Window(new NavigationPage(_services.GetRequiredService<LoginPage>()));
    public void ShowLogin() { if (_window is not null) _window.Page = new NavigationPage(_services.GetRequiredService<LoginPage>()); }
    public void ShowHome()
    {
        var api = _services.GetRequiredService<ApiClient>();
        var queue = _services.GetRequiredService<OfflineQueue>();
        if (_window is not null) _window.Page = new NavigationPage(new HomePage(api, queue, this));
    }
}

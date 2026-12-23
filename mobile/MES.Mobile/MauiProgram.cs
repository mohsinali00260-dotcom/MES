using MES.Client;
using MES.Mobile.Pages;
namespace MES.Mobile;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        builder.Services.AddSingleton(_ => new ApiClient(new HttpClient { Timeout = TimeSpan.FromSeconds(20) })
        {
            BaseUrl = Preferences.Get("server", "https://10.0.2.2:5001")
        });
        builder.Services.AddSingleton(s => new OfflineQueue(s.GetRequiredService<ApiClient>(), Path.Combine(FileSystem.AppDataDirectory, "queue.json")));
        builder.Services.AddSingleton<App>();
        builder.Services.AddTransient<LoginPage>();
        return builder.Build();
    }
}

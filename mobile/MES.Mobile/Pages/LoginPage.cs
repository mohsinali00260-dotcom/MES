using MES.Client;
namespace MES.Mobile.Pages;

public class LoginPage : ContentPage
{
    public LoginPage(ApiClient api)
    {
        Title = "Sign in";
        var server = new Entry { Text = api.BaseUrl, Placeholder = "Server address (https://...)", Keyboard = Keyboard.Url };
        var email = new Entry { Placeholder = "Email", Keyboard = Keyboard.Email };
        var password = new Entry { Placeholder = "Password", IsPassword = true };
        var error = new Label { TextColor = Colors.Firebrick };
        var button = new Button { Text = "Sign in" };
        var busy = new FormViewModel(api, []);
        button.Clicked += async (_, _) =>
        {
            button.IsEnabled = false;
            api.BaseUrl = server.Text?.Trim();
            var ok = await busy.RunAsync(() => api.LoginAsync(email.Text?.Trim() ?? "", password.Text ?? ""));
            button.IsEnabled = true;
            error.Text = busy.Error;
            if (!ok) return;
            Preferences.Set("server", api.BaseUrl!);
            password.Text = "";
            ((App)Application.Current!).ShowHome();
        };
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = 24, Spacing = 12, Children = {
            new Label { Text = "Manufacturing Execution System", FontSize = 22, FontAttributes = FontAttributes.Bold },
            server, email, password, button, error } } };
    }
}

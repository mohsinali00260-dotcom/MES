using MES.Client;
namespace MES.Mobile.Pages;

public class DashboardPage : ContentPage
{
    public DashboardPage(ApiClient api)
    {
        Title = "Dashboard";
        var vm = new DashboardViewModel(api);
        var tiles = new VerticalStackLayout { Spacing = 10 };
        var error = new Label { TextColor = Colors.Firebrick };
        var range = new Picker { Title = "Period", ItemsSource = new List<string> { "Today", "Last 7 days", "Last 30 days" }, SelectedIndex = 1 };
        async Task LoadAsync()
        {
            await vm.LoadAsync(range.SelectedIndex switch { 0 => 1, 2 => 30, _ => 7 });
            error.Text = vm.Error;
            tiles.Clear();
            foreach (var t in vm.Tiles)
                tiles.Add(new Border { Padding = 14, Content = new VerticalStackLayout { Children = {
                    new Label { Text = t.Label, TextColor = Colors.Gray }, new Label { Text = t.Value, FontSize = 30, FontAttributes = FontAttributes.Bold } } } });
        }
        range.SelectedIndexChanged += async (_, _) => await LoadAsync();
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = 16, Spacing = 12, Children = { range, error, tiles } } };
        Appearing += async (_, _) => await LoadAsync();
    }
}

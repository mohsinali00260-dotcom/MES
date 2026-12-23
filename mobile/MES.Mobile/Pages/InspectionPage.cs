using System.Text.Json.Nodes;
using MES.Client;
namespace MES.Mobile.Pages;

public class InspectionPage : ContentPage
{
    public InspectionPage(ApiClient api)
    {
        Title = "New inspection";
        var vm = new InspectionViewModel(api);
        var error = new Label { TextColor = Colors.Firebrick };
        var template = new Picker { Title = "Template" };
        var order = new Picker { Title = "Production order" };
        var lot = new Entry { Placeholder = "Lot number (incoming only)" };
        var checks = new VerticalStackLayout { Spacing = 6 };
        var code = new Entry { Placeholder = "Defect code" };
        var description = new Entry { Placeholder = "Defect description" };
        var defect = new VerticalStackLayout { IsVisible = false, Children = { new Label { Text = "Out of specification: describe the defect" }, code, description } };
        var save = new Button { Text = "Save inspection" };
        var templates = new List<JsonObject>();
        var orders = new List<JsonObject>();

        template.SelectedIndexChanged += async (_, _) =>
        {
            if (template.SelectedIndex < 0) return;
            await vm.ChooseAsync(templates[template.SelectedIndex]);
            error.Text = vm.Error;
            checks.Clear();
            foreach (var c in vm.Checks)
            {
                var label = new Label { Text = $"{c.Label} ({c.Minimum} to {c.Maximum})" };
                var entry = new Entry { Keyboard = Keyboard.Numeric };
                entry.TextChanged += (_, e) =>
                {
                    c.Entry = e.NewTextValue;
                    label.TextColor = c.OutOfSpec ? Colors.Firebrick : Colors.Gray;
                    defect.IsVisible = vm.Failed;
                };
                checks.Add(label); checks.Add(entry);
            }
        };
        save.Clicked += async (_, _) =>
        {
            vm.OrderId = order.SelectedIndex >= 0 ? orders[order.SelectedIndex].S("id") : null;
            vm.LotNumber = lot.Text; vm.DefectCode = code.Text; vm.DefectDescription = description.Text;
            save.IsEnabled = false;
            var ok = await vm.SubmitAsync();
            save.IsEnabled = true;
            error.Text = vm.Error;
            if (ok) await Navigation.PopAsync();
        };
        Content = new ScrollView { Content = new VerticalStackLayout { Padding = 16, Spacing = 10, Children = { template, order, lot, checks, defect, error, save } } };

        _ = LoadAsync();
        async Task LoadAsync()
        {
            try
            {
                templates = await api.ListAsync("/inspection-templates?pageSize=500");
                orders = await api.ListAsync("/production-orders?status=InProgress&pageSize=500");
                template.ItemsSource = templates.Select(t => t.S("name")).ToList();
                order.ItemsSource = orders.Select(o => o.S("orderNumber")).ToList();
            }
            catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException) { error.Text = e.Message; }
        }
    }
}

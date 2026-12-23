using System.Text.Json.Nodes;
using MES.Client;
namespace MES.Mobile.Pages;

public class FormPage : ContentPage
{
    public FormPage(ApiClient api, string title, Field[] fields, Func<JsonObject, Task<JsonNode?>> submit)
    {
        Title = title;
        var vm = new FormViewModel(api, fields);
        var stack = new VerticalStackLayout { Padding = 16, Spacing = 8 };
        var error = new Label { TextColor = Colors.Firebrick };
        foreach (var f in fields)
        {
            stack.Add(new Label { Text = f.Required ? $"{f.Label} *" : f.Label });
            stack.Add(Input(vm, f, error));
        }
        var save = new Button { Text = "Save" };
        save.Clicked += async (_, _) =>
        {
            save.IsEnabled = false;
            var ok = await vm.RunAsync(async () => await submit(vm.Body()));
            save.IsEnabled = true;
            error.Text = vm.Error;
            if (ok) await Navigation.PopAsync();
        };
        stack.Add(error); stack.Add(save);
        Content = new ScrollView { Content = stack };
    }

    private static View Input(FormViewModel vm, Field f, Label error)
    {
        switch (f.Type)
        {
            case FieldType.Bool:
                var toggle = new Switch { IsToggled = f.Default == "true", HorizontalOptions = LayoutOptions.Start };
                toggle.Toggled += (_, e) => vm.Values[f.Key] = e.Value ? "true" : "false";
                return toggle;
            case FieldType.Choice:
            case FieldType.Lookup:
                var picker = new Picker { Title = "Select" };
                picker.SelectedIndexChanged += (_, _) => vm.Values[f.Key] = (picker.SelectedItem as Choice)?.Value;
                _ = LoadAsync(vm, f, picker, error);
                return picker;
            default:
                InputView input = f.Type == FieldType.Multiline ? new Editor { AutoSize = EditorAutoSizeOption.TextChanges } : new Entry();
                input.Keyboard = f.Type == FieldType.Number ? Keyboard.Numeric : Keyboard.Default;
                input.Text = vm.Values[f.Key];
                input.TextChanged += (_, e) => vm.Values[f.Key] = e.NewTextValue;
                return input;
        }
    }

    private static async Task LoadAsync(FormViewModel vm, Field f, Picker picker, Label error)
    {
        try
        {
            var choices = await vm.ChoicesAsync(f);
            picker.ItemsSource = choices;
            picker.SelectedItem = choices.FirstOrDefault(c => c.Value == f.Default);
        }
        catch (Exception e) when (e is ApiException or HttpRequestException or TaskCanceledException)
        {
            error.Text = $"Could not load {f.Label}: {e.Message}";
        }
    }
}

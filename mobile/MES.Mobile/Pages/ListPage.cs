using MES.Client;
namespace MES.Mobile.Pages;

public class ListPage : ContentPage
{
    private readonly ListViewModel _vm;
    private readonly ApiClient _api;
    private LiveUpdates? _live;

    public ListPage(ApiClient api, OfflineQueue queue, ScreenSpec spec)
    {
        _api = api;
        _vm = new ListViewModel(api, spec);
        BindingContext = _vm;
        Title = spec.Title;

        var list = new CollectionView
        {
            ItemsSource = _vm.Rows,
            SelectionMode = SelectionMode.Single,
            EmptyView = "No records",
            ItemTemplate = new DataTemplate(() =>
            {
                var heading = new Label { FontAttributes = FontAttributes.Bold };
                heading.SetBinding(Label.TextProperty, static (RowItem r) => r.Heading);
                var detail = new Label { FontSize = 12, TextColor = Colors.Gray };
                detail.SetBinding(Label.TextProperty, static (RowItem r) => r.Detail);
                return new VerticalStackLayout { Padding = new Thickness(16, 10), Children = { heading, detail } };
            })
        };
        list.SelectionChanged += async (_, e) =>
        {
            if (e.CurrentSelection.FirstOrDefault() is not RowItem row) return;
            list.SelectedItem = null;
            var actions = _vm.ActionsFor(row).ToList();
            if (actions.Count == 0) { await DisplayAlertAsync(row.Heading, row.Detail, "Close"); return; }
            var chosen = await DisplayActionSheetAsync(row.Heading, "Cancel", null, actions.Select(a => a.Label).ToArray());
            var action = actions.FirstOrDefault(a => a.Label == chosen);
            if (action is null) return;
            var path = action.Path.Replace("{id}", row.Data.S("id"));
            if (action.Fields is not null) await Navigation.PushAsync(new FormPage(api, action.Label, action.Fields, body => api.PostAsync(path, body)));
            else if (await DisplayAlertAsync(action.Label, $"{action.Label}: {row.Heading}?", "Yes", "No"))
            {
                await _vm.RunAsync(async () => await api.PostAsync(path));
                if (_vm.Error != "") await DisplayAlertAsync("Not done", _vm.Error, "OK");
                else await _vm.LoadAsync();
            }
        };

        var error = new Label { TextColor = Colors.Firebrick, Padding = 8 };
        error.SetBinding(Label.TextProperty, static (ListViewModel v) => v.Error);
        var refresh = new RefreshView { Content = list };
        refresh.Refreshing += async (_, _) => { await _vm.LoadAsync(); refresh.IsRefreshing = false; };
        var grid = new Grid { RowDefinitions = { new(GridLength.Auto), new(GridLength.Star) } };
        grid.Add(error, 0, 0); grid.Add(refresh, 0, 1);
        Content = grid;

        if (spec.Endpoint == "/quality/inspections" && api.Can("quality.record"))
        {
            var inspect = new ToolbarItem { Text = "New" };
            inspect.Clicked += async (_, _) => await Navigation.PushAsync(new InspectionPage(api));
            ToolbarItems.Add(inspect);
        }

        if (_vm.CanCreate)
        {
            var add = new ToolbarItem { Text = "New" };
            add.Clicked += async (_, _) => await Navigation.PushAsync(new FormPage(api, $"New {spec.Title}", spec.CreateFields!, async body =>
            {
                var endpoint = spec.CreateEndpoint ?? spec.Endpoint;
                if (!spec.OfflineCapable) await api.PostAsync(endpoint, body);
                else if (!await queue.PostAsync(endpoint, body))
                    await Application.Current!.Windows[0].Page!.DisplayAlertAsync("Saved offline", "The entry will be sent when the server is reachable.", "OK");
                return null;
            }));
            ToolbarItems.Add(add);
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _vm.LoadAsync();
        if (_vm.Spec.Endpoint is "/monitoring/lines" or "/notifications")
        {
            _live = new LiveUpdates(_api, async () => await _vm.LoadAsync());
            await _live.StartAsync();
        }
    }

    protected override async void OnDisappearing()
    {
        base.OnDisappearing();
        if (_live is { } live) { _live = null; await live.DisposeAsync(); }
    }
}

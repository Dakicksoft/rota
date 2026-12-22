using System.Collections.ObjectModel;
using Rota.Mobile.Services;

namespace Rota.Mobile.Pages;

/// <summary>
/// Sürücünün rotası: seferin tüm durakları, alım noktaları dâhil, planlanan sırayla.
///
/// <para>Görev listesinden ayrı bir ekran olmasının nedeni veri modelinde: alım durağı
/// hiçbir siparişe bağlı olmadığı için iş listesinde temsil edilemiyor. Sürücünün "yükü
/// nereden alacağım" sorusunun cevabı yalnızca burada.</para>
/// </summary>
public partial class TripPage : ContentPage
{
    private readonly DriverApi _api;
    private readonly ObservableCollection<DriverStop> _stops = [];

    private DriverManifest? _manifest;
    private bool _loading;

    public TripPage(DriverApi api)
    {
        InitializeComponent();

        _api = api;
        StopList.ItemsSource = _stops;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await LoadAsync();
    }

    private async void OnRefreshing(object? sender, EventArgs e)
    {
        await LoadAsync();
        Refresher.IsRefreshing = false;
    }

    private async Task LoadAsync()
    {
        if (_loading) return;
        _loading = true;

        try
        {
            _manifest = await _api.GetManifestAsync();

            _stops.Clear();
            foreach (var stop in _manifest?.Stops ?? []) _stops.Add(stop);

            ShowNextStop();
        }
        finally { _loading = false; }
    }

    /// <summary>
    /// Tepedeki kartı sıradaki durağa göre kurar. Sefer bittiyse (uğranmamış durak kalmadıysa)
    /// kart gizleniyor — "sonraki durak" diye bitmiş bir işi göstermek yanıltıcı olurdu.
    /// </summary>
    private void ShowNextStop()
    {
        if (_manifest is not { } manifest || manifest.NextStop is not { } next)
        {
            NextStopCard.IsVisible = false;
            return;
        }

        NextStopCard.IsVisible = true;
        // Sefer kimliği (manifest_…) sürücüye bir şey söylemiyor; durum ve durak sayısı yeterli.
        ManifestLabel.Text = $"{manifest.StatusLabel} · {manifest.Stops.Count} durak";
        NextBadgeLabel.Text = next.SequenceLabel;
        NextTitle.Text = next.Title;
        NextSubtitle.Text = next.Subtitle;
        NextBadge.BackgroundColor = StopColor(next);
        NavigateButton.IsVisible = next.HasLocation;
    }

    private static Color StopColor(DriverStop stop)
    {
        // Rozet beyaz yazılı: düz amber (#D97706) üstünde kontrast yetmiyordu.
        var key = stop.IsPickup ? "Info" : "WarningStrong";

        return Application.Current?.Resources.TryGetValue(key, out var color) == true && color is Color resolved
            ? resolved
            : Colors.Gray;
    }

    private async void OnLoadingClicked(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync(nameof(LoadingPage));

    private async void OnNavigateNextClicked(object? sender, EventArgs e)
    {
        if (_manifest?.NextStop is { } next) await OpenMapAsync(next);
    }

    private async void OnStopNavigateClicked(object? sender, EventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is DriverStop stop) await OpenMapAsync(stop);
    }

    private async Task OpenMapAsync(DriverStop stop)
    {
        if (stop is not { Latitude: { } lat, Longitude: { } lon }) return;

        try
        {
            await Map.Default.OpenAsync(lat, lon, new MapLaunchOptions
            {
                Name = stop.Title,
                NavigationMode = NavigationMode.Driving,
            });
        }
        catch (Exception ex) when (ex is FeatureNotSupportedException or PermissionException)
        {
            await DisplayAlert("Sefer", "Harita uygulaması açılamadı.", "Tamam");
        }
    }
}

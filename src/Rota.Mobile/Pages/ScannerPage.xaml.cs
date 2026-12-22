using Rota.Mobile.Controls;
using Rota.Mobile.Services;
using ZXing.Net.Maui;

namespace Rota.Mobile.Pages;

/// <summary>
/// Parça barkodlarını okutur.
///
/// <para>Kamera aynı etiketi saniyede onlarca kez görüyor. Okunan barkodlar hatırlanıyor
/// ve tekrarı sunucuya gönderilmiyor — aksi hâlde tek bir koli için yüzlerce istek
/// giderdi ve sayaç anlamını yitirirdi.</para>
/// </summary>
[QueryProperty(nameof(Task), nameof(Task))]
[QueryProperty(nameof(ScanType), nameof(ScanType))]
public partial class ScannerPage : ContentPage
{
    private readonly DriverApi _api;
    private readonly HashSet<string> _sent = new(StringComparer.OrdinalIgnoreCase);

    private DriverTask? _task;
    private bool _sending;

    public ScannerPage(DriverApi api)
    {
        InitializeComponent();
        _api = api;

        // Yalnızca alt panel: kamera tam genişlikte kalıyor.
        this.Constrain(Panel, ContentColumn.Width);
    }

    public DriverTask? Task
    {
        get => _task;
        set => _task = value;
    }

    /// <summary>Yükleme mi teslim mi — sunucu taramayı buna göre kaydediyor.</summary>
    public string ScanType { get; set; } = "Load";

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        Camera.Options = new BarcodeReaderOptions
        {
            // Lojistikte kullanılan biçimler; hepsini açmak okuma doğruluğunu düşürüyor.
            Formats = BarcodeFormats.OneDimensional | BarcodeFormat.QrCode,
            AutoRotate = true,
            Multiple = false,
        };

        if (!await EnsureCameraAsync())
        {
            Camera.IsDetecting = false;
            CameraFallback.IsVisible = true;
            FallbackLabel.Text = "Kameraya erişilemedi. Barkodu aşağıdan elle yazabilirsiniz.";
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();

        // Kamera açık bırakılırsa sürücü listeye döndüğünde de çalışmaya devam eder.
        Camera.IsDetecting = false;
    }

    private void OnBarcodesDetected(object? sender, BarcodeDetectionEventArgs e)
    {
        var barcode = e.Results.FirstOrDefault()?.Value;
        if (string.IsNullOrWhiteSpace(barcode)) return;

        // Olay kamera iş parçacığından geliyor; arayüze dokunmadan önce ana
        // iş parçacığına geçmek şart.
        MainThread.BeginInvokeOnMainThread(async () => await SendAsync(barcode));
    }

    private async void OnManualCompleted(object? sender, EventArgs e)
    {
        var barcode = ManualEntry.Text?.Trim();
        if (string.IsNullOrWhiteSpace(barcode)) return;

        ManualEntry.Text = "";
        await SendAsync(barcode);
    }

    private async System.Threading.Tasks.Task SendAsync(string barcode)
    {
        if (_sending || _task is not { } task) return;

        if (!_sent.Add(barcode))
        {
            DetailLabel.Text = $"{barcode} zaten okutuldu.";
            return;
        }

        _sending = true;

        try
        {
            var (longitude, latitude) = await LocationReader.TryReadAsync();
            var (result, error) = await _api.ScanAsync(task.Id, barcode, ScanType, longitude, latitude);

            if (error is not null)
            {
                // Gönderilemeyen barkod listeden çıkarılıyor ki tekrar denenebilsin.
                _sent.Remove(barcode);
                ResultLabel.Text = "Gönderilemedi";
                DetailLabel.Text = error;
                return;
            }

            if (result is null) return;

            ResultLabel.Text = result.ResultLabel;
            DetailLabel.Text = result.ExpectedCount > 0
                ? $"{result.Message}  ·  {result.ScannedCount}/{result.ExpectedCount} parça"
                : result.Message;

            // Tanınmayan barkod sayılmıyor: sürücü doğru koliyi bulup tekrar okutmalı.
            if (!string.Equals(result.Result, "Ok", StringComparison.OrdinalIgnoreCase))
                _sent.Remove(barcode);
        }
        finally
        {
            _sending = false;
        }
    }

    private async void OnDoneClicked(object? sender, EventArgs e) => await Shell.Current.GoToAsync("..");

    private static async Task<bool> EnsureCameraAsync()
    {
        try
        {
            var status = await Permissions.CheckStatusAsync<Permissions.Camera>();

            if (status != PermissionStatus.Granted)
                status = await Permissions.RequestAsync<Permissions.Camera>();

            return status == PermissionStatus.Granted;
        }
        catch (Exception e) when (e is FeatureNotSupportedException or PermissionException)
        {
            return false;
        }
    }
}

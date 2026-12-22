using Rota.Mobile.Controls;
using Rota.Mobile.Services;

namespace Rota.Mobile.Pages;

[QueryProperty(nameof(Task), nameof(Task))]
public partial class TaskDetailPage : ContentPage
{
    private readonly DriverApi _api;

    private DriverTask? _task;
    private bool _busy;

    public TaskDetailPage(DriverApi api)
    {
        InitializeComponent();
        _api = api;

        this.Constrain(Root, ContentColumn.Width);
    }

    public DriverTask? Task
    {
        get => _task;
        set
        {
            _task = value;
            if (value is not null) Render(value);
        }
    }

    private void Render(DriverTask task)
    {
        PublicIdLabel.Text = task.DisplayNumber;
        ScheduleLabel.Text = task.ScheduleLabel;

        StatusChipLabel.Text = task.StatusLabel;
        StatusChip.BackgroundColor = Palette(task.Status);

        // Başlık zaten takip kodunu gösteriyor (DisplayNumber); ayrıca "Takip: …" satırı
        // aynı numarayı ikinci kez yazıyordu.

        // Adres boşsa "—" yerine sebebini yazmak, sürücünün dispeçi aramasını sağlıyor.
        PickupLabel.Text = task.PickupAddress ?? "Alım adresi girilmemiş — dispeçi arayın.";
        DropoffLabel.Text = task.DropoffAddress ?? "Teslim adresi girilmemiş — dispeçi arayın.";
        NavigateButton.IsVisible = task.HasDropoffLocation;

        if (!string.IsNullOrWhiteSpace(task.CustomerName))
        {
            CustomerCard.IsVisible = true;
            CustomerLabel.Text = task.CustomerName;
            CallButton.IsVisible = task.HasCustomerPhone;
            CallButton.Text = task.HasCustomerPhone ? $"Ara — {task.CustomerPhone}" : "Ara";
        }

        ParcelLabel.Text = task.ParcelLabel;

        if (task.PodRequired)
        {
            PodLabel.Text = "Bu iş teslim kanıtı gerektiriyor.";
            PodLabel.IsVisible = true;
        }

        if (!string.IsNullOrWhiteSpace(task.Notes))
        {
            NotesCard.IsVisible = true;
            NotesLabel.Text = task.Notes;
        }

        BuildActions(task);
    }

    private void BuildActions(DriverTask task)
    {
        ActionStack.Clear();

        if (task.NextActivities.Count == 0)
        {
            ActionStack.Add(new Label
            {
                Text = "Bu iş için yapılacak bir adım kalmadı.",
                Style = FindStyle("Caption"),
                HorizontalTextAlignment = TextAlignment.Center,
            });
            return;
        }

        // İptal en sona ve farklı biçimde: ilerletme düğmesiyle yan yana aynı görünen
        // bir iptal, yanlış dokunuşla işi bitirirdi.
        // İlk adım sürücünün sıradaki işi: dolu amber düğme. Ötekiler çerçeveli kalıyor.
        var steps = task.NextActivities.Where(c => !ActivityLabels.IsCancellation(c)).ToList();
        for (var i = 0; i < steps.Count; i++)
            ActionStack.Add(BuildActionButton(task, steps[i], isNextStep: i == 0));

        foreach (var code in task.NextActivities.Where(ActivityLabels.IsCancellation))
            ActionStack.Add(BuildActionButton(task, code, isNextStep: false));
    }

    private Button BuildActionButton(DriverTask task, string code, bool isNextStep)
    {
        var isCancel = ActivityLabels.IsCancellation(code);
        var isCompletion = ActivityLabels.IsCompletion(code);

        var button = new Button
        {
            Text = ActivityLabels.For(code),
            Style = FindStyle(isCancel ? "DangerLink" : isCompletion || isNextStep ? "PrimaryAction" : "OutlineButton"),
        };

        // Tamamlama adımı doğrudan uygulanmıyor: teslim kanıtı ekranından geçiyor.
        // İmza ve fotoğraf o adımda toplanıyor ve sipariş ancak kanıtlar sunucuya
        // ulaştıktan sonra kapanıyor.
        if (isCompletion)
            button.Clicked += async (_, _) => await GoToProofAsync(task, code);
        else
            button.Clicked += async (_, _) => await ApplyAsync(task, code, isCancel);

        return button;
    }

    /// <summary>
    /// Uygulama düzeyindeki stili bulur.
    ///
    /// <para><b>Neden <c>Resources[...]</c> değil:</b> o, yalnızca <b>bu sayfanın</b> sözlüğüne
    /// bakıyor ve yukarı doğru yürümüyor. Düğme stilleri ise <c>Styles.xaml</c>'da, uygulama
    /// düzeyinde. Sonuç, eylem düğmesi olan her görev detayının <c>KeyNotFoundException</c> ile
    /// çökmesiydi — yani uygulamanın ana akışı. XAML'de aynı anahtarlar sorunsuz çözülüyor
    /// (<c>StaticResource</c> ağacı yukarı yürüyor), bu yüzden hata yalnızca kod arkasından
    /// kurulan düğmelerde ortaya çıkıyordu ve gözden kaçması kolaydı.</para>
    ///
    /// <para>Aynı dosyadaki <see cref="Palette"/> doğru kalıbı zaten kullanıyordu; burası
    /// ona hizalandı.</para>
    ///
    /// <para>Bulunamazsa stilsiz dönüyor: eksik bir stil yüzünden sürücüyü teslimat kapısında
    /// çöken bir uygulamayla bırakmak, çirkin bir düğmeden çok daha pahalı.</para>
    /// </summary>
    private static Style? FindStyle(string key) =>
        Application.Current?.Resources.TryGetValue(key, out var style) == true ? style as Style : null;

    private async System.Threading.Tasks.Task ApplyAsync(DriverTask task, string code, bool confirm)
    {
        if (_busy) return;

        // Geri alınamayan adımlar onay istiyor: teslim edilmiş bir iş geri alınamıyor.
        if (confirm)
        {
            var label = ActivityLabels.For(code);
            if (!await DisplayAlert(label, $"{task.DisplayNumber} için \"{label}\" onaylıyor musunuz?", "Evet", "Vazgeç"))
                return;
        }

        SetBusy(true);

        try
        {
            // Konum da gönderiliyor: teslimatın nerede yapıldığı, sonradan doğrulanabilir
            // tek kayıt. Konum alınamazsa adım yine de ilerliyor — sürücüyü GPS yüzünden
            // teslimat kapısında kilitlemek olmaz.
            var (longitude, latitude) = await TryReadLocationAsync();

            var result = await _api.UpdateActivityAsync(task.Id, code, longitude, latitude);

            if (!result.Ok)
            {
                ShowError(result.Error ?? "İşlem tamamlanamadı.");
                return;
            }

            await Shell.Current.GoToAsync("..");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private static async Task<(double? Longitude, double? Latitude)> TryReadLocationAsync() =>
        await LocationReader.TryReadAsync();

    private static async System.Threading.Tasks.Task GoToProofAsync(DriverTask task, string code) =>
        await Shell.Current.GoToAsync(nameof(ProofPage), new Dictionary<string, object>
        {
            [nameof(ProofPage.Task)] = task,
            [nameof(ProofPage.ActivityCode)] = code,
        });

    private async void OnScanClicked(object? sender, EventArgs e)
    {
        if (_task is not { } task) return;

        await Shell.Current.GoToAsync(nameof(ScannerPage), new Dictionary<string, object>
        {
            [nameof(ScannerPage.Task)] = task,
            // Yola çıkmadan önce yükleme, çıktıktan sonra teslim taraması.
            [nameof(ScannerPage.ScanType)] = task.Status == "started" ? "Delivery" : "Load",
        });
    }

    private async void OnNavigateClicked(object? sender, EventArgs e)
    {
        if (_task is not { DropoffLatitude: { } lat, DropoffLongitude: { } lon }) return;

        try
        {
            await Map.Default.OpenAsync(lat, lon, new MapLaunchOptions
            {
                Name = _task.DropoffAddress ?? _task.DisplayNumber,
                NavigationMode = NavigationMode.Driving,
            });
        }
        catch (Exception ex) when (ex is FeatureNotSupportedException or PermissionException)
        {
            ShowError("Harita uygulaması açılamadı.");
        }
    }

    private async void OnCallClicked(object? sender, EventArgs e)
    {
        if (_task?.CustomerPhone is not { Length: > 0 } phone) return;

        try
        {
            PhoneDialer.Default.Open(phone);
        }
        catch (Exception ex) when (ex is FeatureNotSupportedException or ArgumentNullException)
        {
            // Numara panoya kopyalanıyor: arama açılamadıysa da sürücü ulaşabilmeli.
            await Clipboard.Default.SetTextAsync(phone);
            ShowError($"Arama başlatılamadı. Numara panoya kopyalandı: {phone}");
        }
    }

    private void ShowError(string message)
    {
        ErrorLabel.Text = message;
        ErrorPanel.IsVisible = true;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        ActionStack.IsEnabled = !busy;

        if (busy) ErrorPanel.IsVisible = false;
    }

    private static Color Palette(string status)
    {
        var key = status switch
        {
            "completed" or "picked_up" => "Success",
            "canceled" => "Error",
            "dispatched" or "started" => "Info",
            "accepted" or "preparing" or "ready" => "WarningStrong",
            _ => "Secondary",
        };

        return Application.Current?.Resources.TryGetValue(key, out var color) == true
            ? (Color)color
            : Colors.Gray;
    }
}

using Rota.Mobile.Controls;
using Rota.Mobile.Services;

namespace Rota.Mobile.Pages;

/// <summary>
/// Teslim kanıtı toplayıp işi tamamlar.
///
/// <para>Sıra bilinçli: önce kanıtlar yükleniyor, en son durum değişiyor. Tersi olsaydı
/// bağlantı yükleme sırasında koptuğunda sipariş "teslim edildi" görünür ama kanıtsız
/// kalırdı — sonradan itiraz edildiğinde elde hiçbir şey olmazdı.</para>
/// </summary>
[QueryProperty(nameof(Task), nameof(Task))]
[QueryProperty(nameof(ActivityCode), nameof(ActivityCode))]
public partial class ProofPage : ContentPage
{
    private readonly DriverApi _api;

    private DriverTask? _task;
    private string _activityCode = "completed";
    private byte[]? _signature;
    private byte[]? _photo;
    private bool _busy;

    public ProofPage(DriverApi api)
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

            if (value is not null)
            {
                TaskLabel.Text = $"{value.DisplayNumber} — {value.DropoffAddress ?? "teslim adresi yok"}";
                UpdateHint();
            }
        }
    }

    public string ActivityCode
    {
        get => _activityCode;
        set
        {
            _activityCode = string.IsNullOrWhiteSpace(value) ? "completed" : value;
            SubmitButton.Text = ActivityLabels.For(_activityCode);
        }
    }

    /// <summary>
    /// İmzayı tam ekranda alır.
    ///
    /// <para>Kalıcı (modal) açılıyor, Shell rotası olarak değil: bu sayfa yerinde duruyor —
    /// çekilmiş fotoğraf ve yazılmış açıklama olduğu gibi kalıyor — ve imza geri dönerken
    /// sorgu parametresine çevrilmek zorunda kalmıyor. <see cref="SignaturePage"/> imzayı
    /// <see cref="ApplySignature"/> ile doğrudan veriyor.</para>
    /// </summary>
    private async void OnSignatureClicked(object? sender, EventArgs e) =>
        await Navigation.PushModalAsync(new SignaturePage(ApplySignature));

    private void ApplySignature(byte[] signature)
    {
        _signature = signature;

        // Kapanış alanı değil yerel değişkeni tutuyor: imza kaldırıldıktan sonra görüntü
        // yeniden yüklenmek istenirse, boşalmış bir alanı okumaya kalkmasın.
        SignaturePreview.Source = ImageSource.FromStream(() => new MemoryStream(signature));
        SignatureFrame.IsVisible = true;
        RemoveSignatureButton.IsVisible = true;
        SignatureButton.Text = "Yeniden al";

        UpdateHint();
    }

    private void OnRemoveSignatureClicked(object? sender, EventArgs e)
    {
        _signature = null;
        SignaturePreview.Source = null;
        SignatureFrame.IsVisible = false;
        RemoveSignatureButton.IsVisible = false;
        SignatureButton.Text = "İmza al";

        UpdateHint();
    }

    private async void OnCapturePhotoClicked(object? sender, EventArgs e)
    {
        if (!MediaPicker.Default.IsCaptureSupported)
        {
            ShowError("Bu cihazda kamera kullanılamıyor.");
            return;
        }

        // Önceki denemenin hatası siliniyor: kalıcı kırmızı şerit, sonradan başarılı olan
        // bir çekimin yanında hâlâ bir şey ters gitmiş gibi duruyordu.
        ErrorPanel.IsVisible = false;

        if (!await EnsureCameraAsync()) return;

        try
        {
            var photo = await MediaPicker.Default.CapturePhotoAsync();
            if (photo is null) return;

            await using var stream = await photo.OpenReadAsync();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            _photo = buffer.ToArray();

            // Önizleme için bayt dizisi kopyalanıyor: aynı akış hem gösterim hem
            // yükleme için okunamaz, ikincisi boş dosya gönderirdi.
            PhotoPreview.Source = ImageSource.FromStream(() => new MemoryStream(_photo));
            PhotoPreview.IsVisible = true;
            RemovePhotoButton.IsVisible = true;

            UpdateHint();
        }
        catch (Exception ex) when (ex is FeatureNotSupportedException or PermissionException)
        {
            // İzin yukarıda alındığı hâlde buraya düşülüyorsa sebep sıra dışı; gerekçe
            // metne ekleniyor. "İzinlerini kontrol edin" tek başına, izni zaten vermiş
            // sürücüyü Ayarlar'da doğru görünen bir ekrana bakarken bırakıyordu.
            ShowError($"Kameraya erişilemedi: {ex.Message}");
        }
    }

    /// <summary>
    /// Fotoğraf çekmek için gereken izinleri <b>MediaPicker'dan önce ve ayrı ayrı</b> alır.
    ///
    /// <para><b>Neden ayrı:</b> <see cref="MediaPicker.CapturePhotoAsync"/> izinleri kendisi
    /// de istiyor ama bütün sonuçları — hangi izin, hiç sorulmamış mı, reddedilmiş mi,
    /// sistemce kısıtlanmış mı — tek bir <see cref="PermissionException"/>'a indiriyor.
    /// Sürücüye gösterilecek mesaj her birinde farklı ve yalnızca bazılarında yapabileceği
    /// bir şey var.</para>
    /// </summary>
    private async Task<bool> EnsureCameraAsync()
    {
        if (!await EnsureAsync<Permissions.Camera>(
                "Kamera izni",
                "Teslim fotoğrafı çekmek için kamera izni gerekiyor."))
            return false;

        // iOS'ta MediaPicker, kamerayı açmadan önce galeriye ekleme iznini de şart koşuyor —
        // uygulama galeriye hiçbir şey yazmadığı hâlde (bkz. Info.plist /
        // NSPhotoLibraryAddUsageDescription). Sürücünün gördüğü ikinci istem bu; verilmezse
        // kamera hiç açılmıyor. Android'de böyle bir şart yok, orada istemek sürücüye
        // gereksiz bir depolama izni sordurmak olurdu.
        return DeviceInfo.Platform != DevicePlatform.iOS
               || await EnsureAsync<Permissions.PhotosAddOnly>(
                   "Fotoğraf izni",
                   "iOS, kamerayı açmak için \"Fotoğraflar'a ekleme\" iznini de istiyor. "
                   + "Galeriniz okunmaz ve galerinize hiçbir şey kaydedilmez.");
    }

    /// <summary>
    /// Tek bir izni sağlar; sağlanamıyorsa sürücüye ne yapacağını söyler.
    ///
    /// <para>Reddedilmiş izin uygulama içinden yeniden istenemiyor: sistem istemi bir daha
    /// göstermiyor. Tek yol Ayarlar, o yüzden düğme oraya götürüyor — "izinleri kontrol
    /// edin" demek, sürücüyü doğru göründüğü hâlde çalışmayan bir ekranda bırakıyordu.</para>
    /// </summary>
    private async Task<bool> EnsureAsync<TPermission>(string title, string message)
        where TPermission : Permissions.BasePermission, new()
    {
        PermissionStatus status;

        try
        {
            status = await Permissions.CheckStatusAsync<TPermission>();

            if (status is PermissionStatus.Unknown or PermissionStatus.Denied)
                status = await Permissions.RequestAsync<TPermission>();
        }
        catch (Exception e) when (e is FeatureNotSupportedException or PermissionException)
        {
            ShowError($"{title} alınamadı: {e.Message}");
            return false;
        }

        if (status == PermissionStatus.Granted) return true;

        if (status == PermissionStatus.Restricted)
        {
            ShowError($"{title}: bu cihazda kısıtlanmış. Ekran Süresi ya da kurum profili "
                      + "engelliyor olabilir.");
            return false;
        }

        if (await DisplayAlert(title, $"{message} Ayarlar'dan açabilirsiniz.", "Ayarları aç", "Kapat"))
            AppInfo.Current.ShowSettingsUI();

        return false;
    }

    private void OnRemovePhotoClicked(object? sender, EventArgs e)
    {
        _photo = null;
        PhotoPreview.Source = null;
        PhotoPreview.IsVisible = false;
        RemovePhotoButton.IsVisible = false;
        UpdateHint();
    }

    private async void OnSubmitClicked(object? sender, EventArgs e)
    {
        if (_busy || _task is not { } task) return;

        // Kanıt gerektiren işte boş form göndermek, kanıtsız bir teslim kaydı bırakırdı.
        if (task.PodRequired && _signature is null && _photo is null)
        {
            ShowError("Bu iş teslim kanıtı gerektiriyor. İmza alın ya da fotoğraf çekin.");
            return;
        }

        var label = ActivityLabels.For(_activityCode);
        if (!await DisplayAlert(label, $"{task.DisplayNumber} için \"{label}\" onaylıyor musunuz?", "Evet", "Vazgeç"))
            return;

        SetBusy(true);

        try
        {
            var remarks = RemarksEditor.Text?.Trim();

            if (_signature is { } signature)
            {
                var result = await _api.UploadProofAsync(
                    task.Id, new MemoryStream(signature), "imza.png", "signature", remarks);

                if (!result.Ok)
                {
                    ShowError(result.Error ?? "İmza yüklenemedi.");
                    return;
                }
            }

            if (_photo is { } photo)
            {
                var result = await _api.UploadProofAsync(
                    task.Id, new MemoryStream(photo), "teslim.jpg", "photo", remarks);

                if (!result.Ok)
                {
                    ShowError(result.Error ?? "Fotoğraf yüklenemedi.");
                    return;
                }
            }

            // Durum en son değişiyor: kanıtlar sunucuda, artık iş kapatılabilir.
            var (longitude, latitude) = await LocationReader.TryReadAsync();
            var activity = await _api.UpdateActivityAsync(
                task.Id, _activityCode, longitude, latitude, remarks: remarks);

            if (!activity.Ok)
            {
                ShowError(activity.Error ?? "İşlem tamamlanamadı.");
                return;
            }

            await Shell.Current.GoToAsync("//tasks");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void UpdateHint()
    {
        if (_task is not { } task) return;

        HintLabel.Text = task.PodRequired switch
        {
            true when _signature is null && _photo is null => "Bu iş teslim kanıtı gerektiriyor.",
            true => "Kanıt hazır.",
            _ => "Bu iş için kanıt zorunlu değil.",
        };
    }

    private void ShowError(string message)
    {
        ErrorLabel.Text = message;
        ErrorPanel.IsVisible = true;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        SubmitButton.IsEnabled = !busy;
        SubmitButton.Text = busy ? "Gönderiliyor…" : ActivityLabels.For(_activityCode);

        if (busy) ErrorPanel.IsVisible = false;
    }
}

using System.Collections.ObjectModel;
using Rota.Mobile.Controls;
using Rota.Mobile.Services;

namespace Rota.Mobile.Pages;

public partial class TasksPage : ContentPage
{
    /// <summary>
    /// Sürücünün seçebileceği durumlar. Sunucunun kabul ettiği kodlar bunlar; ekranda
    /// Türkçe karşılıkları görünüyor. "assigned" listede yok: onu dispeç atıyor,
    /// sürücünün kendini atanmış ilan etmesi anlamsız.
    /// </summary>
    private static readonly (string Code, string Label)[] SelectableStatuses =
    [
        ("available", "Müsait"),
        ("driving", "Direksiyonda"),
        ("resting", "Molada"),
        ("off-duty", "Görev dışı"),
    ];

    private readonly DriverApi _api;
    private readonly DriverSession _session;
    private readonly LocationReporter _location;
    private readonly LocationConsent _consent;
    private readonly ObservableCollection<DriverTask> _tasks = [];

    private bool _loading;

    /// <summary>Süre dolduğu için uyarı gösterildi; durum düzelene kadar tekrarlanmıyor.</summary>
    private bool _blockWarned;

    /// <summary>
    /// Uyarı çubuğuna dokunulduğunda doğrudan Ayarlar açılsın mı.
    ///
    /// <para>Çubuk üç durumu anlatıyor ve üçünün çaresi aynı değil: konum kapalıysa açıklama
    /// yeniden gösterilebiliyor, ama bildirim izni bir kez reddedildikten sonra uygulama içinden
    /// istenemiyor — sistem istemi bir daha göstermiyor. Orada <see cref="LocationConsent.Reset"/>
    /// çağırmak, dokunulduğunda hiçbir şey olmayan bir çubuk bırakırdı.</para>
    /// </summary>
    private bool _barOpensSettings;

    public TasksPage(DriverApi api, DriverSession session, LocationReporter location, LocationConsent consent)
    {
        InitializeComponent();

        _api = api;
        _session = session;
        _location = location;
        _consent = consent;
        TaskList.ItemsSource = _tasks;

        this.Constrain(Root, ContentColumn.Width);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // Her dönüşte tazeleniyor: sürücü bir işi tamamlayıp geri geldiğinde liste
        // eski hâlini göstermemeli.
        ShowProfile();
        await LoadAsync();

        // Konum bildirimi görev listesiyle birlikte başlıyor: sürücü giriş yaptıysa
        // vardiyadadır. İzin yoksa önce açıklama ekranı çıkıyor; reddedilirse sessizce
        // kapalı kalıyor — her açılışta yeniden sormak, reddeden sürücüyü uygulamadan
        // soğuturdu. Geri dönüş yolu aşağıdaki uyarı çubuğu.
        await _location.StartAsync();
        await ShowLocationStateAsync();

        // Her dönüşte tazeleniyor: sürücü sohbetten çıkıp geldiğinde rozet sıfırlanmış
        // olmalı, dispeç yeni yazdıysa görünmeli.
        await RefreshUnreadAsync();

        // Süre sürekli işliyor: sürücü ekrana her döndüğünde kalan süre değişmiş olur.
        await RefreshHoursAsync();

        // Uygulama sürdürüldüğünde OnAppearing çalışmıyor — Ayarlar'dan izni değiştirip
        // dönen sürücü, eski uyarıyla baş başa kalıyordu. Çift kayıt olmasın diye önce
        // çıkarılıyor.
        if (Window is { } window)
        {
            window.Resumed -= OnWindowResumed;
            window.Resumed += OnWindowResumed;
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();

        if (Window is { } window) window.Resumed -= OnWindowResumed;
    }

    private async void OnWindowResumed(object? sender, EventArgs e)
    {
        // İzin dışarıda değişmiş olabilir: takip yeniden kuruluyor, ekran ona göre tazeleniyor.
        await _location.StartAsync();
        await ShowLocationStateAsync();
        await RefreshUnreadAsync();
        await RefreshHoursAsync();
    }

    /// <summary>
    /// Okunmamış mesaj rozeti.
    ///
    /// <para>Push bildirimi yok; sürücünün kendisine mesaj geldiğini fark etmesinin tek yolu
    /// bu rozet. Sayı ayrı ve hafif bir uçtan geliyor — rozet için mesajların tamamını
    /// çekmek her ekran açılışında gereksiz bir yük olurdu.</para>
    /// </summary>
    private async Task RefreshUnreadAsync()
    {
        var count = await _api.GetUnreadCountAsync();

        UnreadBadge.IsVisible = count > 0;
        UnreadLabel.Text = count > 9 ? "9+" : count.ToString();
    }

    private async void OnChatClicked(object? sender, EventArgs e) =>
        await Shell.Current.GoToAsync(nameof(ChatPage));

    /// <summary>
    /// Konum durumunu gösterir. İki eksiklik ayrı ayrı anlatılıyor: konumun tamamen kapalı
    /// olması ile yalnızca arka planın kapalı olması, sürücü için farklı sonuçlar doğuruyor.
    ///
    /// <para>Arka planı ayrıca söylemek şart: izin verilmiş sayan bir sürücü telefonu cebine
    /// koyduğunda haritada donuyor ve bunu ne o ne de dispeç fark ediyor — sessiz kalmak,
    /// dispeçin var olmayan bir veriye güvenmesi demek.</para>
    /// </summary>
    private async Task ShowLocationStateAsync()
    {
        _barOpensSettings = false;

        // Sistemin cevabı soruluyor, uygulamanın hafızası değil.
        //
        // Önce LocationConsent.IsRefused'a bakıyordu ve bu iOS'ta artık hiç dolmuyor: orada
        // açıklama ekranının "Şimdi değil" düğmesi kalktı (App Store 5.1.1(iv)), ret yalnızca
        // sistem isteminde veriliyor. Uygulamanın hafızasına bakan çubuk, izni sistem
        // isteminde reddeden sürücüye hiç görünmezdi — konum kapalı, dispeç onu haritada
        // göremiyor ve ekranda bunu söyleyen tek işaret yok.
        if (!await LocationConsent.IsGrantedAsync())
        {
            LocationOffTitle.Text = "Konum paylaşımı kapalı";
            LocationOffDetail.Text = "Dispeç sizi haritada göremiyor.";
            LocationOffBar.IsVisible = true;
            return;
        }

        // Sistemin o anki cevabı soruluyor, önbellekteki değer değil. LocationConsent.HasBackground
        // yalnızca izin akışı çalıştığında güncelleniyor; kullanıcı izni Ayarlar'dan değiştirip
        // döndüğünde eskimiş oluyordu ve uyarı, izin verilmiş olmasına rağmen ekranda kalıyordu.
        //
        // iOS'ta bu uyarı hiç çıkmıyor: arka plan takibi kaldırıldığı için (Guideline 2.5.4,
        // bkz. BackgroundLocation) verilmemiş bir izinden söz etmek olurdu — sürücüyü hiçbir
        // yerde açamayacağı bir ayarı aramaya gönderen, kalıcı bir uyarı çubuğu.
        if (BackgroundLocation.IsSupported
            && _location.IsRunning && !await LocationConsent.IsBackgroundGrantedAsync())
        {
            LocationOffTitle.Text = "Arka planda takip kapalı";
            LocationOffDetail.Text = "Uygulamayı kapattığınızda dispeç sizi göremez.";
            LocationOffBar.IsVisible = true;
            return;
        }

        // Bildirim izni yoksa takip sürüyor ama sürücünün onu görebileceği tek işaret kayboluyor:
        // ön plan servisinin kalıcı bildirimi gölgeye hiç düşmüyor. Konum gönderilirken bunun
        // sessiz kalması, uygulamanın açıklama ekranında verdiği sözün tersi.
        if (_location.IsRunning && !await LocationConsent.IsNotificationGrantedAsync())
        {
            LocationOffTitle.Text = "Takip bildirimi kapalı";
            LocationOffDetail.Text = "Konumunuz gönderiliyor ama bunu bildirimde göremiyorsunuz.";
            LocationOffBar.IsVisible = true;
            _barOpensSettings = true;
            return;
        }

        LocationOffBar.IsVisible = false;
    }

    private async void OnEnableLocationTapped(object? sender, TappedEventArgs e)
    {
        // Bildirim izni: sistem istemi reddedildikten sonra bir daha göstermiyor, yani tek yol
        // Ayarlar. Aşağıdaki akış konum için yazıldı ve burada dokunuşu boşa çıkarırdı.
        if (_barOpensSettings)
        {
            AppInfo.Current.ShowSettingsUI();
            return;
        }

        // Cevap unutuluyor ve açıklama yeniden gösteriliyor. Doğrudan sistem iznini istemek
        // daha kısa olurdu ama açıklamayı atlardı — ve iznin açıklamadan sonra istenmesi,
        // bu ekranın var olma sebebi.
        _consent.Reset();

        await _location.StartAsync();
        await ShowLocationStateAsync();

        // Uyarı hâlâ duruyorsa istem hiç görünmemiş demektir. Reset() uygulamanın hafızasını
        // siliyor ama sistemin kararını değiştirmiyor: iOS "Her zaman" iznini bir kez
        // reddedildikten sonra bir daha sormuyor, Android'de de arka plan izni ayarlardan
        // veriliyor. Bu adım olmadan düğme sürücü açısından ölüydü — dokunuyor, hiçbir şey
        // olmuyordu.
        if (!LocationOffBar.IsVisible) return;

        var open = await DisplayAlertAsync(
            "İzin ayarlardan verilebilir",
            "Sistem bu izni uygulama içinden bir kez sorduktan sonra yeniden sormuyor. "
            + "Ayarları açıp konum iznini güncelleyebilirsiniz.",
            "Ayarları aç", "Şimdi değil");

        if (open) AppInfo.Current.ShowSettingsUI();
    }

    private void ShowProfile()
    {
        if (_session.Profile is not { } profile) return;

        DriverLabel.Text = profile.Name;
        StatusLabel.Text = profile.StatusLabel;
        StatusDot.Color = StatusColor(profile.Status);

        VehicleLabel.Text = string.IsNullOrWhiteSpace(profile.VehicleName)
            ? "Araç atanmadı"
            : profile.VehicleName;
    }

    private async Task LoadAsync()
    {
        if (_loading) return;

        _loading = true;

        try
        {
            var tasks = await _api.GetTasksAsync();

            if (tasks is null)
            {
                // Liste çevrimdışıyken de, yönetici parolayı sıfırladığında da boş dönüyor.
                // İkincisinde "bağlantınızı kontrol edin" demek sürücüyü kapsama aramaya
                // gönderirdi; profil tazelenip hangisi olduğuna bakılıyor.
                if (await _session.RestoreAsync() && _session.Profile?.MustChangePassword == true)
                {
                    await Shell.Current.GoToAsync("//password");
                    return;
                }

                // Boş liste ile "yüklenemedi" farklı şeyler. Aynı ekranı göstermek,
                // sürücüye işi olmadığını düşündürüp bekletirdi.
                EmptyTitle.Text = "Görevler yüklenemedi";
                EmptyDetail.Text = "Sunucuya ulaşılamadı. Bağlantınızı kontrol edip aşağı çekerek yenileyin.";
                _tasks.Clear();
                return;
            }

            EmptyTitle.Text = "Bekleyen işiniz yok";
            EmptyDetail.Text = "Size iş atandığında burada görünecek. Aşağı çekerek yenileyebilirsiniz.";

            _tasks.Clear();
            foreach (var task in tasks) _tasks.Add(task);

            ShowTripBar(tasks);
        }
        finally
        {
            _loading = false;
            Refresher.IsRefreshing = false;
        }
    }

    /// <summary>
    /// Sefer kısayolunu görev listesinden türetir — ayrı bir istek atmadan.
    ///
    /// <para>İşler zaten sefer numarasını taşıyor; sırf çubuğu kurmak için ikinci bir çağrı
    /// yapmak, kapsama dışında bekleyen sürücüyü bir istek daha bekletirdi. Sefere bağlı iş
    /// yoksa çubuk hiç görünmüyor: boş bir ekrana götüren düğme, sürücüye olmayan bir plan
    /// vaat ederdi.</para>
    /// </summary>
    private void ShowTripBar(IReadOnlyList<DriverTask> tasks)
    {
        var planned = tasks.Where(t => t.ManifestPublicId is { Length: > 0 }).ToList();

        if (planned.Count == 0)
        {
            TripBar.IsVisible = false;
            return;
        }

        TripBar.IsVisible = true;
        TripBarDetail.Text = $"{planned.Count} iş · alım durakları dâhil";
    }

    private async void OnTripTapped(object? sender, TappedEventArgs e) =>
        await Shell.Current.GoToAsync(nameof(TripPage));

    /// <summary>
    /// Sürücünün kendi AETR süresini gösterir.
    ///
    /// <para>Ulaşılamazsa çubuk gizleniyor: süre ikincil bir bilgi, yokluğu görev
    /// listesini kullanılamaz hâle getirmemeli. Yanlış bir sayı göstermektense hiç
    /// göstermemek doğru — sürücü o sayıya güvenip yola çıkıyor.</para>
    /// </summary>
    private async Task RefreshHoursAsync()
    {
        var hours = await _api.GetHoursAsync();

        if (hours is null)
        {
            HoursBar.IsVisible = false;
            return;
        }

        HoursTitle.Text = hours.Headline;
        HoursDetail.Text = hours.Detail;

        HoursTitle.TextColor = hours.IsBlocking && !hours.IsResolving
            ? ThemeColor("Error", "ErrorOnDark")
            : hours.IsWarning || hours.IsResolving
                // Açık zeminde düz amber yazı 3,2:1 kalıyordu; koyu tonu okunuyor.
                ? ThemeColor("WarningStrong", "WarningOnDark")
                : ThemeColor("Success", "SuccessOnDark");

        HoursBar.IsVisible = true;

        await WarnIfBlockedAsync(hours);
    }

    /// <summary>
    /// Süresi dolan sürücüyü bir kez uyarır ve molaya geçmeyi önerir.
    ///
    /// <para>Uyarı her tazelemede değil, yalnızca durum "sürülemez"e <b>döndüğünde</b>
    /// çıkıyor. Her açılışta tekrarlansaydı sürücü onu kapatmayı refleks hâline getirir
    /// ve gerçekten önemli olduğu anda da okumadan kapatırdı.</para>
    ///
    /// <para><b>Molada olan sürücüye hiç çıkmıyor.</b> Mola 45 dakika dolana kadar engel
    /// sürüyor — kural bu — ama o süre boyunca "molaya geç" diye sormak, sürücüyü zaten
    /// yaptığı şeyi yapmaya çağırmak demek. Sürücü çıkış yapıp yeniden girdiğinde de aynı
    /// uyarıyla karşılaşıyor ve molasının kaydedilmediğini sanıyordu; sayaç artık üstteki
    /// çubukta işliyor.</para>
    /// </summary>
    private async Task WarnIfBlockedAsync(DriverHours hours)
    {
        if (!hours.IsBlocking)
        {
            _blockWarned = false;
            return;
        }

        // Sürücünün kendi durumu da sayılıyor, yalnızca sunucunun mola alanı değil: alan yeni
        // ve güncellenmemiş bir sunucuda sıfır geliyor. Az önce kendini "Molada" ilan etmiş
        // sürücüye aynı soruyu sormamak için beyanı zaten yeterli — "görev dışı" da öyle,
        // takograf karşılığı ikisinde de dinlenme.
        if (hours.IsResting || _session.Profile?.Status is "resting" or "off-duty" || _blockWarned)
            return;

        _blockWarned = true;

        var rest = await DisplayAlertAsync(
            "Sürüşe devam edilemez",
            hours.BlockReason ?? "Çalışma süreniz doldu.",
            "Molaya geç", "Kapat");

        if (!rest) return;

        if ((await _api.SetStatusAsync("resting")).Ok)
        {
            await _session.RestoreAsync();
            ShowProfile();
            await RefreshHoursAsync();
        }
    }

    private static Color ThemeColor(string light, string dark)
    {
        var key = Application.Current?.RequestedTheme == AppTheme.Dark ? dark : light;

        return Application.Current?.Resources.TryGetValue(key, out var color) == true
            ? (Color)color
            : Colors.Gray;
    }

    private async void OnRefreshing(object? sender, EventArgs e) => await LoadAsync();

    private async void OnTaskTapped(object? sender, TappedEventArgs e)
    {
        if ((sender as BindableObject)?.BindingContext is not DriverTask task) return;

        await Shell.Current.GoToAsync(nameof(TaskDetailPage), new Dictionary<string, object>
        {
            [nameof(TaskDetailPage.Task)] = task,
        });
    }

    private async void OnChangeStatusClicked(object? sender, EventArgs e)
    {
        var labels = SelectableStatuses.Select(s => s.Label).ToArray();
        var chosen = await DisplayActionSheet("Durumunuz", "Vazgeç", null, labels);

        if (string.IsNullOrWhiteSpace(chosen) || chosen == "Vazgeç") return;

        var status = SelectableStatuses.FirstOrDefault(s => s.Label == chosen);
        if (status.Code is null) return;

        StatusButton.IsEnabled = false;

        try
        {
            var result = await _api.SetStatusAsync(status.Code);

            if (!result.Ok)
            {
                await DisplayAlert("Durum değişmedi", result.Error ?? "Tekrar deneyin.", "Tamam");
                return;
            }

            // Sunucudan tazeleniyor: yerelde göstermek, sunucu farklı bir şey kaydettiyse
            // ekranı yalancı yapardı.
            await _session.RestoreAsync();
            ShowProfile();

            // Durum değişimi artık çalışma-dinlenme kaydı üretiyor; süre göstergesi de
            // aynı anda değişmeli, yoksa sürücü molaya geçtiği hâlde eski sayıyı görür.
            await RefreshHoursAsync();
        }
        finally
        {
            StatusButton.IsEnabled = true;
        }
    }

    private async void OnSignOutClicked(object? sender, EventArgs e)
    {
        if (!await DisplayAlert("Çıkış", "Oturumu kapatmak istiyor musunuz?", "Çıkış yap", "Vazgeç"))
            return;

        await _session.SignOutAsync();
        await Shell.Current.GoToAsync("//login");
    }

    private static Color StatusColor(string status)
    {
        var key = status switch
        {
            "available" => "Success",
            "driving" => "Info",
            "resting" => "Warning",
            "off-duty" or "inactive" => "Secondary",
            _ => "Secondary",
        };

        return Application.Current?.Resources.TryGetValue(key, out var color) == true
            ? (Color)color
            : Colors.Gray;
    }
}

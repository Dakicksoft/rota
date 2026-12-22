using Rota.Mobile.Controls;
using Rota.Mobile.Services;

namespace Rota.Mobile.Pages;

public partial class LoginPage : ContentPage
{
    private readonly DriverSession _session;
    private bool _busy;

    public LoginPage(DriverSession session)
    {
        InitializeComponent();
        KeyboardLift.Attach(FormColumn, EmailEntry, PasswordEntry);
        _session = session;

        // iPad'de form ekranın tamamına yayılmasın.
        this.Constrain(FormColumn, ContentColumn.Form);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        // Saklanan oturum varsa giriş ekranı hiç görünmüyor. Sürücü vardiya başında bir
        // kez giriyor; her açılışta parola sormak, eldivenli elle telefon başında
        // beklemek demekti.
        SetBusy(true);

        try
        {
            if (await _session.RestoreAsync())
                await GoToStartAsync();
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void OnEmailCompleted(object? sender, EventArgs e) => PasswordEntry.Focus();

    /// <summary>
    /// Odaklanılan alanın kenarlığını belirginleştirir. Güneş altında ve araç içinde
    /// yanıp sönen imleç tek başına yetmiyor; kullanıcı hangi alana yazdığını
    /// görebilmeli.
    /// </summary>
    private void OnFieldFocused(object? sender, FocusEventArgs e) => SetFieldFocus(sender, true);

    private void OnFieldUnfocused(object? sender, FocusEventArgs e) => SetFieldFocus(sender, false);

    private void SetFieldFocus(object? sender, bool focused)
    {
        if ((sender as Element)?.Parent is not Border field) return;

        // Renk uygulama sözlüğünden alınıyor: sayfanın kendi Resources'ı boş ve
        // ResourceDictionary.TryGetValue üst öğelere bakmıyor — buradan okumaya
        // çalışmak odak durumunu hiç göstermemek olurdu.
        field.Stroke = focused && Application.Current?.Resources.TryGetValue("Accent", out var accent) == true
            ? (Color)accent
            : Colors.Transparent;
    }

    private async void OnSignInClicked(object? sender, EventArgs e)
    {
        if (_busy) return;
        KeyboardLift.Dismiss(EmailEntry, PasswordEntry);

        var email = EmailEntry.Text?.Trim() ?? "";
        var password = PasswordEntry.Text ?? "";

        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
        {
            ShowError("E-posta ve parolanızı girin.");
            return;
        }

        SetBusy(true);

        try
        {
            var result = await _session.SignInAsync(email, password);

            if (!result.Ok)
            {
                ShowError(result.Error ?? "Giriş yapılamadı.");
                return;
            }

            // Parola bellekte kalmasın: giriş ekranı geri gelirse alan boş olmalı.
            PasswordEntry.Text = "";

            await GoToStartAsync();
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>
    /// Girişten sonra açılacak ekran. Hesap hâlâ geçici parolayla açıksa görev listesi
    /// değil parola ekranı: sunucu o durumda görev uçlarını zaten reddediyor ve sürücü
    /// boş bir listeyle "işim yok" sanırdı.
    /// </summary>
    private Task GoToStartAsync() =>
        Shell.Current.GoToAsync(_session.Profile?.MustChangePassword == true ? "//password" : "//tasks");

    private void ShowError(string message)
    {
        ErrorLabel.Text = message;
        ErrorPanel.IsVisible = true;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Busy.IsVisible = busy;
        Busy.IsRunning = busy;
        SignInButton.IsEnabled = !busy;
        SignInButton.Text = busy ? "Giriş yapılıyor…" : "Giriş yap";

        // Yeni denemede eski hata duruyorsa kullanıcı hangi denemeye ait olduğunu bilemez.
        if (busy) ErrorPanel.IsVisible = false;
    }
}

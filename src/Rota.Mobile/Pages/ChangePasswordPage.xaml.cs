using Rota.Mobile.Controls;
using Rota.Mobile.Services;

namespace Rota.Mobile.Pages;

/// <summary>
/// Geçici parolayla açılan hesapta ilk giriş ekranı.
///
/// <para>Kilit sunucuda: bu ekran atlansa da <c>/driver/v1</c> uçları 403 döndürüyor.
/// Buradaki iş yalnızca sürücüye ne yapması gerektiğini anlatmak.</para>
/// </summary>
public partial class ChangePasswordPage : ContentPage
{
    private readonly DriverSession _session;
    private bool _busy;

    public ChangePasswordPage(DriverSession session)
    {
        InitializeComponent();
        KeyboardLift.Attach(FormGrid, CurrentEntry, NewEntry, ConfirmEntry);
        _session = session;

        // Giriş ekranıyla aynı sınır: iPad'de üç parola alanı ekran boyunca gerilmesin.
        this.Constrain(FormColumn, ContentColumn.Form);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        // Ekran yeniden açıldığında eski değerler durmasın: parola alanları geçmiş bir
        // denemenin kalıntısıyla dolu gelirse sürücü neyi yazdığını göremez.
        CurrentEntry.Text = "";
        NewEntry.Text = "";
        ConfirmEntry.Text = "";
        ErrorPanel.IsVisible = false;
    }

    /// <summary>
    /// Donanım geri tuşu bu ekranı kapatamıyor: arkasında yalnızca sunucunun reddettiği
    /// bir görev listesi var ve sürücü boş bir ekranda kalırdı.
    /// </summary>
    protected override bool OnBackButtonPressed() => true;

    private void OnCurrentCompleted(object? sender, EventArgs e) => NewEntry.Focus();

    private void OnNewCompleted(object? sender, EventArgs e) => ConfirmEntry.Focus();

    private void OnFieldFocused(object? sender, FocusEventArgs e) => SetFieldFocus(sender, true);

    private void OnFieldUnfocused(object? sender, FocusEventArgs e) => SetFieldFocus(sender, false);

    private void SetFieldFocus(object? sender, bool focused)
    {
        if ((sender as Element)?.Parent is not Border field) return;

        field.Stroke = focused && Application.Current?.Resources.TryGetValue("Accent", out var accent) == true
            ? (Color)accent
            : Colors.Transparent;
    }

    private async void OnSaveClicked(object? sender, EventArgs e)
    {
        if (_busy) return;
        KeyboardLift.Dismiss(CurrentEntry, NewEntry, ConfirmEntry);

        var current = CurrentEntry.Text ?? "";
        var next = NewEntry.Text ?? "";
        var confirm = ConfirmEntry.Text ?? "";

        if (string.IsNullOrEmpty(current) || string.IsNullOrEmpty(next))
        {
            ShowError("Geçici parolanızı ve yeni parolanızı girin.");
            return;
        }

        // Tekrar denetimi burada yapılıyor: sunucu iki alanı görmüyor ve yanlış yazılmış
        // bir parola ancak bir sonraki girişte, sürücü sahadayken ortaya çıkardı.
        if (!string.Equals(next, confirm, StringComparison.Ordinal))
        {
            ShowError("Yeni parolanız iki alanda aynı değil.");
            return;
        }

        SetBusy(true);

        try
        {
            var result = await _session.ChangePasswordAsync(current, next);

            if (!result.Ok)
            {
                ShowError(result.Error ?? "Parola değiştirilemedi.");
                return;
            }

            CurrentEntry.Text = "";
            NewEntry.Text = "";
            ConfirmEntry.Text = "";

            await Shell.Current.GoToAsync("//tasks");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnSignOutClicked(object? sender, EventArgs e)
    {
        await _session.SignOutAsync();
        await Shell.Current.GoToAsync("//login");
    }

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
        SaveButton.IsEnabled = !busy;
        SignOutButton.IsEnabled = !busy;
        SaveButton.Text = busy ? "Kaydediliyor…" : "Parolamı kaydet";

        if (busy) ErrorPanel.IsVisible = false;
    }
}

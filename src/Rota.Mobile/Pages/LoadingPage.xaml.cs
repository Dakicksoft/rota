using System.Collections.ObjectModel;
using Rota.Mobile.Services;

namespace Rota.Mobile.Pages;

/// <summary>
/// Seferin yükleme adımları ve yüklendi işareti. Her dokunuş sunucuya gider; yanıt güncel
/// planı getirir, liste ondan yeniden kurulur (başka bir cihazdan yapılan işaretler de gelir).
/// </summary>
public partial class LoadingPage : ContentPage
{
    private readonly DriverApi _api;
    private readonly ObservableCollection<DriverLoadingStep> _steps = [];

    private DriverLoadPlan? _plan;
    private bool _busy;

    public LoadingPage(DriverApi api)
    {
        InitializeComponent();

        _api = api;
        StepList.ItemsSource = _steps;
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
        if (_busy) return;
        _busy = true;

        try { Show(await _api.GetLoadPlanAsync()); }
        finally { _busy = false; }
    }

    private async void OnStepClicked(object? sender, EventArgs e)
    {
        if (_busy || _plan is null) return;
        if ((sender as BindableObject)?.BindingContext is not DriverLoadingStep step) return;

        _busy = true;
        try
        {
            var (plan, error) = await _api.SetLoadedAsync(_plan.PlanId, step.ItemIds, !step.IsLoaded);
            if (plan is null)
            {
                await DisplayAlert("Yükleme", error ?? "Yükleme durumu kaydedilemedi.", "Tamam");
                return;
            }

            Show(plan);
        }
        finally { _busy = false; }
    }

    private void Show(DriverLoadPlan? plan)
    {
        _plan = plan;

        _steps.Clear();
        foreach (var step in plan?.Steps ?? []) _steps.Add(step);

        if (plan is null)
        {
            HeaderCard.IsVisible = false;
            return;
        }

        HeaderCard.IsVisible = true;
        PlanLabel.Text = $"{plan.Name} · {plan.Steps.Count} adım";
        LoadProgress.Progress = plan.Progress;
        ProgressLabel.Text = plan.ProgressLabel;
        NextLabel.Text = plan.NextStep is { } next
            ? $"Sıradaki: adım {next.Number} — {next.Title}"
            : "Tüm adımlar kasada.";
    }
}

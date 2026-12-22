using Rota.Mobile.Pages;

namespace Rota.Mobile;

public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();

        // Detay sayfası Shell ağacında değil: listeden itiliyor ve geri tuşuyla
        // kapanıyor. Sekme olarak durması, sürücüye "hangi görev" sorusunu
        // cevaplanmadan bir sayfa göstermek olurdu.
        Routing.RegisterRoute(nameof(TaskDetailPage), typeof(TaskDetailPage));
        Routing.RegisterRoute(nameof(TripPage), typeof(TripPage));
        Routing.RegisterRoute(nameof(LoadingPage), typeof(LoadingPage));
        Routing.RegisterRoute(nameof(ProofPage), typeof(ProofPage));
        Routing.RegisterRoute(nameof(ScannerPage), typeof(ScannerPage));
        Routing.RegisterRoute(nameof(ChatPage), typeof(ChatPage));
    }
}

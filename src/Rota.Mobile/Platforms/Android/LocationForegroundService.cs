using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using AndroidX.Core.App;

namespace Rota.Mobile;

/// <summary>
/// Konum bildirimi sürerken süreci ayakta tutan ön plan servisi.
///
/// <para><b>Neden gerekiyor:</b> Android, arka plana alınan bir uygulamanın zamanlayıcılarını
/// kısa sürede askıya alıyor ve süreci istediği anda öldürebiliyor. Servis olmadan
/// <see cref="Services.LocationReporter"/>'ın döngüsü sürücü telefonu cebine koyduğunda
/// duruyordu — dispeç için "canlı" harita, yalnızca uygulamayı açık tutmayı hatırlayan
/// sürücülerin haritası demekti.</para>
///
/// <para><b>Konumu bu servis okumuyor.</b> Tek işi süreci yaşatmak; okuma ve gönderme
/// <see cref="Services.LocationReporter"/>'da kalıyor. Döngüyü buraya taşımak, ön planda ve
/// arka planda iki ayrı kod yolu bırakırdı ve yalnızca birinin test edildiği hâl kaçınılmazdı.</para>
///
/// <para><b>Bildirim kaldırılamaz (<c>SetOngoing</c>).</b> Sürücü, takibin açık olduğunu her an
/// görebilmeli: gizlenebilir bir bildirim, arka planda konum toplayan bir uygulamayı görünmez
/// yapardı. Politikanın istediği de, doğru olan da bu.</para>
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeLocation)]
public sealed class LocationForegroundService : Service
{
    private const string ChannelId = "rota-location";
    private const int NotificationId = 4071;

    /// <summary>Servisi başlatır. Zaten çalışıyorsa Android çağrıyı tekrar eder, zararsız.</summary>
    public static void Start(Context context)
    {
        var intent = new Intent(context, typeof(LocationForegroundService));

        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            context.StartForegroundService(intent);
        else
            context.StartService(intent);
    }

    public static void Stop(Context context) =>
        context.StopService(new Intent(context, typeof(LocationForegroundService)));

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        CreateChannel();

        if (OperatingSystem.IsAndroidVersionAtLeast(29))
            StartForeground(NotificationId, BuildNotification(), ForegroundService.TypeLocation);
        else
            StartForeground(NotificationId, BuildNotification());

        // Sticky: sistem bellek baskısıyla servisi öldürürse geri getirsin. Intent tekrar
        // edilmiyor çünkü taşıdığı bir veri yok — servisin durumu yalnızca "çalışıyor".
        return StartCommandResult.Sticky;
    }

    private void CreateChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;

        // Low: bildirim görünür ama ses çıkarmaz ve ekranı yakmaz. Vardiya boyunca duran
        // bir bildirimin her güncellemede titretmesi, sürücünün onu kapatma yolu aramasına
        // yol açardı — ve kapatmanın tek yolu takibi kapatmak.
        var channel = new NotificationChannel(ChannelId, "Vardiya konumu", NotificationImportance.Low)
        {
            Description = "Vardiya sırasında konumunuzun dispeçe iletildiğini gösterir.",
        };

        ((NotificationManager?)GetSystemService(NotificationService))?.CreateNotificationChannel(channel);
    }

    private Notification BuildNotification()
    {
        // Bildirime dokunulduğunda uygulama açılıyor: sürücünün "bu ne?" sorusunun cevabı,
        // açıklamayı taşıyan ekranın kendisi.
        var pending = PendingIntent.GetActivity(
            this, 0, new Intent(this, typeof(MainActivity)),
            PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);

        // Zincir kurulmuyor: AndroidX bağlamalarında her adım nullable dönüyor (gerçekte
        // builder kendini veriyor) ve zincirlenmiş hâli altı ayrı null uyarısı üretiyordu.
        var builder = new NotificationCompat.Builder(this, ChannelId);

        builder.SetContentTitle("Vardiya açık");
        builder.SetContentText("Konumunuz dispeçe iletiliyor.");

        // global:: şart — uygulamanın üretilen Rota.Mobile.Resource sınıfı, buradaki sade
        // "Android.Resource"u gölgeliyor ve derleyici sistem çekmecesini bulamıyor.
        //
        // Sistem çekmecesi kullanılıyor: bildirim küçük simgesi API 21'den beri beyaz silüet
        // olarak çiziliyor, uygulama ikonunu koymak onu beyaz bir lekeye çevirirdi.
        builder.SetSmallIcon(global::Android.Resource.Drawable.IcMenuMyLocation);

        builder.SetPriority(NotificationCompat.PriorityLow);
        builder.SetOngoing(true);
        builder.SetContentIntent(pending);

        return builder.Build()!;
    }
}

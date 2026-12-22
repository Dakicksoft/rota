using Rota.Application.Features.Analytics.GetSetupStatus;

namespace Rota.Tests.ClientApp;

/// <summary>
/// Kurulum kartının görünürlük ve ilerleme kuralı.
///
/// <para>Kart yalnızca kurulum yarım kaldığında görünüyor. Sayım yanlış olursa iki
/// yönde de kötü: eksik sayarsa kurulumu bitmiş şirkete kalıcı bir "devam edin"
/// kartı gösterilir, fazla sayarsa yeni şirket rehbersiz kalır.</para>
/// </summary>
[TestFixture]
public sealed class SetupStatusTests
{
    [Test]
    public void Hicbir_adim_yapilmadiysa_sifir()
    {
        var status = new SetupStatusDto(false, false, false, false, false);

        Assert.Multiple(() =>
        {
            Assert.That(status.CompletedSteps, Is.Zero);
            Assert.That(status.IsComplete, Is.False);
        });
    }

    [Test]
    public void Bes_adimin_hepsi_yapildiysa_kurulum_bitmis_sayiliyor()
    {
        var status = new SetupStatusDto(true, true, true, true, true);

        Assert.Multiple(() =>
        {
            Assert.That(status.CompletedSteps, Is.EqualTo(status.TotalSteps));
            Assert.That(status.IsComplete, Is.True);
        });
    }

    [Test]
    public void Tek_adim_eksikse_kurulum_bitmemis_sayiliyor()
    {
        // En sinsi durum: dördü tamam, sipariş yok. Kart burada kaybolursa
        // kullanıcı son adımı hiç görmeden panelde kalır.
        var status = new SetupStatusDto(true, true, true, true, HasOrder: false);

        Assert.Multiple(() =>
        {
            Assert.That(status.CompletedSteps, Is.EqualTo(4));
            Assert.That(status.IsComplete, Is.False);
        });
    }

    [Test]
    public void Her_adim_ilerlemeye_bir_ekliyor()
    {
        // Adımlar birbirinden bağımsız sayılıyor: hiçbiri diğerini gerektirmiyor,
        // kullanıcı sırayı istediği gibi kurabilir.
        Assert.Multiple(() =>
        {
            Assert.That(new SetupStatusDto(true, false, false, false, false).CompletedSteps, Is.EqualTo(1));
            Assert.That(new SetupStatusDto(false, true, false, false, false).CompletedSteps, Is.EqualTo(1));
            Assert.That(new SetupStatusDto(false, false, true, false, false).CompletedSteps, Is.EqualTo(1));
            Assert.That(new SetupStatusDto(false, false, false, true, false).CompletedSteps, Is.EqualTo(1));
            Assert.That(new SetupStatusDto(false, false, false, false, true).CompletedSteps, Is.EqualTo(1));
        });
    }
}

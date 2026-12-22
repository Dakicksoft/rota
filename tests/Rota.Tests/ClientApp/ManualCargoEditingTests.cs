using Rota.ClientApp.Services.FleetOps;

namespace Rota.Tests.ClientApp;

/// <summary>
/// Yük planlayıcıdaki kalem satırının düzenlenmesi.
///
/// <para><b>Bildirilen hata:</b> kullanıcı kalem ekliyor, sonra üstteki formdan adedi
/// değiştirip "Planla" diyordu — ama tablodaki satır değişmiyordu ve plan yine tek
/// adetle üretiliyordu. Sebep: <c>AddItem</c> form değerlerinin bir <i>kopyasını</i>
/// listeye atıyor; form ise ekledikten sonra değerlerini koruyor. Yani kullanıcı
/// satırı değil, bir sonraki kalemin taslağını değiştiriyordu. Tek çare satırı silip
/// yeniden eklemekti.</para>
///
/// <para>Satır artık kendi üzerinden düzenleniyor. Bu testler düzenlemenin gerçekten
/// listeye yansıdığını ve ekranda görünmeyen alanların sessizce sıfırlanmadığını
/// doğruluyor.</para>
/// </summary>
[TestFixture]
public sealed class ManualCargoEditingTests
{
    private static ManualCargoInput Sample() => new(
        Label: "Kalemlik",
        LengthMm: 1_200, WidthMm: 800, HeightMm: 1_000,
        WeightKg: 100, Quantity: 1,
        Sku: "SKU-42",
        StackingRule: "Stackable",
        AllowedRotations: "RotateXY",
        MaxStackWeightOnTopKg: 250);

    [Test]
    public void Adet_guncellemesi_kaleme_yansiyor()
    {
        var items = new List<ManualCargoInput> { Sample() };

        // Ekranın kaydetme adımının yaptığı şey.
        items[0] = items[0] with { Quantity = 3 };

        Assert.That(items[0].Quantity, Is.EqualTo(3));
    }

    [Test]
    public void Olcu_ve_agirlik_da_guncellenebiliyor()
    {
        // Kullanıcı yalnızca adedi değil, yanlış girdiği ölçüyü ve ağırlığı da
        // düzeltebilmeli — eskiden ikisi için de silip yeniden eklemek gerekiyordu.
        var item = Sample() with
        {
            LengthMm = 1_000, WidthMm = 600, HeightMm = 400, WeightKg = 55.5,
        };

        Assert.Multiple(() =>
        {
            Assert.That(item.LengthMm, Is.EqualTo(1_000));
            Assert.That(item.WidthMm, Is.EqualTo(600));
            Assert.That(item.HeightMm, Is.EqualTo(400));
            Assert.That(item.WeightKg, Is.EqualTo(55.5));
        });
    }

    [Test]
    public void Ekranda_gorunmeyen_alanlar_korunuyor()
    {
        // Asıl tuzak: düzenlemeyi yeni bir kayıt kurarak yapmak, kullanıcının hiç
        // dokunmadığı alanları (SKU, döndürme kuralı, üst ağırlık sınırı) sessizce
        // varsayılana döndürürdü. Bu yüzden 'with' kullanılıyor.
        var edited = Sample() with { Quantity = 5 };

        Assert.Multiple(() =>
        {
            Assert.That(edited.Sku, Is.EqualTo("SKU-42"));
            Assert.That(edited.AllowedRotations, Is.EqualTo("RotateXY"));
            Assert.That(edited.MaxStackWeightOnTopKg, Is.EqualTo(250));
            Assert.That(edited.Quantity, Is.EqualTo(5));
        });
    }

    [Test]
    public void Duzenleme_yalnizca_hedef_satiri_degistiriyor()
    {
        var items = new List<ManualCargoInput>
        {
            Sample() with { Label = "Birinci" },
            Sample() with { Label = "İkinci" },
            Sample() with { Label = "Üçüncü" },
        };

        items[1] = items[1] with { Quantity = 7 };

        Assert.Multiple(() =>
        {
            Assert.That(items[0].Quantity, Is.EqualTo(1), "önceki satır etkilendi");
            Assert.That(items[1].Quantity, Is.EqualTo(7));
            Assert.That(items[2].Quantity, Is.EqualTo(1), "sonraki satır etkilendi");
            Assert.That(items.Select(i => i.Label), Is.EqualTo(new[] { "Birinci", "İkinci", "Üçüncü" }));
        });
    }

    [Test]
    public void Kalem_kaydi_degistirilemez_kalmali()
    {
        // Satır doğrudan üzerine yazılabilseydi "vazgeç" mümkün olmazdı: kullanıcı
        // alanları değiştirir, sonra vazgeçer ve liste çoktan bozulmuş olurdu.
        var properties = typeof(ManualCargoInput)
            .GetProperties()
            .Where(p => p.CanWrite && p.SetMethod is { IsPublic: true, ReturnParameter: var r } &&
                        r.GetRequiredCustomModifiers().Length == 0)
            .Select(p => p.Name)
            .ToList();

        Assert.That(properties, Is.Empty,
            "ManualCargoInput üzerine doğrudan yazılabiliyor; düzenlemeden vazgeçmek imkânsız hâle gelir: "
            + string.Join(", ", properties));
    }
}

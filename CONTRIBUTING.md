# Katkıda bulunma

Hata bildirimi, öneri ve pull request'ler memnuniyetle karşılanır. Büyük bir değişikliğe başlamadan önce issue açıp yaklaşımı konuşalım.

## Akış

1. Depoyu çatallayın, `main` üzerinden bir dal açın.
2. Kurulum için [README](README.md#başlarken) adımlarını izleyin.
3. Değişikliği ve testini yazın, `dotnet test tests/Rota.Tests/Rota.Tests.csproj` çalıştırın.
4. Pull request açın. CI ve CodeQL geçmeden birleştirilmez.

## Kod kuralları

- Değişken, sınıf, metot, dosya ve proje adları **İngilizce**; kod yorumları ve XML doc yorumları **Türkçe**.
- Kullanıcıya görünen metinler Türkçedir.
- Tutarlar kuruş, miktarlar binde, tarihler UTC saklanır.
- Şirkete ait her entity `ICompanyScoped` taşır; kiracı süzgecini atlayan sorgu açıkça gerekçelendirilir.
- Dış servisler port arkasında durur ve yapılandırılmadığında kapalı kalır.

## Lisans

Katkınız projenin [AGPL-3.0](LICENSE) lisansı ve [NOTICE.md](NOTICE.md) içindeki ek izinle yayımlanır.

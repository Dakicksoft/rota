namespace Rota.ClientApp.Services.Navigation;

/// <summary>Komut paletinde aranabilir tek bir hedef.</summary>
/// <param name="Label">Sayfanın adı — "Sürücüler".</param>
/// <param name="Group">Ait olduğu üst başlık — "Yönetim". Aynı adlı sayfaları ayırt eder.</param>
/// <param name="Href">Gidilecek adres.</param>
/// <param name="Description">Menüdeki tek cümlelik açıklama; aramada da taranıyor.</param>
/// <param name="Icon">Grubun ikonu — satırlar gözle gruplanabilsin diye.</param>
public sealed record NavDestination(
    string Label, string Group, string Href, string? Description, string? Icon);

/// <summary>
/// Menü ağacını aranabilir düz bir listeye çevirir.
///
/// <para><b>Neden ayrı bir katman:</b> 66 hedef sekiz grubun altına dağılmış durumda ve
/// kullanıcı aradığı ekranın hangi grupta olduğunu bilmek zorunda kalıyordu. Palet düz
/// liste üzerinde çalışıyor ama kaynağı hâlâ <see cref="NavbarMenu.Default"/> — kenar
/// çubuğu ile paletin farklı şeyler göstermesi, menüye eklenen bir sayfanın aramada
/// çıkmaması demek olurdu.</para>
/// </summary>
public static class NavigationCatalog
{
    private static IReadOnlyList<NavDestination>? _cache;

    public static IReadOnlyList<NavDestination> Destinations =>
        _cache ??= Flatten(NavbarMenu.Default).ToList();

    private static IEnumerable<NavDestination> Flatten(IEnumerable<MenuItem> groups)
    {
        foreach (var group in groups)
        {
            foreach (var item in group.SubItems)
            {
                // Üçüncü kademe bugün kullanılmıyor ama model destekliyor; yok saymak
                // ileride eklenen sayfaların sessizce aranamaz olması demekti.
                if (item.IsParent)
                {
                    foreach (var leaf in item.SubItems.Where(l => !string.IsNullOrWhiteSpace(l.Href)))
                        yield return ToDestination(leaf, group);
                }
                else if (!string.IsNullOrWhiteSpace(item.Href))
                {
                    yield return ToDestination(item, group);
                }
            }
        }
    }

    private static NavDestination ToDestination(MenuItem item, MenuItem group) =>
        new(item.Label, group.Label, item.Href!, item.Description, group.StartIcon);

    /// <summary>
    /// Basit puanlı arama.
    ///
    /// <para>Sıralama kasıtlı: adın başında geçen eşleşme, ortasında geçenden önce gelir;
    /// grup adı ve açıklama en sonda. "sür" yazan biri "Sürücüler"i bekler, açıklamasında
    /// "sürücü" geçen "Çalışma-Dinlenme"yi değil.</para>
    ///
    /// <para>Türkçe karşılaştırma <c>InvariantCultureIgnoreCase</c> ile yapılıyor:
    /// kullanıcı "surucu" yazdığında "Sürücüler"i bulmalı, ama Türkçe kültüründe
    /// büyük/küçük harf çevrimi I/ı ayrımı yüzünden beklenmedik sonuç verebiliyor.</para>
    /// </summary>
    public static IReadOnlyList<NavDestination> Search(string? query, int limit = 12)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Destinations.Take(limit).ToList();

        var q = query.Trim();

        return Destinations
            .Select(d => (Destination: d, Score: Score(d, q)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Destination.Label, StringComparer.CurrentCulture)
            .Take(limit)
            .Select(x => x.Destination)
            .ToList();
    }

    private static int Score(NavDestination d, string q)
    {
        const StringComparison cmp = StringComparison.InvariantCultureIgnoreCase;

        if (d.Label.StartsWith(q, cmp)) return 100;
        if (d.Label.Contains(q, cmp)) return 70;
        if (d.Group.Contains(q, cmp)) return 40;
        if (d.Description?.Contains(q, cmp) == true) return 20;

        return 0;
    }
}

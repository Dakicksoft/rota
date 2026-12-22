using AngleSharp.Html.Dom;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Components;
using Rota.ClientApp.Layout;
using Rota.ClientApp.Services.FleetOps;

namespace Rota.Tests.Components;

/// <summary>
/// Rozet ile bildirim merkezinin aynı sayacı paylaşması.
///
/// <para>Bu ikisi ayrı bileşen ve birbirlerinden habersizdi: çan dakikada bir sayıyor, merkez
/// okundu işaretliyordu. Kullanıcı için sonuç, "okudum ama sayı düşmüyor" — mekanizmanın
/// bozuk görünmesiydi. Sınanan şey tam olarak aradaki bağ.</para>
/// </summary>
[TestFixture]
public sealed class NotificationBadgeTests : ComponentTestBase
{
    /// <summary>Sayaç sorgusu (pageSize=1) — rozetin okuduğu toplam.</summary>
    private void OnCount(int total) =>
        OnGet("pageSize=1&", $$"""
            {"items":[],"currentPage":1,"totalItems":{{total}},"totalPages":1,
             "hasPreviousPage":false,"hasNextPage":false}
            """);

    /// <summary>Liste sorgusu (pageSize=20) — merkezin tablosu.</summary>
    private void OnList(params Guid[] unreadIds) =>
        OnGet("pageSize=20", $$"""
            {"items":[{{string.Join(",", unreadIds.Select(id => $$"""
                {"id":"{{id}}","publicId":"ntf_1","event":"OrderCreated","channel":"InApp",
                 "status":"Sent","recipient":"ops","subject":null,"body":"deneme",
                 "sourceId":null,"sourceType":null,"attempts":1,"sentAt":null,
                 "readAt":null,"error":null,"created":null}
            """))}}],
             "currentPage":1,"totalItems":{{unreadIds.Length}},"totalPages":1,
             "hasPreviousPage":false,"hasNextPage":false}
            """);

    [Test]
    public async Task Badge_DropsWhenTheCentreMarksSomethingRead()
    {
        var id = Guid.CreateVersion7();
        OnCount(3);
        OnList(id);

        var bell = Render<NotificationBell>();
        var centre = Render<Rota.ClientApp.Pages.Notifications.Notifications>();

        Assert.That(BadgeText(bell), Is.EqualTo("3"), "başlangıç sayısı");

        // Okundu işaretlendikten sonra sunucu bir eksiğini sayacak.
        OnCount(2);
        await centre.Find("button[aria-label], td button").ClickAsync(new());

        Assert.That(BadgeText(bell), Is.EqualTo("2"),
            "merkez okundu işaretleyince rozet beklemeden düşmeli");
    }

    [Test]
    public async Task Badge_AndCentre_ShareOneCounter()
    {
        OnCount(5);

        var bell = Render<NotificationBell>();
        var state = Services.GetRequiredService<NotificationState>();

        Assert.That(state.Unread, Is.EqualTo(5));

        OnCount(0);
        await bell.InvokeAsync(() => state.RefreshAsync());

        Assert.That(BadgeText(bell), Is.Null, "sıfırda rozet hiç çizilmemeli");
    }

    [Test]
    public async Task Bell_LinksToTheSetItCounts()
    {
        OnCount(1);

        var bell = Render<NotificationBell>();
        await ClickAsync(bell, c => c.Find("button"));

        // Merkez varsayılan olarak şirketin bütün bildirim geçmişini listeliyor; rozet ise
        // yalnız kullanıcının kendi okunmamış uygulama içi bildirimlerini sayıyor. Bağlantı o
        // kümeye gitmezse kullanıcı, sayacı düşüremediği bir listeye düşer.
        Assert.That(Services.GetRequiredService<NavigationManager>().Uri,
            Does.Contain("channel=InApp").And.Contain("unread=true").And.Contain("mine=true"));
    }

    [Test]
    public void Centre_OpensFilteredWhenArrivingFromTheBell()
    {
        OnCount(1);
        OnList();

        // Query parametresi ancak gerçekten o adrese gidilerek bağlanır; bUnit doğrudan
        // atamaya izin vermiyor, bu da testi çanın gerçek davranışına yaklaştırıyor.
        Services.GetRequiredService<NavigationManager>()
            .NavigateTo("/notifications?channel=InApp&unread=true");

        var centre = Render<Rota.ClientApp.Pages.Notifications.Notifications>();

        var unreadSwitch = (IHtmlInputElement)centre.Find("input[type=checkbox]");
        Assert.That(unreadSwitch.IsChecked, Is.True, "\"Yalnızca okunmamış\" açık gelmeli");
    }

    /// <summary>Rozetin gösterdiği sayı; rozet çizilmemişse null.</summary>
    private static string? BadgeText(IRenderedComponent<NotificationBell> bell) =>
        bell.FindAll(".mud-badge-root .mud-badge").FirstOrDefault()?.TextContent.Trim() is { Length: > 0 } text
            ? text
            : null;
}

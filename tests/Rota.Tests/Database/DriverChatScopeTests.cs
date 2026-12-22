using Microsoft.EntityFrameworkCore;
using Rota.Application.Common.Interfaces;
using Rota.Application.Features.Drivers.Mobile;
using Rota.Domain.Entities;

namespace Rota.Tests.Database;

/// <summary>
/// Sürücünün sohbet kapsamı.
///
/// <para>Konsolun konuşma uçları konuşma kimliğini istekten alıyor; mobilde bu, sürücüye
/// başka bir konuşmanın kimliğini deneme imkânı verirdi. Sürücü uçları bu yüzden kimliği
/// hiç almıyor — konuşmayı oturumdaki sürücüden buluyorlar.</para>
///
/// <para>Buradaki testler o sınırı tutuyor. Sızıntı sessiz olurdu: yanlış konuşma da
/// mesaj listesi gibi görünür, ekranda hiçbir şey ters görünmezdi.</para>
/// </summary>
[TestFixture]
public sealed class DriverChatScopeTests : DatabaseTestBase
{
    private static readonly DateTime Now = new(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc);

    private sealed class FixedClock : IDateTime
    {
        public DateTime Now => DriverChatScopeTests.Now;
    }

    private async Task<Guid> SeedDriverAsync(string name)
    {
        await using var db = NewContext();

        var driver = Driver.Create(name, phone: null, email: null);
        db.Drivers.Add(driver);
        await db.SaveChangesAsync();

        return driver.Id;
    }

    /// <summary>Sürücünün konuşmasına bir mesaj yazar.</summary>
    private async Task SeedMessageAsync(Guid driverId, ChatAuthor author, string body, int minutesAgo = 0)
    {
        await using var db = NewContext();

        var conversation = await db.Conversations.FirstOrDefaultAsync(c => c.DriverId == driverId);

        if (conversation is null)
        {
            conversation = Conversation.Create(driverId);
            db.Conversations.Add(conversation);
            await db.SaveChangesAsync();
        }

        var at = Now.AddMinutes(-minutesAgo);
        var message = ConversationMessage.Create(conversation.Id, author, body, at);
        db.ConversationMessages.Add(message);
        conversation.RegisterMessage(author, body, at);

        await db.SaveChangesAsync();
    }

    private async Task<DriverChatDto> ChatOfAsync(Guid driverId)
    {
        await using var db = NewContext();
        return await new GetDriverChatHandler(db).Handle(new GetDriverChatQuery(driverId), default);
    }

    [Test]
    public async Task Surucu_yalnizca_kendi_konusmasini_goruyor()
    {
        var ali = await SeedDriverAsync("Ali");
        var veli = await SeedDriverAsync("Veli");

        await SeedMessageAsync(ali, ChatAuthor.Operations, "Ali'ye özel");
        await SeedMessageAsync(veli, ChatAuthor.Operations, "Veli'ye özel");

        var chat = await ChatOfAsync(ali);

        Assert.Multiple(() =>
        {
            Assert.That(chat.Messages, Has.Count.EqualTo(1));
            Assert.That(chat.Messages[0].Body, Is.EqualTo("Ali'ye özel"));
        });
    }

    [Test]
    public async Task Mesajlar_eskiden_yeniye_siralaniyor()
    {
        var ali = await SeedDriverAsync("Ali");

        await SeedMessageAsync(ali, ChatAuthor.Operations, "Önce", minutesAgo: 30);
        await SeedMessageAsync(ali, ChatAuthor.Driver, "Sonra", minutesAgo: 10);

        var chat = await ChatOfAsync(ali);

        Assert.Multiple(() =>
        {
            Assert.That(chat.Messages[0].Body, Is.EqualTo("Önce"));
            Assert.That(chat.Messages[1].Body, Is.EqualTo("Sonra"));
        });
    }

    [Test]
    public async Task Hic_mesajlasmamis_surucude_konusma_acilmiyor()
    {
        // Okumak bir konuşma başlatmamalı: açılan boş konuşma, dispeçin panelinde cevap
        // bekleyen bir satır gibi görünürdü.
        var ali = await SeedDriverAsync("Ali");

        var chat = await ChatOfAsync(ali);

        await using var db = NewContext();

        Assert.Multiple(async () =>
        {
            Assert.That(chat.ConversationId, Is.Null);
            Assert.That(chat.Messages, Is.Empty);
            Assert.That(await db.Conversations.CountAsync(), Is.Zero);
        });
    }

    [Test]
    public async Task Okundu_isareti_yalnizca_surucu_tarafini_sifirliyor()
    {
        var ali = await SeedDriverAsync("Ali");

        await SeedMessageAsync(ali, ChatAuthor.Operations, "Operasyondan");  // sürücünün okunmamışı
        await SeedMessageAsync(ali, ChatAuthor.Driver, "Sürücüden");         // operasyonun okunmamışı

        await using (var db = NewContext())
        {
            var done = await new MarkDriverChatReadHandler(db)
                .Handle(new MarkDriverChatReadCommand(ali), default);

            Assert.That(done, Is.True);
        }

        await using var check = NewContext();
        var conversation = await check.Conversations.SingleAsync(c => c.DriverId == ali);

        Assert.Multiple(() =>
        {
            Assert.That(conversation.UnreadByDriver, Is.Zero);
            // Operasyonun rozeti sürücünün okumasıyla sıfırlanmamalı; yoksa dispeç
            // cevaplanmamış mesajını listede kaybederdi.
            Assert.That(conversation.UnreadByOperations, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task Okunmamis_sayaci_surucunun_kendi_sayaci()
    {
        var ali = await SeedDriverAsync("Ali");
        await SeedMessageAsync(ali, ChatAuthor.Operations, "Bir");
        await SeedMessageAsync(ali, ChatAuthor.Operations, "İki");

        await using var db = NewContext();
        var count = await new GetDriverUnreadCountHandler(db)
            .Handle(new GetDriverUnreadCountQuery(ali), default);

        Assert.That(count, Is.EqualTo(2));
    }
}

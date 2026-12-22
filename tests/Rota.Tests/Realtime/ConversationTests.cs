using Rota.Domain.Entities;

namespace Rota.Tests.Realtime;

[TestFixture]
public sealed class ConversationTests
{
    private static readonly DateTime Now = new(2026, 8, 5, 9, 0, 0, DateTimeKind.Utc);

    private static Conversation New() => Conversation.Create(Guid.CreateVersion7());

    [Test]
    public void New_Conversation_Has_No_Unread_Messages()
    {
        var conversation = New();

        Assert.Multiple(() =>
        {
            Assert.That(conversation.UnreadByOperations, Is.Zero);
            Assert.That(conversation.UnreadByDriver, Is.Zero);
            Assert.That(conversation.IsClosed, Is.False);
            Assert.That(conversation.PublicId, Does.StartWith("conv"));
        });
    }

    [Test]
    public void Driver_Message_Only_Increments_The_Operations_Badge()
    {
        // Kendi mesajını okumamış saymanın anlamı yok.
        var conversation = New();
        conversation.RegisterMessage(ChatAuthor.Driver, "Rampada bekliyorum", Now);

        Assert.Multiple(() =>
        {
            Assert.That(conversation.UnreadByOperations, Is.EqualTo(1));
            Assert.That(conversation.UnreadByDriver, Is.Zero);
        });
    }

    [Test]
    public void Operations_Message_Only_Increments_The_Driver_Badge()
    {
        var conversation = New();
        conversation.RegisterMessage(ChatAuthor.Operations, "5 dakikaya rampa açılıyor", Now);

        Assert.Multiple(() =>
        {
            Assert.That(conversation.UnreadByDriver, Is.EqualTo(1));
            Assert.That(conversation.UnreadByOperations, Is.Zero);
        });
    }

    [Test]
    public void System_Message_Notifies_Both_Sides()
    {
        var conversation = New();
        conversation.RegisterMessage(ChatAuthor.System, "Sipariş atandı", Now);

        Assert.Multiple(() =>
        {
            Assert.That(conversation.UnreadByOperations, Is.EqualTo(1));
            Assert.That(conversation.UnreadByDriver, Is.EqualTo(1));
        });
    }

    [Test]
    public void Reading_Clears_Only_That_Sides_Badge()
    {
        var conversation = New();
        conversation.RegisterMessage(ChatAuthor.System, "Sipariş atandı", Now);
        conversation.MarkReadBy(ChatAuthor.Operations);

        Assert.Multiple(() =>
        {
            Assert.That(conversation.UnreadByOperations, Is.Zero);
            Assert.That(conversation.UnreadByDriver, Is.EqualTo(1));
        });
    }

    [Test]
    public void Preview_Keeps_The_List_Readable()
    {
        var conversation = New();
        conversation.RegisterMessage(ChatAuthor.Driver, new string('x', 400), Now);

        Assert.Multiple(() =>
        {
            Assert.That(conversation.LastMessagePreview, Has.Length.EqualTo(118));
            Assert.That(conversation.LastMessagePreview, Does.EndWith("…"));
        });
    }

    [Test]
    public void Preview_Collapses_Line_Breaks()
    {
        var conversation = New();
        conversation.RegisterMessage(ChatAuthor.Driver, "Birinci satır\nİkinci satır", Now);

        Assert.That(conversation.LastMessagePreview, Is.EqualTo("Birinci satır İkinci satır"));
    }

    [Test]
    public void A_New_Message_Reopens_A_Closed_Conversation()
    {
        // Sürücü yazdıysa cevap bekliyordur; kapalı kalması mesajı gömer.
        var conversation = New();
        conversation.Close();
        conversation.RegisterMessage(ChatAuthor.Driver, "Araç arızalandı", Now);

        Assert.Multiple(() =>
        {
            Assert.That(conversation.IsClosed, Is.False);
            Assert.That(conversation.UnreadByOperations, Is.EqualTo(1));
        });
    }

    [Test]
    public void Last_Message_Timestamp_Follows_The_Newest_Message()
    {
        var conversation = New();
        conversation.RegisterMessage(ChatAuthor.Driver, "İlk", Now);
        conversation.RegisterMessage(ChatAuthor.Operations, "Son", Now.AddMinutes(10));

        Assert.Multiple(() =>
        {
            Assert.That(conversation.LastMessageAt, Is.EqualTo(Now.AddMinutes(10)));
            Assert.That(conversation.LastMessagePreview, Is.EqualTo("Son"));
        });
    }
}

[TestFixture]
public sealed class ConversationMessageTests
{
    private static readonly DateTime Now = new(2026, 8, 5, 9, 0, 0, DateTimeKind.Utc);

    [Test]
    public void Message_Trims_Its_Body()
    {
        var message = ConversationMessage.Create(
            Guid.CreateVersion7(), ChatAuthor.Driver, "  Yoldayım  ", Now);

        Assert.That(message.Body, Is.EqualTo("Yoldayım"));
    }

    [Test]
    public void Empty_Message_Is_Rejected()
    {
        Assert.Throws<ArgumentException>(() => ConversationMessage.Create(
            Guid.CreateVersion7(), ChatAuthor.Driver, "   ", Now));
    }

    [Test]
    public void Driver_Message_Can_Carry_Its_Location()
    {
        // Sürücü mesajında konum, "neredesin" sorusunu sormadan cevaplar.
        var message = ConversationMessage.Create(
            Guid.CreateVersion7(), ChatAuthor.Driver, "Trafik var", Now,
            latitude: 41.0082, longitude: 28.9784);

        Assert.Multiple(() =>
        {
            Assert.That(message.Latitude, Is.EqualTo(41.0082));
            Assert.That(message.Longitude, Is.EqualTo(28.9784));
        });
    }

    [Test]
    public void Every_Author_Has_A_Turkish_Label()
    {
        foreach (var author in Enum.GetValues<ChatAuthor>())
            Assert.That(ConversationMessage.Label(author), Is.Not.Empty);
    }
}

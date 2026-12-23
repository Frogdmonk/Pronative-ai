using Api.Services;
using Xunit;

namespace Api.Tests;

public class ConversationStoreTests
{
    [Fact]
    public async Task GetAsync_ReturnsMessagesInOrder_ForTheSameSession()
    {
        var store = new InMemoryConversationStore();

        await store.AppendAsync("s1", "user", "Where is ORD-1001?");
        await store.AppendAsync("s1", "assistant", "Order ORD-1001 is Shipped.");

        var messages = await store.GetAsync("s1");

        Assert.Equal(["user", "assistant"], messages.Select(m => m.Role));
        Assert.Equal("Order ORD-1001 is Shipped.", messages[1].Text);
    }

    [Fact]
    public async Task GetAsync_DoesNotLeakMessages_BetweenSessions()
    {
        var store = new InMemoryConversationStore();
        await store.AppendAsync("s1", "user", "secret question");

        Assert.Empty(await store.GetAsync("s2"));
    }

    [Fact]
    public async Task GetAsync_ReturnsEmpty_ForUnknownSession()
    {
        Assert.Empty(await new InMemoryConversationStore().GetAsync("nobody"));
    }

    [Fact]
    public void Create_ProducesIdsThatSortByTime_AndNeverCollide()
    {
        var first = StoredMessages.Create("s1", "user", "a");
        var second = StoredMessages.Create("s1", "user", "b");

        Assert.NotEqual(first.Id, second.Id);
        Assert.True(string.CompareOrdinal(first.Id, second.Id) <= 0);
        Assert.Equal("s1", first.SessionId);
    }
}

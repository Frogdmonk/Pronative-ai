using Api.Agents;
using Api.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Api.Tests;

public sealed class MockAgentTests
{
    private static MockAgent NewAgent() =>
        new(new SupportTools(new PolicySearch()), NullLogger<MockAgent>.Instance);

    [Fact]
    public async Task ReplyAsync_AnswersOrderStatus_WhenMessageContainsAnOrderId()
    {
        var reply = await NewAgent().ReplyAsync("s1", "Where is ORD-1002?");

        Assert.Equal("Order ORD-1002 is Processing.", reply);
    }

    [Fact]
    public async Task ReplyAsync_NormalisesLowercaseOrderIds()
    {
        var reply = await NewAgent().ReplyAsync("s1", "status of ord-1003 please");

        Assert.Equal("Order ORD-1003 is Delivered.", reply);
    }

    [Fact]
    public async Task ReplyAsync_ReportsAnUnknownOrder()
    {
        var reply = await NewAgent().ReplyAsync("s1", "Where is ORD-9999?");

        Assert.Equal("No order found with ID ORD-9999", reply);
    }

    [Fact]
    public async Task ReplyAsync_RemembersTheOrderWithinASession()
    {
        var agent = NewAgent();
        await agent.ReplyAsync("s1", "Where is ORD-1002?");

        var reply = await agent.ReplyAsync("s1", "Has my order moved?");

        Assert.Equal("Order ORD-1002 is Processing.", reply);
    }

    [Fact]
    public async Task ReplyAsync_KeepsSessionsSeparate()
    {
        var agent = NewAgent();
        await agent.ReplyAsync("customer-a", "Where is ORD-1001?");

        var reply = await agent.ReplyAsync("customer-b", "Has my order moved?");

        Assert.Contains("What is your order ID?", reply);
    }

    [Fact]
    public async Task ReplyAsync_AsksForAnOrderId_WhenNoneIsKnown()
    {
        var reply = await NewAgent().ReplyAsync("s1", "Where is my order?");

        Assert.Contains("What is your order ID?", reply);
    }

    [Theory]
    [InlineData("Can I cancel an order?", "Cancellation:")]
    [InlineData("What is the warranty?", "Warranty:")]
    public async Task ReplyAsync_AnswersPolicyQuestionsFromTheKnowledgeBase(string question, string expectedTitle)
    {
        var reply = await NewAgent().ReplyAsync("s1", question);

        Assert.StartsWith(expectedTitle, reply);
    }
}

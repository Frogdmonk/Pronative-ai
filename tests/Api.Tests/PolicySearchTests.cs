using Api.Services;

namespace Api.Tests;

public sealed class PolicySearchTests
{
    private static readonly PolicySearch Search = new();

    [Theory]
    [InlineData("How do I return an item?", "Returns:")]
    [InlineData("Can I get a refund?", "Returns:")]
    [InlineData("What is the warranty?", "Warranty:")]
    [InlineData("My speaker is broken.", "Warranty:")]
    [InlineData("How long does shipping take?", "Shipping:")]
    public void Search_FindsThePolicyForEachTopic(string question, string expectedTitle)
    {
        var result = Search.Search(question);

        Assert.StartsWith(expectedTitle, result);
    }

    // Regression for the first bug: "cancel" must match the cancellation policy.
    [Theory]
    [InlineData("Can I cancel an order?")]
    [InlineData("I want to cancel")]
    [InlineData("What is your cancellation policy?")]
    [InlineData("Orders get cancelled how?")]
    public void Search_MatchesEveryFormOfCancel(string question)
    {
        var result = Search.Search(question);

        Assert.StartsWith("Cancellation:", result);
    }

    [Fact]
    public void Search_IgnoresCapitalLetters()
    {
        var result = Search.Search("CAN I CANCEL AN ORDER?");

        Assert.StartsWith("Cancellation:", result);
    }

    [Theory]
    [InlineData("What is the capital of France?")]
    [InlineData("")]
    [InlineData("???")]
    public void Search_SaysNoMatch_ForUnrelatedOrEmptyQuestions(string question)
    {
        var result = Search.Search(question);

        Assert.Equal("No matching policy found", result);
    }

    [Fact]
    public void Search_ReturnsThePolicyTextAfterTheTitle()
    {
        var result = Search.Search("What is the warranty?");

        Assert.Contains("12 month warranty", result);
    }
}

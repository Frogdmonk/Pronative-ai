using Api.Services;

namespace Api.Tests;

public sealed class SupportToolsTests
{
    // A fresh instance per call: order state lives in the instance, so tests never affect each other.
    private static SupportTools NewTools() => new(new PolicySearch());

    // ---- GetOrderStatus -------------------------------------------------------------------

    [Theory]
    [InlineData("ORD-1001", "Shipped")]
    [InlineData("ORD-1002", "Processing")]
    [InlineData("ORD-1003", "Delivered")]
    public void GetOrderStatus_ReturnsStatus_ForKnownOrders(string orderId, string expected)
    {
        var result = NewTools().GetOrderStatus(orderId);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void GetOrderStatus_IgnoresCaseAndSurroundingSpaces()
    {
        var result = NewTools().GetOrderStatus("  ord-1001 ");

        Assert.Equal("Shipped", result);
    }

    [Fact]
    public void GetOrderStatus_ReportsUnknownOrder_WhenIdIsWellFormedButMissing()
    {
        var result = NewTools().GetOrderStatus("ORD-9999");

        Assert.Equal("No order found with ID ORD-9999", result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("ORD-")]
    [InlineData("ORD-12; DROP TABLE orders")]
    [InlineData("ORD-1234567890")] // more than 9 digits
    public void GetOrderStatus_RejectsMalformedIds(string orderId)
    {
        var result = NewTools().GetOrderStatus(orderId);

        Assert.StartsWith("Invalid order ID", result);
    }

    // ---- GetOrderDetails ------------------------------------------------------------------

    [Fact]
    public void GetOrderDetails_IncludesItemsTotalTrackingAndEstimate_ForShippedOrder()
    {
        var result = NewTools().GetOrderDetails("ORD-1001");

        Assert.Contains("Wireless headphones x1", result);
        Assert.Contains("INR 3499.00", result);
        Assert.Contains("TRK-77421", result);
        Assert.Contains("Estimated delivery:", result);
        Assert.DoesNotContain("Delivered on:", result);
    }

    [Fact]
    public void GetOrderDetails_IncludesDeliveryDate_ForDeliveredOrder()
    {
        var result = NewTools().GetOrderDetails("ORD-1003");

        Assert.Contains("Delivered on:", result);
        Assert.DoesNotContain("Estimated delivery:", result);
    }

    [Fact]
    public void GetOrderDetails_OmitsTracking_WhenOrderHasNone()
    {
        var result = NewTools().GetOrderDetails("ORD-1002");

        Assert.DoesNotContain("Tracking number", result);
    }

    [Fact]
    public void GetOrderDetails_RejectsMalformedId()
    {
        var result = NewTools().GetOrderDetails("nope");

        Assert.StartsWith("Invalid order ID", result);
    }

    // ---- CheckReturnEligibility -----------------------------------------------------------

    [Fact]
    public void CheckReturnEligibility_IsEligible_InsideTheThirtyDayWindow()
    {
        var result = NewTools().CheckReturnEligibility("ORD-1003"); // delivered 10 days ago

        Assert.StartsWith("Eligible", result);
        Assert.Contains("20 days left", result);
    }

    [Fact]
    public void CheckReturnEligibility_IsNotEligible_OutsideTheWindow()
    {
        var result = NewTools().CheckReturnEligibility("ORD-1004"); // delivered 45 days ago

        Assert.StartsWith("Not eligible", result);
    }

    [Theory]
    [InlineData("ORD-1001")] // shipped
    [InlineData("ORD-1002")] // processing
    public void CheckReturnEligibility_Refuses_WhenOrderIsNotDelivered(string orderId)
    {
        var result = NewTools().CheckReturnEligibility(orderId);

        Assert.Contains("cannot be returned yet", result);
    }

    [Fact]
    public void CheckReturnEligibility_TreatsCancelledOrderAsNotReturnable()
    {
        var tools = NewTools();
        tools.CancelOrder("ORD-1005", customerConfirmed: true);

        var result = tools.CheckReturnEligibility("ORD-1005");

        Assert.Contains("cannot be returned yet", result);
    }

    // ---- CreateSupportTicket --------------------------------------------------------------

    [Fact]
    public void CreateSupportTicket_ReturnsDifferentTicketIds()
    {
        var tools = NewTools();

        var first = tools.CreateSupportTicket("Parcel damaged");
        var second = tools.CreateSupportTicket("Wrong item");

        Assert.Contains("TKT-", first);
        Assert.Contains("TKT-", second);
        Assert.NotEqual(first, second);
    }

    [Theory]
    [InlineData("")]
    [InlineData("    ")]
    public void CreateSupportTicket_RejectsEmptySummary(string summary)
    {
        var result = NewTools().CreateSupportTicket(summary);

        Assert.Contains("description of the problem is needed", result);
    }

    [Fact]
    public void CreateSupportTicket_AcceptsVeryLongSummary_WithoutFailing()
    {
        var result = NewTools().CreateSupportTicket(new string('x', 50_000));

        Assert.Contains("TKT-", result);
    }

    // ---- CancelOrder (the only tool that changes state) -----------------------------------

    [Fact]
    public void CancelOrder_Refuses_WithoutConfirmation_AndLeavesOrderUntouched()
    {
        var tools = NewTools();

        var result = tools.CancelOrder("ORD-1005", customerConfirmed: false);

        Assert.Contains("Confirmation needed", result);
        Assert.Equal("Processing", tools.GetOrderStatus("ORD-1005"));
    }

    [Fact]
    public void CancelOrder_Cancels_WhenConfirmed()
    {
        var tools = NewTools();

        var result = tools.CancelOrder("ORD-1005", customerConfirmed: true);

        Assert.Equal("Order ORD-1005 has been cancelled.", result);
        Assert.Equal("Cancelled", tools.GetOrderStatus("ORD-1005"));
    }

    [Fact]
    public void CancelOrder_Refuses_ASecondCancellation()
    {
        var tools = NewTools();
        tools.CancelOrder("ORD-1005", customerConfirmed: true);

        var result = tools.CancelOrder("ORD-1005", customerConfirmed: true);

        Assert.Contains("cannot be cancelled", result);
    }

    [Theory]
    [InlineData("ORD-1001", "Shipped")]
    [InlineData("ORD-1003", "Delivered")]
    [InlineData("ORD-1004", "Delivered")]
    public void CancelOrder_Refuses_OrdersThatAreNotProcessing_EvenWhenConfirmed(string orderId, string status)
    {
        var tools = NewTools();

        var result = tools.CancelOrder(orderId, customerConfirmed: true);

        Assert.Contains("cannot be cancelled", result);
        Assert.Equal(status, tools.GetOrderStatus(orderId));
    }

    [Theory]
    [InlineData("ORD-1002; DROP TABLE orders", "Invalid order ID")]
    [InlineData("", "Invalid order ID")]
    [InlineData("ORD-9999", "No order found")]
    public void CancelOrder_RejectsBadOrUnknownIds(string orderId, string expectedText)
    {
        var result = NewTools().CancelOrder(orderId, customerConfirmed: true);

        Assert.Contains(expectedText, result);
    }

    [Fact]
    public void CancelOrder_AcceptsLowercaseIds()
    {
        var result = NewTools().CancelOrder("ord-1005", customerConfirmed: true);

        Assert.Contains("has been cancelled", result);
    }

    [Fact]
    public async Task CancelOrder_LetsExactlyOneRequestWin_WhenManyArriveAtOnce()
    {
        var tools = NewTools();

        var results = await Task.WhenAll(
            Enumerable.Range(0, 50).Select(_ => Task.Run(() => tools.CancelOrder("ORD-1002", customerConfirmed: true))));

        Assert.Equal(1, results.Count(r => r.Contains("has been cancelled")));
        Assert.Equal("Cancelled", tools.GetOrderStatus("ORD-1002"));
    }

    [Fact]
    public void NewInstance_StartsWithFreshOrderState()
    {
        var first = NewTools();
        first.CancelOrder("ORD-1005", customerConfirmed: true);

        var second = NewTools();

        Assert.Equal("Processing", second.GetOrderStatus("ORD-1005"));
    }
}

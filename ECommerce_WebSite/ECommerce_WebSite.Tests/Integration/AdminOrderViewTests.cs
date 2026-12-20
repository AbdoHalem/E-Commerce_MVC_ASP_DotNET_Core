using ECommerce_WebSite.Areas.Admin.ViewModels;
using Entities.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ECommerce_WebSite.Tests.Integration;

public class AdminOrderViewTests(CustomWebApplicationFactory factory) : IClassFixture<CustomWebApplicationFactory>
{
    private async Task<string> Render(string page, object model)
    {
        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var http = new DefaultHttpContext { RequestServices = services };
        // MVC tag helpers use endpoint routing to generate the admin links and form action.
        http.SetEndpoint(new Endpoint(null, EndpointMetadataCollection.Empty, page));
        http.Request.RouteValues = new RouteValueDictionary(new { area = "Admin", controller = "Order", action = page });
        var action = new ActionContext(http, new RouteData(http.Request.RouteValues), new ActionDescriptor());
        var view = services.GetRequiredService<IRazorViewEngine>()
            .GetView(null, $"/Areas/Admin/Views/Order/{page}.cshtml", false).View;
        var data = new ViewDataDictionary(services.GetRequiredService<IModelMetadataProvider>(), action.ModelState)
        {
            Model = model, ["TotalPages"] = 1
        };
        using var output = new StringWriter();
        var temp = services.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(http);
        await view.RenderAsync(new ViewContext(action, view, data, temp, output, new HtmlHelperOptions()));
        return output.ToString();
    }

    [Fact]
    public async Task EveryStatusAndUnknownValueHasBadgeText()
    {
        var orders = Enum.GetValues<OrderStatus>().Append((OrderStatus)999)
            .Select(status => new Order { Status = status }).ToArray();
        var html = await Render("Index", orders);
        foreach (var label in new[] { "Pending", "Awaiting payment", "Processing", "Payment review",
            "Shipped", "Delivered", "Cancelled", "Refund pending", "Refunded", "Unknown status" })
            Assert.Contains($">{label}</span>", html);
    }

    [Fact]
    public async Task ReviewPanelEscapesValuesAndExplainsLegacyRecords()
    {
        var model = new AdminOrderDetailsVM
        {
            Status = OrderStatus.PaymentReview, PaymentStatus = PaymentStatus.Review,
            ReviewReason = "Unexpected <value>", PaymentIntentId = "pi_test",
            CheckoutSessionId = "cs_test", ShippingAddress = new Address(), Items = []
        };
        var html = await Render("Details", model);
        Assert.Contains("Unexpected &lt;value&gt;", html);
        Assert.Contains("pi_test", html);
        Assert.Contains("cs_test", html);
        model.ReviewReason = null;
        model.PaymentIntentId = null;
        html = await Render("Details", model);
        Assert.Contains("No reason was recorded", html);
        Assert.Contains("Unavailable", html);
    }
}

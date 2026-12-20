using ECommerce_WebSite.Payments;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Cryptography;
using System.Text;

namespace ECommerce_WebSite.Controllers;

[AllowAnonymous]
[IgnoreAntiforgeryToken]
public sealed class StripeWebhookController(IPaymentGatewayService gateway, IOrderPaymentService payments) : ControllerBase
{
    [HttpPost("/webhooks/stripe")]
    [RequestSizeLimit(1024 * 1024)]
    public async Task<IActionResult> Receive()
    {
        var signature = Request.Headers["Stripe-Signature"].ToString();
        if (string.IsNullOrWhiteSpace(signature)) return BadRequest();
        using var reader = new StreamReader(Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
        var body = await reader.ReadToEndAsync();
        var message = gateway.Verify(body, signature);
        if (message == null) return BadRequest();
        await payments.ProcessAsync(message, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))));
        return Ok();
    }
}

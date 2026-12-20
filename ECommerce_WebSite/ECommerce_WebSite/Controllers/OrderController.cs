using ECommerce_WebSite.Payments;
using ECommerce_WebSite.Extensions;
using ECommerce_WebSite.Models.ViewModels;
using Entities.Models;
using Entities.UnitOfWork;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerce_WebSite.Controllers
{
    [Authorize]  // Only logged-in users can access checkout and their orders
    public class OrderController : Controller
    {
        private readonly IUnitOfWork _unitOfWork;
        private const string CartSessionKey = "MyCartSession";

        private readonly IOrderPaymentService _payments;

        public OrderController(IUnitOfWork unitOfWork, IOrderPaymentService payments)
        {
            _unitOfWork = unitOfWork;
            _payments = payments;
        }
        // ========================== Actions ==========================
        /**
         * GET: /Order/Index
         * Displays the list of orders for the current user.
         */
        public async Task<IActionResult> Index()
        {
            string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId)) return Challenge();
            var userOrders = await _unitOfWork.orderRepo
                .Query(o => o.UserId == userId)
                .OrderByDescending(o => o.OrderDate)
                .ToListAsync();
            return View(userOrders);
        }

        /**
         * GET: /Order/Details/5
         * Displays the details of a specific order.
         */
        public async Task<IActionResult> Details(int id)
        {
            string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId)) return Challenge();
            var order = await _unitOfWork.orderRepo.GetByIdAsync(id);

            // Security check: Ensure the order exists AND belongs to the logged-in user
            if (order == null || order.UserId != userId)
                return NotFound();

            // Add include to the procut to enable Eager loading and avoid (N+1) problem of lazy loading
            var orderItems = await _unitOfWork.orderItemRepo.FindAllAsync(
                oi => oi.OrderId == id,
                asNoTracking: true,
                oi => oi.Product);

            var address = await _unitOfWork.addressRepo.GetByIdAsync(order.ShippingAddressId);

            var viewModel = new OrderDetailsVM
            {
                OrderId = order.Id,
                OrderNumber = order.OrderNumber,
                OrderDate = order.OrderDate,
                TotalAmount = order.TotalAmount,
                Status = order.Status,
                ShippingAddress = address!,
                Items = orderItems
            };
            return View(viewModel);
        }

        /**
         * GET: /Order/Checkout
         * Displays the checkout page with the user's addresses and cart summary.
         */
        [HttpGet]
        public async Task<IActionResult> Checkout()
        {
            var cart = HttpContext.Session.GetJson<List<CartItemVM>>(CartSessionKey);
            if (cart == null || cart.Count == 0)
                return RedirectToAction("Index", "Catalog");

            // Get the ID of the currently logged-in user
            string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            // Fetch user addresses to show in the dropdown
            var userAddresses = await _unitOfWork.addressRepo.FindAllAsync(a => a.UserId == userId);

            // Re-sync cart prices with current DB prices before displaying checkout summary (SEC-012)
            var productIds = cart.Select(c => c.ProductId).Distinct().ToList();
            var dbProducts = await _unitOfWork.productRepo
                .Query(p => productIds.Contains(p.Id) && p.IsActive)
                .ToDictionaryAsync(p => p.Id);

            bool priceUpdated = false;
            foreach (var item in cart)
            {
                if (dbProducts.TryGetValue(item.ProductId, out var prod) && item.Price != prod.Price)
                {
                    item.Price = prod.Price;
                    priceUpdated = true;
                }
            }

            if (priceUpdated)
            {
                HttpContext.Session.SetJson(CartSessionKey, cart);
                TempData["WarningMessage"] = "Some product prices were updated to reflect current store prices.";
            }

            var viewModel = new CheckoutVM
            {
                CartItems = cart,
                TotalAmount = cart.Sum(i => i.LineTotal),
                UserAddresses = userAddresses
            };
            return View(viewModel);
        }

        /**
         * POST: /Order/Checkout
         * Processes the order transaction securely.
         */
        [HttpPost]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("checkout")]
        public async Task<IActionResult> Checkout(CheckoutVM model)
        {
            var cart = HttpContext.Session.GetJson<List<CartItemVM>>(CartSessionKey);
            if (cart == null || cart.Count == 0)
                return RedirectToAction("Index", "Catalog");

            string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId))
                return Challenge();

            model.UserAddresses = await _unitOfWork.addressRepo.FindAllAsync(a => a.UserId == userId);

            // Verify the selected address actually belongs to the current user (IDOR protection)
            if (!model.UserAddresses.Any(a => a.Id == model.SelectedAddressId))
            {
                ModelState.AddModelError(nameof(model.SelectedAddressId), "Please select a valid shipping address.");
            }

            if (!ModelState.IsValid)
            {
                model.CartItems = cart;
                model.TotalAmount = cart.Sum(i => i.LineTotal);
                return View(model);
            }
            try
            {
                var checkout = await _payments.CheckoutAsync(userId, model.SelectedAddressId, model.RequestId, cart);
                HttpContext.Session.Remove(CartSessionKey);
                return Redirect(checkout.Url);
            }
            catch (CheckoutException ex)
            {
                ModelState.AddModelError("", ex.Message);
            }
            catch (DbUpdateConcurrencyException)
            {
                ModelState.AddModelError("", "Stock levels changed. Please review your cart.");
            }
            catch (Exception ex)
            {
                HttpContext.RequestServices.GetRequiredService<ILogger<OrderController>>()
                    .LogError("Checkout {RequestId} interrupted by {ErrorType}", model.RequestId, ex.GetType().Name);
                ModelState.AddModelError("", "Checkout interrupted. Retry this form to resume the same payment.");
            }
            model.CartItems = cart;
            model.TotalAmount = cart.Sum(i => i.LineTotal);
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancel(int id, bool refund = false)
        {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId)) return Challenge();
            try
            {
                var target = refund ? OrderStatus.Refunded : OrderStatus.Cancelled;
                if (await _payments.ChangeStatusAsync(id, target, userId))
                    TempData["SuccessMessage"] = refund ? "Your order has been refunded." : "Your order has been cancelled successfully.";
                else
                    TempData["ErrorMessage"] = "Order cannot be cancelled. It might have already been processed or shipped.";
            }
            catch (RefundException ex)
            {
                TempData["ErrorMessage"] = ex.Message;
            }
            catch (DbUpdateConcurrencyException)
            {
                TempData["ErrorMessage"] = "Order status changed while cancelling. Please refresh and try again.";
            }
            return RedirectToAction(nameof(Index));
        }
    }
}

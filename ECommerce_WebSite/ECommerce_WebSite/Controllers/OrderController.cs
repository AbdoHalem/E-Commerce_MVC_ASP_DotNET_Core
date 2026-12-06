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

        public OrderController(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }
        // ========================== Actions ==========================
        /**
         * GET: /Order/Index
         * Displays the list of orders for the current user.
         */
        public async Task<IActionResult> Index()
        {
            string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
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
            // ==========================================
            // ATOMIC TRANSACTION & CONCURRENCY SAFE CHECKOUT
            // ==========================================
            await using var transaction = await _unitOfWork.BeginTransactionAsync();
            try
            {
                // Fetch all required products in ONE query (tracked for stock update)
                var productIds = cart.Select(c => c.ProductId).Distinct().ToList();
                var productsList = await _unitOfWork.productRepo.FindAllAsync(
                    p => productIds.Contains(p.Id),
                    asNoTracking: false); // Must be tracked so EF Core tracks StockQuantity & RowVersion

                var productsDict = productsList.ToDictionary(p => p.Id);

                decimal calculatedTotal = 0m;
                var orderItemsToAdd = new List<Order_Item>();

                foreach (var item in cart)
                {
                    if (!productsDict.TryGetValue(item.ProductId, out var product) || !product.IsActive)
                    {
                        await transaction.RollbackAsync();
                        ModelState.AddModelError("", $"Sorry, '{item.ProductName}' is no longer available.");
                        model.CartItems = cart;
                        model.TotalAmount = cart.Sum(i => i.LineTotal);
                        return View(model);
                    }

                    if (item.Quantity <= 0 || product.StockQuantity < item.Quantity)
                    {
                        await transaction.RollbackAsync();
                        ModelState.AddModelError("", $"Sorry, '{product.Name}' only has {product.StockQuantity} left in stock.");
                        model.CartItems = cart;
                        model.TotalAmount = cart.Sum(i => i.LineTotal);
                        return View(model);
                    }

                    // Always calculate using fresh DB price, never trust session price
                    decimal unitPrice = product.Price;
                    decimal lineTotal = unitPrice * item.Quantity;
                    calculatedTotal += lineTotal;

                    // Decrease stock
                    product.StockQuantity -= item.Quantity;
                    _unitOfWork.productRepo.Update(product);

                    orderItemsToAdd.Add(new Order_Item
                    {
                        ProductId = product.Id,
                        UnitPrice = unitPrice,
                        Quantity = item.Quantity,
                        LineTotal = lineTotal
                    });
                }

                var newOrder = new Order
                {
                    UserId = userId,
                    ShippingAddressId = model.SelectedAddressId,
                    OrderNumber = "ORD-" + Guid.NewGuid().ToString("N")[..6].ToUpper(),
                    Status = OrderStatus.Pending,
                    OrderDate = DateTime.UtcNow, // Always store UTC
                    TotalAmount = calculatedTotal,
                    Items = orderItemsToAdd
                };

                _unitOfWork.orderRepo.Add(newOrder);

                await _unitOfWork.SaveTransactAsync();
                await transaction.CommitAsync();

                HttpContext.Session.Remove(CartSessionKey);
                TempData["SuccessMessage"] = $"Order {newOrder.OrderNumber} placed successfully!";
                return RedirectToAction(nameof(Index));
            }
            catch (DbUpdateConcurrencyException)
            {
                // Another user bought the last item at the exact same millisecond
                await transaction.RollbackAsync();
                ModelState.AddModelError("", "Stock levels changed while processing your order. Please review your cart and try again.");
                model.CartItems = cart;
                model.TotalAmount = cart.Sum(i => i.LineTotal);
                return View(model);
            }
            catch (Exception)
            {
                await transaction.RollbackAsync();
                ModelState.AddModelError("", "An unexpected error occurred while placing your order. Please try again.");
                model.CartItems = cart;
                model.TotalAmount = cart.Sum(i => i.LineTotal);
                return View(model);
            }
        }

        /**
         * POST: /Order/Cancel
         * Cancels a pending order and restores the products stock.
         */
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancel(int id)
        {
            string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var order = await _unitOfWork.orderRepo.GetByIdAsync(id);

            // Security check: Order exists, belongs to the logged-in user, and is still Pending
            if (order != null && order.UserId == userId && order.Status == OrderStatus.Pending)
            {
                await using var transaction = await _unitOfWork.BeginTransactionAsync();
                try
                {
                    order.Status = OrderStatus.Cancelled;
                    _unitOfWork.orderRepo.Update(order);

                    // Fetch items with tracked Product entities so stock restoration is saved properly
                    var orderItems = await _unitOfWork.orderItemRepo.FindAllAsync(
                        oi => oi.OrderId == id,
                        asNoTracking: false,
                        oi => oi.Product);

                    foreach (var item in orderItems)
                    {
                        if (item.Product != null)
                        {
                            item.Product.StockQuantity += item.Quantity;
                            _unitOfWork.productRepo.Update(item.Product);
                        }
                    }

                    await _unitOfWork.SaveTransactAsync();
                    await transaction.CommitAsync();
                    TempData["SuccessMessage"] = "Your order has been cancelled successfully.";
                }
                catch (DbUpdateConcurrencyException)
                {
                    await transaction.RollbackAsync();
                    TempData["ErrorMessage"] = "Order status changed while cancelling. Please refresh and try again.";
                }
            }
            else
            {
                TempData["ErrorMessage"] = "Order cannot be cancelled. It might have already been processed or shipped.";
            }
            return RedirectToAction("Index");
        }
    }
}

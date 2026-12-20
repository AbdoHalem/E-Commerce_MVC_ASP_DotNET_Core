using ECommerce_WebSite.Payments;
using ECommerce_WebSite.Areas.Admin.ViewModels;
using Entities.Models;
using Entities.UnitOfWork;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ECommerce_WebSite.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Roles = "Admin")]
    public class OrderController : Controller
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IOrderPaymentService _payments;
        public OrderController(IUnitOfWork unitOfWork, IOrderPaymentService payments)
        {
            _unitOfWork = unitOfWork;
            _payments = payments;
        }

        // ======================== Actions ========================
        /**
         * INDEX: List all orders in the system
         */
        public async Task<IActionResult> Index(int page = 1)
        {
            const int pageSize = 10;
            if (page < 1) 
                page = 1;

            // Fetch all orders and order them by the most recent first
            var ordersQuery = _unitOfWork.orderRepo
                .Query()
                .OrderByDescending(o => o.OrderDate);

            int totalItems = await ordersQuery.CountAsync();
            int totalPages = totalItems == 0 ? 1 : (int)Math.Ceiling(totalItems / (double)pageSize);
            if (page > totalPages) page = totalPages;

            var allOrders = await ordersQuery
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync();

            ViewBag.CurrentPage = page;
            ViewBag.TotalPages = totalPages;
            return View(allOrders);
        }

        /// <summary>
        /// View order items and shipping info
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<IActionResult> Details(int id)
        {
            var order = await _unitOfWork.orderRepo.GetByIdAsync(id);
            if (order == null)
                return NotFound();

            // Fetch related data
            var orderItems = await _unitOfWork.orderItemRepo.FindAllAsync(
                oi => oi.OrderId == id,
                asNoTracking: true,
                oi => oi.Product);

            var address = await _unitOfWork.addressRepo.GetByIdAsync(order.ShippingAddressId);

            var payment = await _unitOfWork.paymentRepo.Query(p => p.OrderId == id).SingleOrDefaultAsync();
            var viewModel = new AdminOrderDetailsVM
            {
                OrderId = order.Id,
                OrderNumber = order.OrderNumber,
                OrderDate = order.OrderDate,
                TotalAmount = order.TotalAmount,
                Status = order.Status,
                PaymentStatus = payment?.Status,
                ReviewReason = payment?.ReviewReason,
                PaymentIntentId = payment?.PaymentIntentId,
                CheckoutSessionId = payment?.CheckoutSessionId,
                ShippingAddress = address!,
                Items = orderItems
            };
            return View(viewModel);
        }

        /// <summary>
        /// Change order status
        /// </summary>
        /// <param name="orderId"></param>
        /// <param name="newStatus"></param>
        /// <returns></returns>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateStatus(int orderId, OrderStatus newStatus)
        {
            try
            {
                if (!await _payments.ChangeStatusAsync(orderId, newStatus, customer: null, admin: User.IsInRole("Admin")))
                    return BadRequest("Invalid order transition.");
                TempData["SuccessMessage"] = $"Order status successfully updated to {newStatus}!";
            }
            catch (RefundException ex)
            {
                TempData["ErrorMessage"] = ex.Message;
            }
            catch (DbUpdateConcurrencyException)
            {
                TempData["ErrorMessage"] = "Order or stock was modified concurrently. Please refresh and try again.";
            }

            return RedirectToAction(nameof(Details), new { id = orderId });
        }
    }
}

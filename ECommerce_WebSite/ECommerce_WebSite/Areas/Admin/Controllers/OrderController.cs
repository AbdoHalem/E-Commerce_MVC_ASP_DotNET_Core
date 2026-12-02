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
        public OrderController(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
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

        /**
         * DETAILS: View order items and shipping info
         */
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

            var viewModel = new AdminOrderDetailsVM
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
         * UPDATE STATUS: Change order status
         */
        // ==========================================
        // UPDATE STATUS: Change order status
        // ==========================================
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> UpdateStatus(int orderId, OrderStatus newStatus)
        {
            var order = await _unitOfWork.orderRepo.GetByIdAsync(orderId);
            if (order == null)
                return NotFound();

            await using var transaction = await _unitOfWork.BeginTransactionAsync();
            try
            {
                // Restore stock atomically if cancelling a non-cancelled order
                if (newStatus == OrderStatus.Cancelled && order.Status != OrderStatus.Cancelled)
                {
                    var orderItems = await _unitOfWork.orderItemRepo.FindAllAsync(
                        oi => oi.OrderId == orderId,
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
                }

                order.Status = newStatus;
                _unitOfWork.orderRepo.Update(order);

                await _unitOfWork.SaveTransactAsync();
                await transaction.CommitAsync();

                TempData["SuccessMessage"] = $"Order status successfully updated to {newStatus}!";
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync();
                TempData["ErrorMessage"] = "Order or stock was modified concurrently. Please refresh and try again.";
            }

            return RedirectToAction(nameof(Details), new { id = orderId });
        }
    }
}

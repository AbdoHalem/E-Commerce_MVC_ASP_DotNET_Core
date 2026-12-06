using ECommerce_WebSite.Extensions;
using ECommerce_WebSite.Models.ViewModels;
using Entities.UnitOfWork;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ECommerce_WebSite.Controllers
{
    public class CartController : Controller
    {
        private readonly IUnitOfWork _unitOfWork;
        private const string CartSessionKey = "MyCartSession";

        public CartController(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }
        // =================== Actions ===================
        /// <summary>
        /// GET: /Cart/Index
        /// Displays the cart contents and totals.
        /// </summary>
        /// <returns></returns>
        public IActionResult Index()
        {
            // Retrieve cart from session, or create a new empty one if it doesn't exist
            var cart = HttpContext.Session.GetJson<List<CartItemVM>>(CartSessionKey) ?? new List<CartItemVM>();
            // Pass data to the view using the CartVM
            var viewModel = new CartVM
            {
                Items = cart
            };
            return View(viewModel);
        }

        /// <summary>
        /// POST: /Cart/Add
        /// Adds a product to the session cart.
        /// </summary>
        /// <param name="productId"></param>
        /// <param name="quantity"></param>
        /// <returns></returns>
        [HttpPost]
        [EnableRateLimiting("cart")]
        public async Task<IActionResult> Add(int productId, int quantity = 1)
        {
            if (quantity < 1)
            {
                TempData["Error"] = "Quantity must be more than 0";
                return RedirectToAction("Index", "Catalog");
            }

            // 1. Fetch the product from the database using UnitOfWork
            var product = await _unitOfWork.productRepo.GetByIdAsync(productId);
            if (product == null || !product.IsActive)
                return NotFound();

            // 2. Retrieve existing cart from session
            var cart = HttpContext.Session.GetJson<List<CartItemVM>>(CartSessionKey) ?? new List<CartItemVM>(); 
            // 3. Check if the product is already in the cart
            var existingItem = cart.FirstOrDefault(c => c.ProductId == productId);
            if(existingItem != null)
            {
                // If it exists, just increase the quantity (Check stock first)
                if(existingItem.Quantity + quantity <= product.StockQuantity)
                {
                    existingItem.Quantity += quantity;
                }
                else
                {
                    TempData["Error"] = $"Sorry, only {product.StockQuantity} items available in stock.";
                    return RedirectToAction("Details", "Catalog", new { id = product.Id });
                }
            }
            else
            {
                // If it's new, add it to the cart list
                if(quantity <= product.StockQuantity)
                {
                    cart.Add(new CartItemVM
                    {
                        ProductId = product.Id,
                        ProductName = product.Name,
                        Price = product.Price,
                        Quantity = quantity
                    });
                }
                else
                {
                    TempData["Error"] = $"Sorry, only {product.StockQuantity} items available in stock.";
                    return RedirectToAction("Details", "Catalog", new { id = product.Id });
                }
            }
            // 4. Save the updated cart back to the session
            HttpContext.Session.SetJson(CartSessionKey, cart);
            return RedirectToAction("Index");
        }

        /// <summary>
        /// POST: /Cart/Update.
        /// Updates the quantity of a specific item in the cart.
        /// </summary>
        /// <param name="productId"></param>
        /// <param name="quantity"></param>
        /// <returns></returns>
        [HttpPost]
        [EnableRateLimiting("cart")]
        public async Task<IActionResult> Update(int productId, int quantity)
        {
            if (quantity < 1)
                return BadRequest("Quantity must be more than 0.");

            var cart = HttpContext.Session.GetJson<List<CartItemVM>>(CartSessionKey);
            if(cart != null)
            {
                var item = cart.FirstOrDefault(c => c.ProductId == productId);
                if(item != null)
                {
                    // Fetch product again to ensure they don't exceed stock limit
                    var product = await _unitOfWork.productRepo.GetByIdAsync(productId);
                    if (product != null && quantity <= product.StockQuantity)
                    {
                        item.Quantity = quantity;
                        HttpContext.Session.SetJson(CartSessionKey, cart);
                    }
                    else if (product != null)
                    {
                        TempData["Error"] = $"Sorry, only {product.StockQuantity} items available in stock.";
                    }
                }
            }
            return RedirectToAction("Index");
        }

        /// <summary>
        /// POST: /Cart/Remove
        /// Removes a specific item from the cart.
        /// </summary>
        /// <param name="productId"></param>
        /// <returns></returns>
        [HttpPost]
        [EnableRateLimiting("cart")]
        public IActionResult Remove(int productId)
        {
            var cart = HttpContext.Session.GetJson<List<CartItemVM>>(CartSessionKey);
            if(cart != null)
            {
                // Remove all items that match the productId
                cart.RemoveAll(c => c.ProductId == productId);
                // Save back to session
                HttpContext.Session.SetJson(CartSessionKey, cart);
            }
            return RedirectToAction("Index");
        }
    }
}

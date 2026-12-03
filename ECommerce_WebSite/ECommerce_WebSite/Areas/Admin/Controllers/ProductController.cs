using ECommerce_WebSite.Areas.Admin.ViewModels;
using ECommerce_WebSite.Extensions;
using ECommerce_WebSite.Services;
using Entities.Models;
using Entities.UnitOfWork;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ECommerce_WebSite.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Roles = "Admin")]
    public class ProductController : Controller
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IImageStorageService _imageStorage;

        public ProductController(IUnitOfWork unitOfWork, IImageStorageService imageStorage)
        {
            _unitOfWork = unitOfWork;
            _imageStorage = imageStorage;
        }

        // ===================== Actions =====================
        /**
         * INDEX: List all products
         */
        public async Task<IActionResult> Index(int page = 1)
        {
            const int pageSize = 10;
            if (page < 1)
                page = 1;

            var productQuery = _unitOfWork.productRepo
               .Query().OrderByDescending(p => p.Id);

            int totalItems = await productQuery.CountAsync();
            int totalPages = totalItems == 0 ? 1 : (int)Math.Ceiling(totalItems / (double)pageSize);
            if (page > totalPages)
                page = totalPages;

            var products = await productQuery.Skip((page - 1) * pageSize)
                .Take(pageSize).ToListAsync();

            // Pass categories to the view using ViewBag to display category names instead of IDs
            ViewBag.Categories = await _unitOfWork.categoryRepo.GetAllAsync();
            ViewBag.CurrentPage = page;
            ViewBag.TotalPages = totalPages;
            return View(products);
        }

        /**
         * CREATE: Show form & Save new product
         */
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            ViewBag.CategoriesList = await _unitOfWork.categoryRepo.GetAllAsync();
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(6_000_000)]   // Reject requests larger than ~6MB early
        public async Task<IActionResult> Create(ProductVM model)
        {
            if (ModelState.IsValid)
            {
                string imageUrl = "/images/products/default.png";

                // 1. Validate and save uploaded image securely
                if (model.ImageFile != null)
                {
                    var (ok, error, ext) = await ImageUploadValidator.ValidateAsync(model.ImageFile);
                    if (!ok)
                    {
                        ModelState.AddModelError(nameof(model.ImageFile), error!);
                        ViewBag.CategoriesList = await _unitOfWork.categoryRepo.GetAllAsync();
                        return View(model);
                    }

                    // 2. Upload securely to Cloudinary 'products' folder
                    imageUrl = await _imageStorage.UploadProductImageAsync(model.ImageFile, model.Name);
                }

                var newProduct = new Product
                {
                    Name = model.Name,
                    SKU = model.SKU,
                    Price = model.Price,
                    StockQuantity = model.StockQuantity,
                    IsActive = model.IsActive,
                    Description = model.Description,
                    CategoryId = model.CategoryId,
                    ImageUrl = imageUrl,
                    CreatedAt = DateTime.UtcNow
                };

                // 3. Save to database
                _unitOfWork.productRepo.Add(newProduct);
                await _unitOfWork.SaveTransactAsync();

                TempData["SuccessMessage"] = "Product created successfully!";
                return RedirectToAction(nameof(Index));
            }

            ViewBag.CategoriesList = await _unitOfWork.categoryRepo.GetAllAsync();
            return View(model);
        }

        /**
         * EDIT: Show form & Update product
         */
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var product = await _unitOfWork.productRepo.GetByIdAsync(id);
            if (product == null)
                return NotFound();

            var model = new ProductVM
            {
                Id = product.Id,
                Name = product.Name,
                SKU = product.SKU,
                Price = product.Price,
                StockQuantity = product.StockQuantity,
                IsActive = product.IsActive,
                Description = product.Description,
                CategoryId = product.CategoryId,
                ImageUrl = product.ImageUrl // Pass the existing image path to display it
            };
            ViewBag.CategoriesList = await _unitOfWork.categoryRepo.GetAllAsync();
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(6_000_000)]
        public async Task<IActionResult> Edit(ProductVM model)
        {
            if(ModelState.IsValid)
            {
                var product = await _unitOfWork.productRepo.GetByIdAsync(model.Id);
                if (product == null)
                    return NotFound();

                // 1. Validate new image FIRST before deleting the old one
                if (model.ImageFile != null)
                {
                    var (ok, error, ext) = await ImageUploadValidator.ValidateAsync(model.ImageFile);
                    if (!ok)
                    {
                        ModelState.AddModelError(nameof(model.ImageFile), error!);
                        ViewBag.CategoriesList = await _unitOfWork.categoryRepo.GetAllAsync();
                        return View(model);
                    }
                    // 2. Upload new image to Cloudinary, then delete old image
                    string newImageUrl = await _imageStorage.UploadProductImageAsync(model.ImageFile, model.Name);
                    await _imageStorage.DeleteImageAsync(product.ImageUrl);
                    product.ImageUrl = newImageUrl;
                }

                // 2. Update other properties
                product.Name = model.Name;
                product.SKU = model.SKU;
                product.Price = model.Price;
                product.StockQuantity = model.StockQuantity;
                product.IsActive = model.IsActive;
                product.Description = model.Description;
                product.CategoryId = model.CategoryId;

                // 3. Save changes
                _unitOfWork.productRepo.Update(product);
                await _unitOfWork.SaveTransactAsync();

                TempData["SuccessMessage"] = "Product updated successfully!";
                return RedirectToAction(nameof(Index));
            }

            ViewBag.CategoriesList = await _unitOfWork.categoryRepo.GetAllAsync();
            return View(model);
        }

        /**
         * DELETE: Remove product
         */
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            var product = await _unitOfWork.productRepo.GetByIdAsync(id);
            if (product != null)
            {
                // Check if product is in any orders before deleting (Business Rule)
                bool hasOrders = await _unitOfWork.orderItemRepo
                    .Query(oi => oi.ProductId == id)
                    .AnyAsync();

                if (hasOrders)
                {
                    TempData["ErrorMessage"] = "Cannot delete this product because it has been ordered by customers. You can mark it as 'Inactive' instead.";
                    return RedirectToAction(nameof(Index));
                }

                // Delete image from Cloudinary CDN
                await _imageStorage.DeleteImageAsync(product.ImageUrl);

                // Delete from DB
                await _unitOfWork.productRepo.DeleteAsync(id);
                await _unitOfWork.SaveTransactAsync();
                TempData["SuccessMessage"] = "Product deleted successfully!";
            }
            return RedirectToAction(nameof(Index));
        }
    }
}

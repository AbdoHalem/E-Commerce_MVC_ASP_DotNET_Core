using ECommerce_WebSite.Areas.Admin.ViewModels;
using ECommerce_WebSite.Extensions;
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
        private readonly IWebHostEnvironment _webHostEnvironment;

        public ProductController(IUnitOfWork unitOfWork, IWebHostEnvironment webHostEnvironment)
        {
            _unitOfWork = unitOfWork;
            _webHostEnvironment = webHostEnvironment;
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

                    string uploadsFolder = Path.Combine(_webHostEnvironment.WebRootPath, "images", "products");
                    Directory.CreateDirectory(uploadsFolder);

                    // Use strictly a GUID + validated extension (never trust user's FileName)
                    string safeFileName = $"{Guid.NewGuid():N}{ext}";
                    string filePath = Path.Combine(uploadsFolder, safeFileName);

                    await using (var fileStream = new FileStream(filePath, FileMode.Create))
                    {
                        await model.ImageFile.CopyToAsync(fileStream);
                    }

                    imageUrl = "/images/products/" + safeFileName;
                }

                // 2. Map ViewModel to Entity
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
                    // Delete old image only after new image passed validation
                    if (!string.IsNullOrEmpty(product.ImageUrl) && product.ImageUrl != "/images/products/default.png")
                    {
                        string oldImagePath = Path.Combine(_webHostEnvironment.WebRootPath, product.ImageUrl.TrimStart('/'));
                        if (System.IO.File.Exists(oldImagePath))
                        {
                            System.IO.File.Delete(oldImagePath);
                        }
                    }

                    // Save the new image
                    string uploadsFolder = Path.Combine(_webHostEnvironment.WebRootPath, "images", "products");
                    Directory.CreateDirectory(uploadsFolder);

                    string safeFileName = $"{Guid.NewGuid():N}{ext}";
                    string filePath = Path.Combine(uploadsFolder, safeFileName);
                    await using (var fileStream = new FileStream(filePath, FileMode.Create))
                    {
                        model.ImageFile.CopyTo(fileStream);
                    }

                    // Update the entity with the new image path
                    product.ImageUrl = "/images/products/" + safeFileName;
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
                // Delete the image file from the server
                if (!string.IsNullOrEmpty(product.ImageUrl) && product.ImageUrl != "/images/products/default.png")
                {
                    string imagePath = Path.Combine(_webHostEnvironment.WebRootPath, product.ImageUrl.TrimStart('/'));
                    if (System.IO.File.Exists(imagePath))
                    {
                        System.IO.File.Delete(imagePath);
                    }
                }
                // Delete from DB
                await _unitOfWork.productRepo.DeleteAsync(id);
                await _unitOfWork.SaveTransactAsync();
                TempData["SuccessMessage"] = "Product deleted successfully!";
            }
            return RedirectToAction(nameof(Index));
        }
    }
}

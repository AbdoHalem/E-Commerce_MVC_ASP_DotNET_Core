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
    public class CategoryController : Controller
    {
        private readonly IUnitOfWork _unitOfWork;
        public CategoryController(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        // ============================ Actions ============================
        /**
         * INDEX: List all categories
         */
        public async Task<IActionResult> Index()
        {
            var categories = await _unitOfWork.categoryRepo.GetAllAsync();
            return View(categories);
        }

        /**
         * CREATE: Show form & Save new category
         */
        [HttpGet]
        public async Task<IActionResult> Create()
        {
            // Pass all categories to the view in case we want to select a Parent Category
            ViewBag.CategoriesList = await _unitOfWork.categoryRepo.GetAllAsync();
            return View();
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(CategoryVM model)
        {
            if(ModelState.IsValid)
            {
                // Map ViewModel to Entity
                var newCategory = new Category
                {
                    Name = model.Name!,
                    ParentCategoryId = model.ParentCategoryId
                };
                _unitOfWork.categoryRepo.Add(newCategory);
                await _unitOfWork.SaveTransactAsync();
                TempData["SuccessMessage"] = "Category created successfully!";
                return RedirectToAction(nameof(Index));
            }
            ViewBag.CategoriesList = await _unitOfWork.categoryRepo.GetAllAsync();
            return View(model);
        }

        /**
         * EDIT: Show form & Update category
         */
        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var category = await _unitOfWork.categoryRepo.GetByIdAsync(id);
            if (category == null)
                return NotFound();

            var model = new CategoryVM
            {
                Id = category.Id,
                Name = category.Name,
                ParentCategoryId = category.ParentCategoryId
            };
            // Pass other categories for the parent dropdown, excluding the current one
            ViewBag.CategoriesList = await _unitOfWork.categoryRepo.FindAllAsync(c => c.Id != id);
            return View(model);
        }

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(CategoryVM model)
        {
            if (ModelState.IsValid)
            {
                var category = await _unitOfWork.categoryRepo.GetByIdAsync(model.Id);
                if (category == null)
                    return NotFound();

                category.Name = model.Name!;
                category.ParentCategoryId = model.ParentCategoryId;

                _unitOfWork.categoryRepo.Update(category);
                await _unitOfWork.SaveTransactAsync();

                TempData["SuccessMessage"] = "Category updated successfully!";
                return RedirectToAction(nameof(Index));
            }
            ViewBag.CategoriesList = await _unitOfWork.categoryRepo.FindAllAsync(c => c.Id != model.Id);
            return View(model);
        }

        /**
         * DELETE: Remove category
         */
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Delete(int id)
        {
            // Check if there are any products linked to this category before deleting
            bool hasProducts = await _unitOfWork.productRepo
                .Query(p => p.CategoryId == id)
                .AnyAsync(); 

            if (hasProducts)
            {
                TempData["ErrorMessage"] = "Cannot delete this category because it contains products. Delete the products first.";
                return RedirectToAction(nameof(Index));
            }
            await _unitOfWork.categoryRepo.DeleteAsync(id);
            await _unitOfWork.SaveTransactAsync();
            TempData["SuccessMessage"] = "Category deleted successfully!";
            return RedirectToAction(nameof(Index));
        }
    }
}

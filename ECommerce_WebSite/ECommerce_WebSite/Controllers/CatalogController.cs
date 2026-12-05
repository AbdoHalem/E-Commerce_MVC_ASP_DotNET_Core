using ECommerce_WebSite.Models.ViewModels;
using Entities.UnitOfWork;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ECommerce_WebSite.Controllers
{
    [AllowAnonymous]
    public class CatalogController : Controller
    {
        private readonly IUnitOfWork _unitOfWork;

        public CatalogController(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        /// <summary>
        /// GET: /Catalog/Index
        /// Browses products, filters by category, searches, and paginates directly in SQL.
        /// </summary>
        /// <param name="categoryId"></param>
        /// <param name="q"></param>
        /// <param name="sort"></param>
        /// <param name="page"></param>
        /// <returns></returns>
        public async Task<IActionResult> Index(int? categoryId, string? q, string? sort, int page = 1)
        {
            /**
             * q: Search Query
             */
            int pageSize = 6; // Number of products per page
            if (page < 1) 
                page = 1;

            // 1. Start deferred IQueryable (AsNoTracking) — executes in SQL, not memory
            var productsQuery = _unitOfWork.productRepo.Query(p => p.IsActive);

            // 2. Filter by Category if the user clicked on one
            if (categoryId.HasValue && categoryId.Value > 0)
            {
                productsQuery = productsQuery.Where(p => p.CategoryId == categoryId.Value);
            }

            // 3. Search by name or description (SQL Server default collation is case-insensitive)
            if (!string.IsNullOrWhiteSpace(q))
            {
                string term = q.Trim();
                productsQuery = productsQuery.Where(p => p.Name.Contains(term) || p.Description.Contains(term));
            }

            // 4. Sort the products
            productsQuery = sort switch
            {
                "price_asc" => productsQuery.OrderBy(p => p.Price),
                "price_desc" => productsQuery.OrderByDescending(p => p.Price),
                "name_asc" => productsQuery.OrderBy(p => p.Name),
                _ => productsQuery.OrderByDescending(p => p.Id),   // Default: Newest first
            };

            // 5. Calculate pagination metrics BEFORE applying Skip and Take
            int totalItems = await productsQuery.CountAsync();
            int totalPages = totalItems == 0 ? 1 : (int)Math.Ceiling(totalItems / (double)pageSize);
            if (page > totalPages) 
                page = totalPages;

            // 6. Skip the previous pages and take only the items for the current page
            var pagedProducts = await productsQuery
                .Skip((page - 1) * pageSize)
                .Take(pageSize).ToListAsync();

            var categories = await _unitOfWork.categoryRepo.GetAllAsync();

            // 7. Map to ProductListVM
            var viewModel = new ProductListVM
            {
                Products = pagedProducts,
                CurrentCategoryId = categoryId,
                SearchQuery = q ?? string.Empty,
                CurrentSort = sort ?? string.Empty,
                CurrentPage = page,
                TotalPages = totalPages,
                Categories = categories
            };
            return View(viewModel);
        }

        /// <summary>
        /// GET: /Catalog/Details/5 shows the details of a product in the catalog.
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        public async Task<IActionResult> Details(int id)
        {
            // Fetch the product by ID
            var product = await _unitOfWork.productRepo
                .Query(p => p.Id == id && p.IsActive, p => p.Category)
                .FirstOrDefaultAsync();

            if (product == null || !product.IsActive)
            {
                return NotFound();
            }
            
            var viewModel = new ProductDetailsVM
            {
                Id = product.Id,
                Name = product.Name,
                SKU = product.SKU,
                Price = product.Price,
                Description = product.Description,
                StockQuantity = product.StockQuantity,
                // Eager Loading
                CategoryName = product.Category != null ? product.Category.Name : "Uncategorized",
                ImageUrl = product.ImageUrl
            };
            return View(viewModel);
        }
    }
}

using CloudinaryDotNet;
using CloudinaryDotNet.Actions;
using Microsoft.Extensions.Options;
using System.Text.RegularExpressions;

namespace ECommerce_WebSite.Services
{
    public class CloudinaryImageStorageService : IImageStorageService
    {
        private readonly Cloudinary _cloudinary;
        private readonly ILogger<CloudinaryImageStorageService> _logger;

        public CloudinaryImageStorageService(
            IOptions<CloudinarySettings> config,
            ILogger<CloudinaryImageStorageService> logger)
        {
            _logger = logger;
            var acc = new Account(
                config.Value.CloudName.Trim(),
                config.Value.ApiKey.Trim(),
                config.Value.ApiSecret.Trim()
            );
            _cloudinary = new Cloudinary(acc);
            _cloudinary.Api.Secure = true; // Always return HTTPS URLs
        }

        public async Task<string> UploadProductImageAsync(IFormFile file, string productName)
        {
            await using var stream = file.OpenReadStream();

            string slug = GenerateSlug(productName);
            string uniqueSuffix = Guid.NewGuid().ToString("N")[..6]; // 6 chars to avoid CDN cache/collisions
            string publicId = $"{slug}-{uniqueSuffix}";

            var uploadParams = new ImageUploadParams
            {
                File = new FileDescription(file.FileName, stream),
                Folder = "products",
                PublicId = publicId,
                Overwrite = false,
                // Auto-optimize quality and convert to modern format (WebP/AVIF)
                Transformation = new Transformation().Quality("auto").FetchFormat("auto")
            };

            var uploadResult = await _cloudinary.UploadAsync(uploadParams);

            if (uploadResult.Error != null)
            {
                _logger.LogError("Cloudinary upload failed: {Message}", uploadResult.Error.Message);
                throw new InvalidOperationException($"Image upload failed: {uploadResult.Error.Message}");
            }

            return uploadResult.SecureUrl.ToString();
        }

        public async Task DeleteImageAsync(string? imageUrl)
        {
            if (string.IsNullOrWhiteSpace(imageUrl) || !imageUrl.Contains("res.cloudinary.com"))
                return;

            try
            {
                // Extract PublicId from URL: e.g. https://res.cloudinary.com/qgcvfurn/image/upload/v123456/products/abc.jpg -> products/abc
                var uri = new Uri(imageUrl);
                var pathSegments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

                int uploadIndex = Array.IndexOf(pathSegments, "upload");
                if (uploadIndex >= 0 && uploadIndex + 2 < pathSegments.Length)
                {
                    // Skip "upload" and version segment (e.g. "v1733160000")
                    var publicIdWithExt = string.Join("/", pathSegments.Skip(uploadIndex + 2));
                    int lastDotIndex = publicIdWithExt.LastIndexOf('.');
                    string publicId = lastDotIndex > 0
                        ? publicIdWithExt[..lastDotIndex]
                        : publicIdWithExt;

                    var deleteParams = new DeletionParams(publicId);
                    await _cloudinary.DestroyAsync(deleteParams);
                }
            }
            catch (Exception ex)
            {
                // Log warning without breaking the main product edit/delete flow
                _logger.LogWarning(ex, "Failed to delete old image from Cloudinary: {ImageUrl}", imageUrl);
            }
        }

        #region Helper methods
        private static string GenerateSlug(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
                return "product";

            string slug = input.Trim().ToLowerInvariant();
            // Replace spaces with hyphens
            slug = Regex.Replace(slug, @"\s+", "-");
            // Keep only English letters, numbers, and hyphens
            slug = Regex.Replace(slug, @"[^a-z0-9\-]", "");
            // Collapse multiple hyphens into one
            slug = Regex.Replace(slug, @"-+", "-").Trim('-');

            if (string.IsNullOrEmpty(slug))
                return "product";

            // Limit slug length to 50 chars
            return slug.Length > 50 ? slug[..50].TrimEnd('-') : slug;
        }
        #endregion
    }
}

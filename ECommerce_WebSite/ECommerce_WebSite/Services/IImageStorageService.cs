namespace ECommerce_WebSite.Services
{
    public interface IImageStorageService
    {
        Task<string> UploadProductImageAsync(IFormFile file, string productName);
        Task DeleteImageAsync(string? imageUrl);
    }
}

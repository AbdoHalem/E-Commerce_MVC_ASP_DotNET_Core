namespace ECommerce_WebSite.Extensions
{
    public static class ImageUploadValidator
    {
        private const long MaxBytes = 5 * 1024 * 1024;   // 5 MB
        private static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".webp" };

        public static async Task<(bool Ok, string? Error, string? Ext)> ValidateAsync(IFormFile file)
        {
            if (file.Length == 0 || file.Length > MaxBytes)
                return (false, "Image size must be between 1 byte and 5 MB.", null);

            var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!AllowedExtensions.Contains(ext))
                return (false, "Only JPG, JPEG, PNG, or WebP images are allowed.", null);

            // Read the first 12 bytes (Magic Bytes) to verify actual file signature
            var header = new byte[12];
            await using var stream = file.OpenReadStream();
            if (await stream.ReadAsync(header, 0, header.Length) < 12)
                return (false, "Invalid or corrupted image file.", null);

            bool isJpeg = header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
            bool isPng = header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47;
            bool isWebp = header[0] == 0x52 && header[1] == 0x49 && header[2] == 0x46 && header[3] == 0x46
                       && header[8] == 0x57 && header[9] == 0x45 && header[10] == 0x42 && header[11] == 0x50;

            bool isValidContent = ext switch
            {
                ".jpg" or ".jpeg" => isJpeg,
                ".png" => isPng,
                ".webp" => isWebp,
                _ => false
            };

            return isValidContent
                ? (true, null, ext)
                : (false, "File content does not match its extension.", null);
        }
    }
}

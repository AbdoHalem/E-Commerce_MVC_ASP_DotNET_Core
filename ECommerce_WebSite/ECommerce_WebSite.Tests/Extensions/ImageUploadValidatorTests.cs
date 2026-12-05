using ECommerce_WebSite.Extensions;
using FluentAssertions;
using Microsoft.AspNetCore.Http;

namespace ECommerce_WebSite.Tests.Extensions
{
    public class ImageUploadValidatorTests
    {
        /// <summary>
        /// Helper method to create an in-memory IFormFile with exact bytes and filename
        /// </summary>
        /// <param name="content"></param>
        /// <param name="fileName"></param>
        /// <param name="contentType"></param>
        /// <returns></returns>
        private static IFormFile CreateFakeFormFile(byte[] content, string fileName, string contentType = "image/jpeg")
        {
            var stream = new MemoryStream(content);
            return new FormFile(stream, 0, content.Length, "ImageFile", fileName)
            {
                Headers = new HeaderDictionary(),
                ContentType = contentType
            };
        }

        [Theory]
        [InlineData("laptop.jpg", ".jpg")]
        [InlineData("laptop.jpeg", ".jpeg")]
        [InlineData("LAPTOP.JPG", ".jpg")] // Case-insensitivity check
        public async Task ValidateAsync_ValidJpegFile_ReturnsSuccess(string fileName, string expectedExt)
        {
            // Arrange: Minimum 12 bytes starting with JPEG magic bytes (FF D8 FF)
            byte[] jpegBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];
            var file = CreateFakeFormFile(jpegBytes, fileName, "image/jpeg");

            // Act
            var (ok, error, ext) = await ImageUploadValidator.ValidateAsync(file);

            // Assert
            ok.Should().BeTrue();
            error.Should().BeNull();
            ext.Should().Be(expectedExt);
        }

        [Fact]
        public async Task ValidateAsync_ValidPngFile_ReturnSuccess()
        {
            // Arrange: Minimum 12 bytes starting with PNG magic bytes (89 50 4E 47)
            byte[] pngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
            var file = CreateFakeFormFile(pngBytes, "watch.png", "image/png");

            // Act
            var (ok, error, ext) = await ImageUploadValidator.ValidateAsync(file);

            // Assert
            ok.Should().BeTrue();
            error.Should().BeNull();
            ext.Should().Be(".png");
        }

        [Fact]
        public async Task ValidateAsync_ValidWebpFile_ReturnsSuccess()
        {
            // Arrange: 12 bytes with RIFF (0..3) and WEBP (8..11) signatures
            byte[] webpBytes =
            [
                0x52, 0x49, 0x46, 0x46, // "RIFF"
                0x24, 0x00, 0x00, 0x00, // File size placeholder
                0x57, 0x45, 0x42, 0x50  // "WEBP"
            ];
            var file = CreateFakeFormFile(webpBytes, "phone.webp", "image/webp");

            // Act
            var (ok, error, ext) = await ImageUploadValidator.ValidateAsync(file);

            // Assert
            ok.Should().BeTrue();
            error.Should().BeNull();
            ext.Should().Be(".webp");
        }

        [Fact]
        public async Task ValidateAsync_ExecutableDisguisedAsJpg_ReturnsFailure()
        {
            // Arrange: 12+ bytes starting with Windows EXE ("MZ" -> 4D 5A) renamed to .jpg
            byte[] exeBytes = [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00];
            var maliciousFile = CreateFakeFormFile(exeBytes, "virus.jpg", "image/jpeg");

            // Act
            var (ok, error, ext) = await ImageUploadValidator.ValidateAsync(maliciousFile);

            // Assert
            ok.Should().BeFalse();
            error.Should().Be("File content does not match its extension.");
            ext.Should().BeNull();
        }

        [Theory]
        [InlineData("document.pdf")]
        [InlineData("vector.svg")]
        [InlineData("animation.gif")]
        [InlineData("noextension")]
        public async Task ValidateAsync_DisallowedExtension_ReturnsExtensionError(string fileName)
        {
            // Arrange
            byte[] dummyBytes = new byte[12];
            var file = CreateFakeFormFile(dummyBytes, fileName);

            // Act
            var (ok, error, ext) = await ImageUploadValidator.ValidateAsync(file);

            // Assert
            ok.Should().BeFalse();
            error.Should().Be("Only JPG, JPEG, PNG, or WebP images are allowed.");
            ext.Should().BeNull();
        }

        [Fact]
        public async Task ValidateAsync_CorruptedFileLessThan12Bytes_ReturnsCorruptedError()
        {
            // Arrange: Valid JPEG start, but truncated at 6 bytes
            byte[] truncatedBytes = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10];
            var file = CreateFakeFormFile(truncatedBytes, "corrupted.jpg");

            // Act
            var (ok, error, ext) = await ImageUploadValidator.ValidateAsync(file);

            // Assert
            ok.Should().BeFalse();
            error.Should().Be("Invalid or corrupted image file.");
            ext.Should().BeNull();
        }

        [Fact]
        public async Task ValidateAsync_EmptyFile_ReturnsFailure()
        {
            // Arrange
            byte[] emptyBytes = [];
            var emptyFile = CreateFakeFormFile(emptyBytes, "empty.jpg");

            // Act
            var (ok, error, ext) = await ImageUploadValidator.ValidateAsync(emptyFile);

            // Assert
            ok.Should().BeFalse();
            error.Should().Be("Image size must be between 1 byte and 5 MB.");
            ext.Should().BeNull();
        }

        [Fact]
        public async Task ValidateAsync_ExactMaxSize5MB_ReturnsSuccess()
        {
            // Arrange: Boundary test - exact 5 MB with valid JPEG header
            byte[] exactMaxBytes = new byte[5 * 1024 * 1024];
            exactMaxBytes[0] = 0xFF;
            exactMaxBytes[1] = 0xD8;
            exactMaxBytes[2] = 0xFF;
            var file = CreateFakeFormFile(exactMaxBytes, "exact5mb.jpg");

            // Act
            var (ok, error, ext) = await ImageUploadValidator.ValidateAsync(file);

            // Assert
            ok.Should().BeTrue();
            error.Should().BeNull();
            ext.Should().Be(".jpg");
        }

        [Fact]
        public async Task ValidateAsync_FileExceedsMaxSize_ReturnsFailure()
        {
            // Arrange: Boundary test - 5 MB + 1 byte
            byte[] oversizedBytes = new byte[(5 * 1024 * 1024) + 1];
            oversizedBytes[0] = 0xFF;
            oversizedBytes[1] = 0xD8;
            oversizedBytes[2] = 0xFF;
            var largeFile = CreateFakeFormFile(oversizedBytes, "huge.jpg");

            // Act
            var (ok, error, ext) = await ImageUploadValidator.ValidateAsync(largeFile);

            // Assert
            ok.Should().BeFalse();
            error.Should().Be("Image size must be between 1 byte and 5 MB.");
            ext.Should().BeNull();
        }
    }
}

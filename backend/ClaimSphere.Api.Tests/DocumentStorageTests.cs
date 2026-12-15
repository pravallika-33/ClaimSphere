using System.Text;
using ClaimSphere.Api.Services;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace ClaimSphere.Api.Tests;

public class LocalFileStorageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "claimsphere-storage-" + Guid.NewGuid());
    private readonly LocalFileStorage _storage;

    public LocalFileStorageTests()
    {
        _storage = new LocalFileStorage(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static async Task<string> ReadAll(Stream stream)
    {
        await using (stream)
        using (var reader = new StreamReader(stream))
        {
            return await reader.ReadToEndAsync();
        }
    }

    [Fact]
    public async Task Save_Read_Move_Delete_RoundTrip()
    {
        await _storage.SaveAsync(new MemoryStream(Encoding.UTF8.GetBytes("hello")), "uploads/drafts/7/a.pdf");
        Assert.True(await _storage.ExistsAsync("uploads/drafts/7/a.pdf"));
        Assert.Equal("hello", await ReadAll((await _storage.OpenReadAsync("uploads/drafts/7/a.pdf"))!));

        await _storage.MoveAsync("uploads/drafts/7/a.pdf", "uploads/42/a.pdf");
        Assert.False(await _storage.ExistsAsync("uploads/drafts/7/a.pdf"));
        Assert.Equal("hello", await ReadAll((await _storage.OpenReadAsync("uploads/42/a.pdf"))!));

        await _storage.DeleteAsync("uploads/42/a.pdf");
        Assert.Null(await _storage.OpenReadAsync("uploads/42/a.pdf"));

        await _storage.DeleteFolderAsync("uploads/drafts/7");
        Assert.False(Directory.Exists(Path.Combine(_root, "uploads", "drafts", "7")));
    }

    [Fact]
    public async Task MissingFiles_AreHandledQuietly()
    {
        Assert.Null(await _storage.OpenReadAsync("uploads/1/none.pdf"));
        Assert.False(await _storage.ExistsAsync("uploads/1/none.pdf"));
        await _storage.DeleteAsync("uploads/1/none.pdf");
        await _storage.DeleteFolderAsync("uploads/drafts/999");
    }

    [Theory]
    [InlineData("../secrets.txt")]
    [InlineData("uploads/../appsettings.json")]
    [InlineData("other/file.pdf")]
    [InlineData("/etc/passwd")]
    public async Task PathsOutsideUploads_AreRejected(string path)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _storage.SaveAsync(new MemoryStream(new byte[] { 1 }), path));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _storage.OpenReadAsync(path));
    }
}

public class DocumentFileValidatorTests
{
    private static IFormFile File(string name, byte[] content) =>
        new FormFile(new MemoryStream(content), 0, content.Length, "File", name);

    private static byte[] WithBody(byte[] header) => header.Concat(new byte[64]).ToArray();

    public static TheoryData<string, byte[]> ValidFiles => new()
    {
        { "estimate.pdf", WithBody("%PDF-1.7"u8.ToArray()) },
        { "photo.PNG", WithBody(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) },
        { "photo.jpg", WithBody(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }) },
        { "photo.jpeg", WithBody(new byte[] { 0xFF, 0xD8, 0xFF, 0xE1 }) },
    };

    [Theory]
    [MemberData(nameof(ValidFiles))]
    public async Task RealFiles_AreAccepted(string name, byte[] content) =>
        Assert.Null(await DocumentFileValidator.ValidateAsync(File(name, content)));

    [Fact]
    public async Task RenamedExecutable_IsRejected()
    {
        var executable = WithBody(new byte[] { 0x4D, 0x5A, 0x90, 0x00 }); // "MZ" Windows executable header
        Assert.Contains("does not match", await DocumentFileValidator.ValidateAsync(File("estimate.pdf", executable)));
    }

    [Fact]
    public async Task ImageRenamedToPdf_IsRejected()
    {
        var png = WithBody(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        Assert.Contains("does not match", await DocumentFileValidator.ValidateAsync(File("estimate.pdf", png)));
    }

    [Fact]
    public async Task Empty_Oversized_AndWrongExtension_AreRejected()
    {
        Assert.Contains("non-empty", await DocumentFileValidator.ValidateAsync(File("a.pdf", Array.Empty<byte>())));
        Assert.Contains("non-empty", await DocumentFileValidator.ValidateAsync(null));

        var oversized = new byte[DocumentFileValidator.MaxFileSizeBytes + 1];
        "%PDF-"u8.ToArray().CopyTo(oversized, 0);
        Assert.Contains("5 MB", await DocumentFileValidator.ValidateAsync(File("big.pdf", oversized)));

        Assert.Contains("Unsupported", await DocumentFileValidator.ValidateAsync(File("notes.docx", WithBody("%PDF-"u8.ToArray()))));
        Assert.Contains("Unsupported", await DocumentFileValidator.ValidateAsync(File("noextension", WithBody("%PDF-"u8.ToArray()))));
    }

    [Theory]
    [InlineData("uploads/1/a.pdf", "application/pdf")]
    [InlineData("x.JPG", "image/jpeg")]
    [InlineData("x.png", "image/png")]
    [InlineData("x.bin", "application/octet-stream")]
    public void ContentType_FollowsExtension(string path, string expected) =>
        Assert.Equal(expected, DocumentFileValidator.GetContentType(path));
}

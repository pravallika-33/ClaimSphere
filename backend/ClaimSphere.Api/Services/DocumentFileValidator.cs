namespace ClaimSphere.Api.Services;

// Shared upload rules for claim and draft documents: non-empty, at most 5 MB, an allowed
// extension, and file content whose leading bytes match that extension (so a renamed
// executable can't pass as a PDF or image).
public static class DocumentFileValidator
{
    public const long MaxFileSizeBytes = 5 * 1024 * 1024;

    private static readonly byte[] PdfSignature = "%PDF-"u8.ToArray();
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
    private static readonly byte[] JpegSignature = { 0xFF, 0xD8, 0xFF };

    private static readonly Dictionary<string, (string ContentType, byte[] Signature)> AllowedTypes =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = ("application/pdf", PdfSignature),
            [".png"] = ("image/png", PngSignature),
            [".jpg"] = ("image/jpeg", JpegSignature),
            [".jpeg"] = ("image/jpeg", JpegSignature),
        };

    // Null when the file is acceptable; otherwise the message to return to the caller.
    public static async Task<string?> ValidateAsync(IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            return "A non-empty file is required.";
        }

        if (file.Length > MaxFileSizeBytes)
        {
            return "File exceeds the 5 MB limit.";
        }

        var extension = Path.GetExtension(file.FileName);
        if (string.IsNullOrEmpty(extension) || !AllowedTypes.TryGetValue(extension, out var allowed))
        {
            return "Unsupported file type. Allowed types: .jpg, .jpeg, .png, .pdf.";
        }

        var header = new byte[allowed.Signature.Length];
        await using (var stream = file.OpenReadStream())
        {
            var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false);
            if (read < header.Length || !header.AsSpan().SequenceEqual(allowed.Signature))
            {
                return $"The file content does not match its {extension} extension.";
            }
        }

        return null;
    }

    public static string GetContentType(string fileNameOrPath) =>
        AllowedTypes.TryGetValue(Path.GetExtension(fileNameOrPath), out var allowed)
            ? allowed.ContentType
            : "application/octet-stream";
}

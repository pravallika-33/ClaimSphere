using System.Globalization;
using System.Numerics;
using SkiaSharp;

namespace ClaimSphere.Api.Services.Fraud;

// Perceptual hashing (pHash): a photo is shrunk to 32 x 32 grey pixels and transformed into its
// frequencies (a discrete cosine transform, as in JPEG). The 8 x 8 lowest frequencies describe the
// picture's overall shapes; each is compared with their median, giving 63 bits that describe what
// the picture looks like rather than its bytes. Resizing, recompressing or a small crop changes only
// a few bits, so two hashes within a few bits of each other are almost certainly the same photo.
public static class PhotoHash
{
    // Up to this many of the 63 bits may differ for "the same photo". Copies of the sample photos
    // (resized, recompressed, cropped a little) differ by about 6; different photos by 14 or more.
    public const int SamePhotoDistance = 10;
    public const int Bits = 63;

    // Stored as "p1:<hex>" so a future change of algorithm can tell old fingerprints apart.
    public const string Version = "p1:";

    private const int Size = 32;
    private const int Low = 8;

    private static readonly double[,] Cosines = BuildCosines();

    public static string? Compute(byte[] image)
    {
        using var data = SKData.CreateCopy(image);
        using var codec = SKCodec.Create(data);
        if (codec is null) return null;   // not a picture
        // A 32 x 32 fingerprint doesn't need every pixel: JPEGs decode straight to a smaller size.
        var info = codec.Info;
        var scale = Math.Min(1f, 256f / Math.Max(1, Math.Min(info.Width, info.Height)));
        var target = codec.GetScaledDimensions(scale);
        using var bitmap = new SKBitmap(new SKImageInfo(target.Width, target.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var result = codec.GetPixels(bitmap.Info, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput) || bitmap.Width < Size || bitmap.Height < Size) return null;

        using var small = bitmap.Resize(new SKImageInfo(Size, Size, SKColorType.Rgba8888), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        if (small is null) return null;
        var grey = new double[Size, Size];
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var c = small.GetPixel(x, y);
                grey[y, x] = 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue;
            }
        }

        // 2-D DCT, only the low frequencies: rows first, then columns.
        var rows = new double[Size, Low];
        for (var y = 0; y < Size; y++)
            for (var k = 0; k < Low; k++)
            {
                double sum = 0;
                for (var x = 0; x < Size; x++) sum += Cosines[k, x] * grey[y, x];
                rows[y, k] = sum;
            }
        var coefficients = new List<double>(Low * Low);
        for (var k = 0; k < Low; k++)
            for (var j = 0; j < Low; j++)
            {
                double sum = 0;
                for (var y = 0; y < Size; y++) sum += Cosines[k, y] * rows[y, j];
                coefficients.Add(sum);
            }

        // Leave out the first (the average brightness), compare the rest with their median.
        var values = coefficients.Skip(1).ToList();
        var median = values.OrderBy(v => v).ElementAt(values.Count / 2);
        ulong hash = 0;
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] > median) hash |= 1UL << i;
        }
        return Version + hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    public static bool IsCurrent(string? stored) => stored is not null && stored.StartsWith(Version, StringComparison.Ordinal);

    // How many of the bits differ, or null if either hash is missing or malformed.
    public static int? Distance(string? a, string? b) =>
        IsCurrent(a) && IsCurrent(b)
        && ulong.TryParse(a![Version.Length..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var x)
        && ulong.TryParse(b![Version.Length..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var y)
            ? BitOperations.PopCount(x ^ y)
            : null;

    private static double[,] BuildCosines()
    {
        var table = new double[Low, Size];
        for (var k = 0; k < Low; k++)
            for (var n = 0; n < Size; n++)
                table[k, n] = (k == 0 ? Math.Sqrt(1.0 / Size) : Math.Sqrt(2.0 / Size)) * Math.Cos(Math.PI * (2 * n + 1) * k / (2 * Size));
        return table;
    }
}

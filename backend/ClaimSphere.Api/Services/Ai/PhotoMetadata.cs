using System.Globalization;
using System.Text;

namespace ClaimSphere.Api.Services.Ai;

// When and where a photo was taken, from the camera's own data (EXIF) in a JPEG. Plain code,
// no AI. Phones record local time without a zone; it is used only as a suggestion the customer
// confirms, and later as a check (a photo taken before the incident date is worth a look).
public record PhotoMetadata(DateTime? TakenAt, double? Latitude, double? Longitude);

public static class PhotoMetadataReader
{
    private const int TagDateTime = 0x0132;
    private const int TagExifIfd = 0x8769;
    private const int TagGpsIfd = 0x8825;
    private const int TagDateTimeOriginal = 0x9003;
    private const int TagGpsLatitudeRef = 0x0001;
    private const int TagGpsLatitude = 0x0002;
    private const int TagGpsLongitudeRef = 0x0003;
    private const int TagGpsLongitude = 0x0004;

    // Null when the file is not a JPEG or carries no EXIF. Never throws on a damaged file.
    public static PhotoMetadata? Read(byte[] jpeg)
    {
        try
        {
            var tiff = FindExifTiff(jpeg);
            if (tiff is null)
            {
                return null;
            }

            var reader = new TiffReader(jpeg, tiff.Value.Start, tiff.Value.Length);
            var ifd0 = reader.ReadIfd(reader.FirstIfdOffset);

            DateTime? takenAt = null;
            if (ifd0.TryGetValue(TagExifIfd, out var exifEntry) && reader.ReadIfd(reader.UInt(exifEntry)) is { } exif
                && exif.TryGetValue(TagDateTimeOriginal, out var original))
            {
                takenAt = ParseExifDate(reader.Ascii(original));
            }
            if (takenAt is null && ifd0.TryGetValue(TagDateTime, out var modified))
            {
                takenAt = ParseExifDate(reader.Ascii(modified));
            }

            double? latitude = null, longitude = null;
            if (ifd0.TryGetValue(TagGpsIfd, out var gpsEntry) && reader.ReadIfd(reader.UInt(gpsEntry)) is { } gps
                && gps.TryGetValue(TagGpsLatitude, out var lat) && gps.TryGetValue(TagGpsLongitude, out var lon))
            {
                latitude = reader.Degrees(lat) * (gps.TryGetValue(TagGpsLatitudeRef, out var latRef) && reader.Ascii(latRef).StartsWith('S') ? -1 : 1);
                longitude = reader.Degrees(lon) * (gps.TryGetValue(TagGpsLongitudeRef, out var lonRef) && reader.Ascii(lonRef).StartsWith('W') ? -1 : 1);
                if (latitude is < -90 or > 90 || longitude is < -180 or > 180 || (latitude == 0 && longitude == 0))
                {
                    latitude = longitude = null;
                }
            }

            return takenAt is null && latitude is null ? null : new PhotoMetadata(takenAt, latitude, longitude);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or OverflowException or FormatException)
        {
            return null;
        }
    }

    // The TIFF block inside the APP1 "Exif" segment: (start offset, length) in the file.
    private static (int Start, int Length)? FindExifTiff(byte[] data)
    {
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8)
        {
            return null;
        }

        var pos = 2;
        while (pos + 4 <= data.Length && data[pos] == 0xFF)
        {
            var marker = data[pos + 1];
            if (marker is 0xDA or 0xD9)
            {
                return null; // image data starts: no EXIF before it
            }

            var length = (data[pos + 2] << 8) | data[pos + 3];
            if (length < 2 || pos + 2 + length > data.Length)
            {
                return null;
            }

            if (marker == 0xE1 && length >= 8 && Encoding.ASCII.GetString(data, pos + 4, 4) == "Exif" && data[pos + 8] == 0 && data[pos + 9] == 0)
            {
                return (pos + 10, length - 8);
            }

            pos += 2 + length;
        }

        return null;
    }

    private static DateTime? ParseExifDate(string value) =>
        DateTime.TryParseExact(value.Trim('\0', ' '), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    private sealed record Entry(int Type, uint Count, int ValueOffset);

    private sealed class TiffReader
    {
        private readonly byte[] _data;
        private readonly int _start;
        private readonly int _length;
        private readonly bool _little;

        public TiffReader(byte[] data, int start, int length)
        {
            _data = data;
            _start = start;
            _length = length;
            _little = data[start] == (byte)'I' && data[start + 1] == (byte)'I';
            if (!_little && !(data[start] == (byte)'M' && data[start + 1] == (byte)'M'))
            {
                throw new FormatException("Not a TIFF header.");
            }
            FirstIfdOffset = (int)U32(4);
        }

        public int FirstIfdOffset { get; }

        public Dictionary<int, Entry> ReadIfd(int offset)
        {
            var entries = new Dictionary<int, Entry>();
            if (offset <= 0 || offset + 2 > _length)
            {
                return entries;
            }

            var count = U16(offset);
            for (var i = 0; i < count && i < 200; i++)
            {
                var at = offset + 2 + i * 12;
                if (at + 12 > _length) break;
                entries[U16(at)] = new Entry(U16(at + 2), U32(at + 4), at + 8);
            }

            return entries;
        }

        public int UInt(Entry e) => e.Type == 3 ? U16(e.ValueOffset) : (int)U32(e.ValueOffset);

        public string Ascii(Entry e)
        {
            var at = e.Count <= 4 ? e.ValueOffset : (int)U32(e.ValueOffset);
            var length = (int)Math.Min(e.Count, 64);
            if (at < 0 || at + length > _length) throw new IndexOutOfRangeException();
            return Encoding.ASCII.GetString(_data, _start + at, length).TrimEnd('\0');
        }

        // Three RATIONALs: degrees, minutes, seconds.
        public double Degrees(Entry e)
        {
            if (e.Type != 5 || e.Count < 3) throw new FormatException("Unexpected GPS value.");
            var at = (int)U32(e.ValueOffset);
            double Rational(int i)
            {
                var denominator = U32(at + i * 8 + 4);
                return denominator == 0 ? 0 : U32(at + i * 8) / (double)denominator;
            }
            return Rational(0) + Rational(1) / 60 + Rational(2) / 3600;
        }

        private int U16(int offset)
        {
            if (offset < 0 || offset + 2 > _length) throw new IndexOutOfRangeException();
            var a = _data[_start + offset];
            var b = _data[_start + offset + 1];
            return _little ? a | (b << 8) : (a << 8) | b;
        }

        private uint U32(int offset)
        {
            if (offset < 0 || offset + 4 > _length) throw new IndexOutOfRangeException();
            var p = _start + offset;
            return _little
                ? (uint)(_data[p] | (_data[p + 1] << 8) | (_data[p + 2] << 16) | (_data[p + 3] << 24))
                : (uint)((_data[p] << 24) | (_data[p + 1] << 16) | (_data[p + 2] << 8) | _data[p + 3]);
        }
    }
}

// RAW의 원본 EXIF에서 보정하지 않은 촬영 시각과 기기·노출·위치 정보를 읽습니다.
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;

namespace PhotoLibrary.Index;

internal static class RawMetadata
{
    internal static Dictionary<string, object?> Read(Stream file)
    {
        var tags = new Dictionary<string, object?> { ["MediaKind"] = "raw" };
        try
        {
            var directories = ImageMetadataReader.ReadMetadata(file);
            var camera = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
            // 첫 SubIFD는 축소 이미지일 수 있어 실제 촬영 태그가 있는 디렉터리를 우선한다.
            var sub = directories.OfType<ExifSubIfdDirectory>();
            var exif = sub.FirstOrDefault(d => d.ContainsTag(ExifDirectoryBase.TagDateTimeOriginal))
                ?? sub.FirstOrDefault(d => d.ContainsTag(ExifDirectoryBase.TagIsoEquivalent));
            var gps = directories.OfType<GpsDirectory>().FirstOrDefault(d =>
                d.ContainsTag(GpsDirectory.TagLatitude) || d.ContainsTag(GpsDirectory.TagLongitude));
            void Add(string name, object? value)
            {
                if (value is not null) tags[name] = value;
            }
            Add("Make", camera?.GetString(ExifDirectoryBase.TagMake));
            Add("Model", camera?.GetString(ExifDirectoryBase.TagModel));
            Add("Orientation", camera?.GetString(ExifDirectoryBase.TagOrientation));
            Add("DateTimeOriginal", exif?.GetString(ExifDirectoryBase.TagDateTimeOriginal)
                ?? camera?.GetString(ExifDirectoryBase.TagDateTimeOriginal));
            Add("OffsetTimeOriginal", exif?.GetString(0x9011));
            Add("LensModel", exif?.GetString(ExifDirectoryBase.TagLensModel));
            Add("ISO", exif?.GetString(ExifDirectoryBase.TagIsoEquivalent));
            Add("ExposureTime", exif?.GetDescription(ExifDirectoryBase.TagExposureTime));
            Add("FNumber", exif?.GetDescription(ExifDirectoryBase.TagFNumber));
            Add("FocalLength", exif?.GetDescription(ExifDirectoryBase.TagFocalLength));
            if (gps is not null)
            {
                static object Fraction(Rational value) => new { value.Numerator, value.Denominator };
                Add("GPSLatitude", gps.GetRationalArray(GpsDirectory.TagLatitude)?.Select(Fraction).ToArray());
                Add("GPSLongitude", gps.GetRationalArray(GpsDirectory.TagLongitude)?.Select(Fraction).ToArray());
                Add("GPSLatitudeRef", gps.GetString(GpsDirectory.TagLatitudeRef));
                Add("GPSLongitudeRef", gps.GetString(GpsDirectory.TagLongitudeRef));
                Add("GPSMapDatum", gps.GetString(GpsDirectory.TagMapDatum));
                if (gps.GetObject(GpsDirectory.TagHPositioningError) is Rational accuracy)
                    Add("GPSHPositioningError", Fraction(accuracy));
            }
        }
        catch (Exception ex) when (ex is ImageProcessingException or MetadataException or IOException
            or ArgumentException or FormatException or OverflowException or InvalidOperationException)
        {
            tags["MetadataStatus"] = "read-failed";
        }
        return tags;
    }
}

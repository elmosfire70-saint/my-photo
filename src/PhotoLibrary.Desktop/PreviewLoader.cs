// 원본을 수정하거나 잠금을 남기지 않고 크기가 제한된 첫 프레임 미리보기를 만듭니다.
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ImageMagick;
using PhotoLibrary.Index;

namespace PhotoLibrary.Desktop;

internal static class PreviewLoader
{
    internal static BitmapSource Load(string root, string relativePath)
    {
        var path = Catalog.ResolveMediaPath(root, relativePath);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (Catalog.IsRaw(path))
        {
            using var raw = ReadRaw(path);
            return Render(raw);
        }
        using (var header = new MagickImage())
        {
            header.Ping(stream);
            if ((ulong)header.Width * header.Height > 50_000_000)
                throw new IOException("5천만 픽셀을 넘는 사진의 미리보기는 아직 지원하지 않습니다.");
        }
        stream.Position = 0;
        using var image = new MagickImage(stream, new MagickReadSettings { FrameIndex = 0, FrameCount = 1 });
        return Render(image);
    }

    private static MagickImage ReadRaw(string path)
    {
        using var header = new MagickImage();
        var settings = new MagickReadSettings { Format = MagickFormat.Dng };
        settings.SetDefine(MagickFormat.Dng, "read-thumbnail", true);
        header.Ping(path, settings);
        if (header.GetAttribute("dng:thumbnail.type") == "jpeg" && header.GetProfile("dng:thumbnail") is { } profile)
        {
            try
            {
                var bytes = profile.ToByteArray();
                var jpeg = new MagickReadSettings { Format = MagickFormat.Jpeg, FrameCount = 1 };
                using var info = new MagickImage();
                info.Ping(bytes, jpeg);
                if (Math.Max(info.Width, info.Height) >= Math.Min(1600u, Math.Max(header.Width, header.Height))
                    && (ulong)info.Width * info.Height <= 50_000_000)
                {
                    var preview = new MagickImage(bytes, jpeg);
                    if (header.Orientation != ImageMagick.Orientation.Undefined) preview.Orientation = header.Orientation;
                    return preview;
                }
            }
            catch (MagickException) { /* 내장 JPEG가 손상된 경우 센서 데이터로 재시도한다. */ }
        }
        if ((ulong)header.Width * header.Height > 50_000_000)
            throw new IOException("사용 가능한 내장 JPEG가 없으며 RAW 직접 해독 한도(5천만 픽셀)를 넘습니다.");
        return new MagickImage(path, new MagickReadSettings { Format = MagickFormat.Dng, FrameCount = 1 });
    }

    private static BitmapSource Render(MagickImage image)
    {
        image.AutoOrient();
        var direct = image.ColorSpace == ColorSpace.sRGB && !image.HasAlpha && image.GetColorProfile() is null;
        image.Thumbnail(new MagickGeometry(2400, 2400) { Greater = true });
        if (direct)
        {
            using var pixels = image.GetPixels();
            var bytes = pixels.ToByteArray(PixelMapping.BGRA);
            if (bytes is not null)
            {
                var width = (int)image.Width;
                var source = BitmapSource.Create(width, (int)image.Height, 96, 96, PixelFormats.Bgra32,
                    null, bytes, width * 4);
                source.Freeze();
                return source;
            }
        }
        // 색 프로필·투명도·다른 색 공간은 기존 변환을 유지한다.
        using var png = new MemoryStream(image.ToByteArray(MagickFormat.Png));
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = png;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}

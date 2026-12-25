// 공개 카메라 RAW 시험 사본으로 촬영일·미리보기·전체 화면과 원본 불변을 확인합니다.
using System.IO;
using System.Security.Cryptography;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PhotoLibrary.Index;

namespace PhotoLibrary.Desktop;

internal static class RawSmokeTest
{
    internal static async Task RunAsync(MainWindow window, string output, string fixtures)
    {
        fixtures = Path.GetFullPath(fixtures);
        if (!fixtures.StartsWith(Path.GetFullPath("test-artifacts") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || Directory.Exists(output)) throw new IOException("Use test-artifacts fixtures and new output.");
        var root = Directory.CreateDirectory(Path.Combine(output, "카메라 원본")).FullName;
        var samples = new Dictionary<string, (string Model, string Date)>
        {
            ["1582.ARW"] = ("ILCE-7S", "2017-07-13T16:58:28"),
            ["4661.CR3"] = ("EOS R6", "2021-05-12T12:19:45"),
            ["943.DNG"] = ("PowerShot S2 IS", "2016-10-22T14:09:53"),
            ["iss030e122639.NEF"] = ("NIKON D3S", "2012-03-04T17:20:59"),
            ["RAW_CANON_40D_SRAW_V103.CR2"] = ("EOS 40D", "2007-09-14T11:32:02")
        };
        if (File.Exists(Path.Combine(fixtures, "rotated.CR2"))) samples["rotated.CR2"] = samples["RAW_CANON_40D_SRAW_V103.CR2"];
        if (File.Exists(Path.Combine(fixtures, "4264.DNG"))) samples["4264.DNG"] = ("iPhone 12 Pro", "2020-12-29T14:24:45");
        static byte[] Hash(string path) { using var stream = File.OpenRead(path); return SHA256.HashData(stream); }
        foreach (var name in samples.Keys)
        {
            var copy = Path.Combine(root, name);
            File.Copy(Catalog.ResolveMediaPath(fixtures, name), copy);
            File.SetAttributes(copy, File.GetAttributes(copy) | FileAttributes.ReadOnly);
        }
        var hashes = Directory.GetFiles(root).ToDictionary(path => path, Hash);
        await window.ScanFolderAsync(root);
        var items = window.PhotoList.Items.Cast<PhotoItem>().ToList();
        Check(items.Count == samples.Count, "five RAW formats indexed");
        foreach (var item in items)
        {
            var row = item.Record;
            var expected = samples[row.RelativePath];
            window.PhotoList.SelectedItem = item;
            await window.PreviewTask;
            Console.WriteLine($"{row.RelativePath} {row.DateText} {row.Width}x{row.Height} {window.PreviewHint.Text}");
            Check(row.Error is null && row.Width > 0 && row.Height > 0 && row.DateText.StartsWith(expected.Date)
                && window.Metadata.Text.Contains(expected.Model) && window.Metadata.Text.Contains("ISO "), "camera, exposure and capture time");
            var point = GpsMetadata.Read(window.RawTags.Text).Coordinates;
            if (row.RelativePath is "rotated.CR2" or "4264.DNG")
            {
                Check(row.RelativePath == "4264.DNG" ? point != null : point == new GpsCoordinates(37.5, 126.25), "RAW GPS preserved");
                Check(window.Preview.Source is BitmapSource rotated && rotated.PixelHeight > rotated.PixelWidth, "portrait orientation");
            }
            else Check(point is null, "no invented location");
            Check(window.Preview.Source is BitmapSource { PixelWidth: > 500 and <= 2400, PixelHeight: > 500 and <= 2400, IsFrozen: true },
                "bounded preview");
        }
        window.PhotoList.SelectedItem = items[0];
        await window.PreviewTask;
        var show = window.CreateSlideshow(false) ?? throw new Exception("No RAW fullscreen");
        show.Show();
        try
        {
            await show.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            await show.DisplayTask;
            Check(show.Current == items[0].Record && show.Photo.Source != null, "selected RAW in fullscreen");
            show.Next.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            await show.DisplayTask;
            Check(show.Current == items[1].Record, "next RAW in slideshow");
        }
        finally { show.Close(); }
        Check(Catalog.Scan(root, Path.Combine(output, "catalog.sqlite")).Skipped == samples.Count, "unchanged RAW reused");
        Check(hashes.All(pair => pair.Value.SequenceEqual(Hash(pair.Key))), "all RAW hashes unchanged");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("FAIL: " + message);
        Console.WriteLine("PASS: " + message);
    }
}

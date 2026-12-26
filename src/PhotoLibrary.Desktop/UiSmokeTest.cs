// 합성 사진만으로 WPF 목록·필터·미리보기와 확대 스크롤을 검사합니다.
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ImageMagick;
using PhotoLibrary.Index;

namespace PhotoLibrary.Desktop;

internal static class UiSmokeTest
{
    internal static async Task RunAsync(MainWindow window, string output)
    {
        Check(RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly,
            "photo UI avoids GPU rendering during resize and folder selection");
        output = Path.GetFullPath(output);
        if (!output.StartsWith(Path.GetFullPath("test-artifacts") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || Directory.Exists(output)) throw new IOException("UI test requires a new directory under test-artifacts.");
        for (var parent = Directory.GetParent(output); parent is not null; parent = parent.Parent)
            if (parent.Exists && (parent.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("UI test does not follow links or junctions.");
        var root = Path.Combine(output, "합성 사진");
        Directory.CreateDirectory(Path.Combine(root, "more"));
        var jpeg = Path.Combine(root, "2020-겨울 여행.jpg");
        using (var image = new MagickImage("gradient:#142e5e-#75d9eb", 2000, 1400))
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.DateTimeOriginal, "2020:01:02 03:04:05");
            exif.SetValue(ExifTag.GPSLatitudeRef, "N");
            exif.SetValue(ExifTag.GPSLongitudeRef, "E");
            exif.SetValue(ExifTag.GPSLatitude, new[] { new Rational(37u), new Rational(30u), new Rational(0u) });
            exif.SetValue(ExifTag.GPSLongitude, new[] { new Rational(126u), new Rational(15u), new Rational(0u) });
            image.SetProfile(exif);
            image.Write(jpeg);
        }
        var png = Path.Combine(root, "2021-봄 산책.png");
        using (var image = new MagickImage(MagickColors.SeaGreen, 900, 1200))
        {
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.DateTimeOriginal, "2021:04:10 12:00:00");
            image.SetProfile(exif);
            image.Write(png);
        }
        for (var i = 0; i < 201; i++) File.Copy(png, Path.Combine(root, "more", $"산책-{i:000}.png"));
        foreach (var sample in new[] { (0, "2020:02:29 23:59:59"), (1, "2020:12:31 23:59:59") })
        {
            var path = Path.Combine(root, "more", $"산책-{sample.Item1:000}.png");
            using var image = new MagickImage(path);
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.DateTimeOriginal, sample.Item2);
            image.SetProfile(exif);
            image.Write(path);
        }
        File.WriteAllText(Path.Combine(root, "손상.jpg"), "not an image");
        File.WriteAllText(Path.Combine(root, "미검증.cr2"), "synthetic placeholder");
        File.SetAttributes(jpeg, File.GetAttributes(jpeg) | FileAttributes.ReadOnly);
        var hashes = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, path => SHA256.HashData(File.ReadAllBytes(path)));
        var scan = window.ScanFolderAsync(root);
        Check(!window.ChooseFolder.IsEnabled && window.CancelScan.IsEnabled, "background scan controls");
        await scan;
        Check(window.Status.Text.StartsWith("수집 완료"), "scan completed through UI");
        Check(window.PhotoList.Items.Count == 200 && window.NextPage.IsEnabled, "first page is bounded");
        var firstPage = window.PhotoList.Items.Cast<PhotoItem>().ToArray();
        Click(window.NextPage);
        await window.QueryTask;
        Check(window.PhotoList.Items.Count == 5 && window.PreviousPage.IsEnabled && !window.NextPage.IsEnabled, "next page");
        window.FromDate.SelectedDate = new DateTime(2099, 1, 1);
        Click(window.PreviousPage);
        await window.QueryTask;
        Check(firstPage.SequenceEqual(window.PhotoList.Items.Cast<PhotoItem>()) && window.NextPage.IsEnabled
            && !window.PreviousPage.IsEnabled, "reverse cursor restores applied page even with pending edits");
        Click(window.NextPage);
        await window.QueryTask;
        Check(window.PhotoList.Items.Count == 5, "forward cursor preserves applied filter");
        Check(window.TimelineSummary.Text.Contains("205") && window.Timeline.Items.Count >= 3, "timeline counts all pages");
        var year2020 = window.Timeline.Items.Cast<TreeViewItem>().Single(item => item.Header.ToString()!.StartsWith("2020년"));
        year2020.IsExpanded = true;
        await IdleAsync(window);
        year2020.Items.Cast<TreeViewItem>().Single(item => item.Header.ToString()!.StartsWith("02월")).IsSelected = true;
        await window.QueryTask;
        Check(window.FromDate.SelectedDate == new DateTime(2020, 2, 1) && window.ToDate.SelectedDate == new DateTime(2020, 2, 29)
            && window.PhotoList.Items.Count == 1 && !window.PreviousPage.IsEnabled, "timeline leap month resets page and dates");
        year2020.IsSelected = true;
        await window.QueryTask;
        Check(window.FromDate.SelectedDate == new DateTime(2020, 1, 1) && window.ToDate.SelectedDate == new DateTime(2020, 12, 31)
            && window.PhotoList.Items.Count == 3, "timeline year includes all three months");
        year2020.Items.Cast<TreeViewItem>().Single(item => item.Header.ToString()!.StartsWith("12월")).IsSelected = true;
        await window.QueryTask;
        Check(window.ToDate.SelectedDate == new DateTime(2020, 12, 31) && window.PhotoList.Items.Count == 1, "timeline December bounds");
        Click(window.ClearFilter);
        await window.QueryTask;
        Check(window.PhotoList.Items.Count == 200 && window.FromDate.SelectedDate is null && window.ToDate.SelectedDate is null,
            "timeline clear restores all dates");
        window.FromDate.SelectedDate = new DateTime(2005, 1, 1);
        window.ToDate.SelectedDate = new DateTime(2005, 12, 31);
        Click(window.ApplyFilter);
        await window.QueryTask;
        Check(window.PhotoList.Items.Count == 0 && window.TimelineSummary.Text.Contains("205"), "empty period retains whole-root timeline");
        await Select2020Async(window);
        Check(window.Timeline.SelectedItem is null, "manual date filter clears tree selection");
        Check(window.PhotoList.Items.Count == 1, "UI inclusive date filter");
        window.PhotoList.SelectedIndex = 0;
        await window.PreviewTask;
        Check(window.Preview.Source is BitmapSource { PixelWidth: 2000, PixelHeight: 1400 }, "read-only preview decoded");
        Check(window.Metadata.Text.Contains("37.500000") && window.Metadata.Text.Contains("126.250000")
            && window.Metadata.Text.Contains("측지기준 미확인") && !window.TagsPanel.IsExpanded
            && window.RawTags.Text.Contains("GPSLatitude") && !window.Metadata.Text.Contains("GPSLatitude"),
            "GPS summary separate from collapsed source tags");
        using (var unlocked = new FileStream(jpeg, FileMode.Open, FileAccess.Read, FileShare.None))
            Check(unlocked.Length > 0, "preview released original file handle");
        try
        {
            PreviewLoader.Load(root, "../outside.jpg");
            throw new Exception("FAIL: preview root escape accepted");
        }
        catch (IOException) { Check(true, "preview root escape rejected"); }
        var source = window.Preview.Source;
        Check(window.RotateLeft.IsEnabled && window.RotateRight.IsEnabled, "rotation available for photos");
        Click(window.RotateLeft);
        await IdleAsync(window);
        var rotated = window.Preview.LayoutTransform.TransformBounds(new Rect(0, 0, 2000, 1400));
        Check(window.PreviewRotation.Angle == 270 && rotated.Height > rotated.Width
            && window.Viewer.ScrollableHeight == 0 && window.Viewer.ScrollableWidth == 0
            && Math.Abs(rotated.Height - window.Viewer.ActualHeight) < 5, "left rotation fits portrait without cropping");
        Capture(window, Path.Combine(output, "rotation.png"));
        Click(window.RotateRight);
        Check(window.PreviewRotation.Angle == 0, "opposite rotations cancel");
        for (var turn = 1; turn <= 4; turn++)
        {
            Click(window.RotateRight);
            Check(window.PreviewRotation.Angle == turn * 90 % 360 && ReferenceEquals(source, window.Preview.Source),
                "right rotation reuses bitmap " + turn);
        }
        Click(window.RotateRight);
        window.Zoom.Value = 800;
        await IdleAsync(window);
        Check(window.Viewer.ExtentHeight > window.Viewer.ExtentWidth, "rotated zoom uses portrait scroll bounds");
        Check(window.Viewer.ScrollableWidth > 0 && window.Viewer.ScrollableHeight > 0, "800 percent scroll extents");
        window.Viewer.ScrollToHorizontalOffset(1000);
        window.Viewer.ScrollToVerticalOffset(600);
        await IdleAsync(window);
        Check(window.Viewer.HorizontalOffset > 0 && window.Viewer.VerticalOffset > 0, "both scroll directions moved");
        Capture(window, Path.Combine(output, "zoom.png"));
        Click(window.ClearFilter);
        await window.QueryTask;
        var healthy = window.PhotoList.Items.Cast<PhotoItem>().First(item => item.Record.Error is null);
        var broken = window.PhotoList.Items.Cast<PhotoItem>().First(item => item.Record.Error == "INVALID_IMAGE");
        window.PhotoList.SelectedItem = healthy;
        var oldPreview = window.PreviewTask;
        window.PhotoList.SelectedItem = broken;
        await window.PreviewTask;
        await oldPreview;
        Check(window.Preview.Source is null && window.PreviewHint.Text.Contains("INVALID_IMAGE"), "stale preview discarded and error shown");
        Check(!window.RotateLeft.IsEnabled && !window.RotateRight.IsEnabled, "rotation disabled without photo");
        Check(window.Metadata.Text.Contains("읽기 오류로 위치 미확정"), "unreadable photo GPS remains unknown");
        window.PhotoList.SelectedItem = healthy;
        await window.PreviewTask;
        Check(window.Metadata.Text.Contains("정보 없음(위치 추정하지 않음)"), "absent GPS is not inferred");
        Check(window.PreviewRotation.Angle == 0 && window.RotateLeft.IsEnabled, "next photo starts unrotated");
        var canceled = window.ScanFolderAsync(root);
        Click(window.CancelScan);
        await canceled;
        Check(window.Status.Text.Contains("취소") && Catalog.List(Path.Combine(output, "catalog.sqlite"), limit: 1000).Count == 205,
            "UI cancellation preserves database");
        var closingWindow = new MainWindow(Path.Combine(output, "catalog.sqlite")) { ShowActivated = false, ShowInTaskbar = false };
        closingWindow.Show();
        var closingScan = closingWindow.ScanFolderAsync(root);
        closingWindow.Close();
        Check(closingWindow.IsVisible, "close waits for scan cancellation");
        await closingScan;
        Check(!closingWindow.IsVisible, "close completes after checkpoint handling");
        var emptyRoot = Path.Combine(output, "빈 폴더");
        Directory.CreateDirectory(emptyRoot);
        await window.ScanFolderAsync(emptyRoot);
        Check(window.PhotoList.Items.Count == 0 && window.Timeline.Items.Count == 1
            && window.Timeline.Items[0] is TreeViewItem empty && empty.Header.ToString()!.Contains("0개"), "empty folder clears previous timeline");
        Check(Catalog.List(Path.Combine(output, "catalog.sqlite"), root: root, limit: 1000).Count == 205, "empty folder does not delete previous root");
        await window.ScanFolderAsync(root);
        await Select2020Async(window);
        window.PhotoList.SelectedIndex = 0;
        await window.PreviewTask;
        window.FitPreview();
        await IdleAsync(window);
        Capture(window, Path.Combine(output, "window.png"));
        await window.OrganizeAsync(dialog =>
        {
            dialog.Albums.Text = "가족, 제주";
            dialog.TagsInput.Text = "인물, 겨울";
            dialog.Stars.SelectedIndex = 5;
            dialog.Favorite.IsChecked = true;
            dialog.ContentRendered += (_, _) =>
            {
                Capture(dialog, Path.Combine(output, "organization.png"));
                Click(dialog.Save);
            };
            return dialog.ShowDialog() == true;
        });
        await window.PreviewTask;
        Check(window.PhotoList.SelectedItem is PhotoItem { Record.Stars: 5, Record.Favorite: true },
            "edit updates selected row in UI: " + window.Status.Text);
        window.AlbumFilter.Text = "제주";
        window.TagFilter.Text = "인물";
        window.MinimumStars.SelectedIndex = 4;
        window.FavoritesOnly.IsChecked = window.AllFolders.IsChecked = true;
        Click(window.ClearFilter);
        await window.QueryTask;
        Check(window.PhotoList.Items.Count == 1 && window.TimelineSummary.Text.Contains("모든 폴더"), "all folders collection filter");
        await window.OrganizeAsync(dialog => { dialog.Albums.Clear(); return false; });
        await window.RefreshRowsAsync();
        Check(window.PhotoList.Items.Count == 1, "cancel leaves membership untouched");
        await IdleAsync(window);
        Capture(window, Path.Combine(output, "filtered.png"));
        var height = window.Height;
        window.Height = window.MinHeight;
        await IdleAsync(window);
        Capture(window, Path.Combine(output, "compact.png"));
        Check(window.Viewer.ActualHeight >= 200 && window.Viewer.ScrollableHeight == 0,
            "compact photo fits above map without cropping");
        Check(window.PhotoList.ActualHeight >= 82, "small window fits a full result and header");
        // 상단 두 줄 배치에서는 최소 창에도 두 필터가 들어가므로 더 좁은 가용 높이도 검사합니다.
        window.Sidebar.MaxHeight = 350;
        await IdleAsync(window);
        Check(!window.TimelinePanel.IsExpanded, "constrained sidebar collapses timeline first");
        window.TimelinePanel.IsExpanded = true;
        await IdleAsync(window);
        Check(window.PhotoList.ActualHeight >= 82 && !window.CollectionsPanel.IsExpanded, "compact timeline leaves results visible");
        window.Sidebar.ClearValue(FrameworkElement.MaxHeightProperty);
        window.Height = height;
        await IdleAsync(window);
        window.CollectionsPanel.IsExpanded = true;
        var backup = Path.Combine(output, "ui-backup.sqlite");
        var backingUp = window.BackupDatabaseAsync(backup);
        Check(!window.BackupDatabase.IsEnabled && !window.ChooseDatabase.IsEnabled && !window.ChooseFolder.IsEnabled,
            "backup disables conflicting commands");
        await backingUp;
        Check(window.Status.Text.StartsWith("DB 백업 검증 완료") && window.BackupDatabase.IsEnabled
            && Catalog.List(backup, root: root, limit: 1000).Count == 205, "UI backup completes with readable catalog");
        var backupHash = SHA256.HashData(File.ReadAllBytes(backup));
        await window.BackupDatabaseAsync(backup);
        Check(window.Status.Text.StartsWith("DB 백업 실패") && window.ChooseDatabase.IsEnabled
            && backupHash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(backup))), "UI backup failure preserves file and restores controls");
        await CheckDailyBackupAsync(window, output);
        await CheckRecoveryAsync(window, output, backup);
        Check(hashes.All(pair => pair.Value.SequenceEqual(SHA256.HashData(File.ReadAllBytes(pair.Key)))), "all synthetic originals unchanged");
        File.WriteAllText(Path.Combine(output, "result.txt"), "PASS: WPF smoke test, 205 synthetic inputs; originals unchanged.");
        Console.WriteLine("PASS: WPF smoke test completed");
    }

    private static async Task CheckRecoveryAsync(MainWindow window, string output, string backup)
    {
        var current = Path.Combine(output, "catalog.sqlite");
        var state = new Recovery(output);
        var hash = SHA256.HashData(File.ReadAllBytes(current));
        var backupHash = SHA256.HashData(File.ReadAllBytes(backup));
        var broken = Path.Combine(output, "bad.sqlite");
        File.WriteAllText(broken, "invalid");
        await window.RestoreAsync(broken, false, _ => true);
        Check(window.Status.Text.Contains("전환 실패") && state.Read() is null, "invalid restore rejected");
        await window.RestoreAsync(backup, false, _ => false);
        Check(window.Status.Text.Contains("취소") && state.Read() is null
            && Directory.GetFiles(output, "restored-*").Length == 0, "cancel keeps current DB");
        using (File.Open(Path.Combine(output, "recovery.json.lock"), FileMode.Open, FileAccess.Write, FileShare.None))
        {
            await window.RestoreAsync(backup, false, _ => true);
            Check(state.Read() is null && window.Status.Text.Contains("전환 실패"), "concurrent restore refused");
        }
        var restore = window.RestoreAsync(backup, false, message => message.Contains("205건"));
        Check(!window.ChooseFolder.IsEnabled, "restore blocks folder changes");
        await restore;
        var saved = state.Read() ?? throw new Exception(window.Status.Text);
        Check(saved.Previous == current && saved.Active != backup && saved.Active != current
            && window.PhotoList.Items.Count == 200 && window.UndoRestore.IsEnabled, "approved copy active without rescan");
        Check(Catalog.List(saved.Active).SequenceEqual(Catalog.List(backup)), "restored metadata matches backup");
        var restored = Catalog.Page(saved.Active, root: Catalog.Inspect(saved.Active).Roots.Single(), null, null, 10,
            filter: new CollectionFilter(true, "제주", "겨울", 5, true));
        Check(restored.Count == 1 && Catalog.ReadOrganization(saved.Active, restored[0]).Favorite, "restored album includes favorite and tags");
        using (File.Open(Path.Combine(output, "recovery.json"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await window.RestoreAsync(backup, false, _ => true);
            Check(window.Status.Text.Contains("전환 실패") && state.Read() == saved
                && Directory.GetFiles(output, "restored-*.sqlite").Length == 1
                && Directory.GetFiles(output, "recovery.json.*.tmp").Length == 0, "failed publication preserves active DB and cleans candidate");
        }
        await window.OpenStartupAsync();
        Check(window.PhotoList.Items.Count == 200 && window.Status.Text.Contains(saved.Active), "startup reads restored DB");
        var parked = saved.Active + ".offline";
        File.Move(saved.Active, parked);
        await window.OpenStartupAsync();
        Check(!window.ChooseFolder.IsEnabled && !File.Exists(saved.Active) && window.UndoRestore.IsEnabled,
            "missing DB not silently recreated");
        File.Copy(broken, saved.Active);
        await window.OpenStartupAsync();
        Check(!window.ChooseFolder.IsEnabled && window.Status.Text.Contains("검증 실패")
            && File.ReadAllText(saved.Active) == "invalid", "damaged startup DB isolated");
        File.Move(saved.Active, saved.Active + ".damaged");
        File.Move(parked, saved.Active);
        await window.RestoreAsync(current, true, _ => true);
        Check(state.Read()?.Active == current && window.PhotoList.Items.Count == 200, "rollback restores previous path");
        Check(hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(current)))
            && backupHash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(backup))), "restore preserves DB and backup hashes");
        await IdleAsync(window);
        Capture(window, Path.Combine(output, "recovery.png"));
    }

    private static async Task CheckDailyBackupAsync(MainWindow window, string output)
    {
        var database = Path.Combine(output, "catalog.sqlite");
        var settings = Path.Combine(output, "isolated-settings.json");
        var daily = new DailyBackup(settings);
        var day = new DateOnly(2024, 2, 29);
        Check(daily.Run(database, day).Contains("꺼짐") && !File.Exists(settings), "unconfigured daily backup writes nothing");
        var folder = Path.Combine(output, "daily-backups"); Directory.CreateDirectory(folder);
        daily.SetFolder(folder);
        daily = new DailyBackup(settings);
        Check(daily.Folder() == folder, "daily folder survives settings reload");
        daily.Run(database, day);
        var first = Directory.GetFiles(folder).Single();
        var hash = SHA256.HashData(File.ReadAllBytes(first));
        daily.Run(database, day);
        Check(Directory.GetFiles(folder).Length == 1 && hash.SequenceEqual(SHA256.HashData(File.ReadAllBytes(first))), "same day backup verified without replacement");
        daily.Run(database, day.AddDays(1));
        var otherDatabase = Path.Combine(output, "other-catalog.sqlite"); Catalog.Backup(database, otherDatabase);
        daily.Run(otherDatabase, day);
        Check(Directory.GetFiles(folder).Length == 3, "next day and different databases have separate snapshots");
        File.WriteAllText(first, "corrupt test backup");
        try { daily.Run(database, day); throw new Exception("corrupt daily backup accepted"); }
        catch (Microsoft.Data.Sqlite.SqliteException) { Check(File.ReadAllText(first) == "corrupt test backup", "corrupt existing backup rejected without overwrite"); }
        daily.SetFolder(null);
        Check(new DailyBackup(settings).Folder() is null && Directory.GetFiles(folder).Length == 3, "disable persists without deleting backups");
        File.WriteAllText(settings, "{");
        try { daily.Folder(); throw new Exception("invalid settings accepted"); }
        catch (System.Text.Json.JsonException) { Check(File.ReadAllText(settings) == "{", "invalid settings not silently overwritten"); }
        var uiFolder = Path.Combine(output, "ui-daily"); Directory.CreateDirectory(uiFolder);
        var task = window.SetDailyFolderAsync(uiFolder);
        if (!task.IsCompleted)
        {
            window.Close();
            Check(window.IsVisible && !window.DailyFolder.IsEnabled, "close waits for daily backup");
        }
        await task;
        Check(window.DailyStatus.Text.StartsWith("자동 백업 검증 완료") && Directory.GetFiles(uiFolder).Length == 1,
            "folder selection creates verified daily snapshot");
        Directory.Move(uiFolder, uiFolder + "-offline");
        var tomorrow = DateOnly.FromDateTime(DateTime.Now).AddDays(1);
        await window.RunDailyBackupAsync(tomorrow);
        Check(window.DailyStatus.Text.StartsWith("자동 백업 실패") && window.ChooseFolder.IsEnabled, "disconnected backup folder fails visibly and restores controls");
        Directory.Move(uiFolder + "-offline", uiFolder);
        await window.RunDailyBackupAsync(tomorrow);
        Check(window.DailyStatus.Text.StartsWith("자동 백업 실패") && Directory.GetFiles(uiFolder).Length == 1, "failed day does not retry every timer tick");
        await window.SetDailyFolderAsync(uiFolder);
        Check(window.DailyStatus.Text.StartsWith("오늘 자동 백업 확인 완료"), "resetting folder retries safely");
        await window.SetDailyFolderAsync(null);
        Check(window.DailyStatus.Text.Contains("꺼짐") && Directory.GetFiles(uiFolder).Length == 1, "UI disable keeps existing daily backup");
        await IdleAsync(window);
        Capture(window, Path.Combine(output, "daily-backup.png"));
    }

    private static async Task Select2020Async(MainWindow window)
    {
        window.FromDate.SelectedDate = window.ToDate.SelectedDate = new DateTime(2020, 1, 2);
        Click(window.ApplyFilter);
        await window.QueryTask;
    }
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task IdleAsync(MainWindow window)
    {
        window.UpdateLayout();
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }
    private static void Capture(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)(content.ActualWidth + content.Margin.Left + content.Margin.Right),
            (int)(content.ActualHeight + content.Margin.Top + content.Margin.Bottom), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("FAIL: " + message);
        Console.WriteLine("PASS: " + message);
    }
}

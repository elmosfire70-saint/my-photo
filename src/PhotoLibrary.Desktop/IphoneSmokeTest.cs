// 공개 HEIC와 합성 동영상으로 아이폰 미디어 디코딩·재생을 검증합니다.
using System.IO;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using LibVLCSharp.Shared;
using PhotoLibrary.Index;

namespace PhotoLibrary.Desktop;

internal static class IphoneSmokeTest
{
    internal static async Task PlaybackAsync(MainWindow window, string output, string clip)
    {
        var path = Catalog.ResolveMediaPath("test-artifacts", clip);
        var root = Path.GetFullPath(Path.Combine(output, "movie"));
        Directory.CreateDirectory(root);
        File.Copy(path, Path.Combine(root, Path.GetFileName(path)));
        await window.ScanFolderAsync(root);
        window.PhotoList.SelectedIndex = 0;
        await window.PreviewTask;
        window.VideoPanel.Volume.Value = 0;
        var show = window.CreateSlideshow(false) ?? throw new Exception("FAIL: fullscreen unavailable");
        show.Show();
        try
        {
            await UntilAsync(() => show.Movie.Player?.Time >= 1000, "fullscreen warmup");
            var player = show.Movie.Player!;
            using var media = player.Media!;
            var track = media.Tracks.First(t => t.TrackType == TrackType.Video);
            var video = track.Data.Video;
            var fps = (double)video.FrameRateNum / video.FrameRateDen;
            var first = media.Statistics!;
            var last = first;
            using var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            var watch = Stopwatch.StartNew();
            var duration = media.Duration >= 605000 ? 600000 : 9000;
            long changed = 0, gap = 0, report = 30000;
            while (watch.ElapsedMilliseconds < duration)
            {
                await Task.Delay(40);
                var stats = media.Statistics!;
                var now = watch.ElapsedMilliseconds;
                gap = Math.Max(gap, now - changed);
                if (stats.DisplayedPictures != last.DisplayedPictures) changed = now;
                last = stats;
                if (now >= report)
                {
                    process.Refresh();
                    Console.WriteLine($"elapsed={now / 1000}s time={player.Time}ms displayed={stats.DisplayedPictures} lost={stats.LostPictures} audio={stats.PlayedAudioBuffers} maxGap={gap}ms private={process.PrivateMemorySize64 / 1048576}MiB");
                    report += 30000;
                }
            }
            var seconds = watch.Elapsed.TotalSeconds;
            var shown = last.DisplayedPictures - first.DisplayedPictures;
            var lost = last.LostPictures;
            Console.WriteLine($"{video.Width}x{video.Height} {fps:F2}fps: {shown} displayed after warmup, {lost} lost since start, {shown / seconds:F2}fps, max stats gap {gap}ms, CPU {(process.TotalProcessorTime - cpu).TotalSeconds:F2}s");
            Check(player.IsPlaying && last.PlayedAudioBuffers > first.PlayedAudioBuffers && fps > 0 &&
                shown >= seconds * fps * 0.95 && lost == 0 && gap < 600, "continuous video and audio without loss");
            if (track.Codec == BitConverter.ToUInt32("h264"u8) && (ulong)video.Width * video.Height >= 3840 * 2160)
                Check(player.EnableHardwareDecoding, "UHD H.264 requests hardware decoding");
            if (duration == 600000)
            {
                Check(player.Time >= 598000, "ten minutes of playback");
                return;
            }
            var seek = show.Movie.Seek;
            seek.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            seek.Value = 0.5;
            await Task.Delay(350);
            Check(player.Position > 0.7 && seek.Value == 0.5, "drag defers seeking and preserves thumb");
            seek.Value = 0.25;
            seek.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            await UntilAsync(() => player.Position is > 0.20f and < 0.35f, "seek back");
            await UntilAsync(() => player.IsPlaying && player.Time >= 4500 && media.Statistics is { } resumed &&
                resumed.DisplayedPictures > last.DisplayedPictures + fps && resumed.PlayedAudioBuffers > last.PlayedAudioBuffers, "decode after seek");
            show.Movie.Pause();
            await UntilAsync(() => player.State == VLCState.Paused, "pause after playback");
            show.Movie.Play();
            await UntilAsync(() => player.IsPlaying && player.Time > 5500, "resume");
        }
        finally { show.Close(); }
    }

    internal static async Task RunAsync(MainWindow window, string output, string fixtures)
    {
        output = Path.GetFullPath(output);
        fixtures = Path.GetFullPath(fixtures);
        var allowed = Path.GetFullPath("test-artifacts") + Path.DirectorySeparatorChar;
        if (!output.StartsWith(allowed, StringComparison.OrdinalIgnoreCase) || !fixtures.StartsWith(allowed, StringComparison.OrdinalIgnoreCase)
            || Directory.Exists(output)) throw new IOException("Use test-artifacts fixtures and a new test output directory.");
        for (var parent = Directory.GetParent(output); parent is not null; parent = parent.Parent)
            if (parent.Exists && (parent.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("No linked test paths.");
        var root = Path.Combine(output, "아이폰 시험 복사본");
        Directory.CreateDirectory(root);
        foreach (var name in new[] { "example.heic", "h264.mp4", "hevc10.mov", "hevc10.mp4" })
            File.Copy(Catalog.ResolveMediaPath(fixtures, name), Path.Combine(root, name));
        File.Copy(Path.Combine(root, "example.heic"), Path.Combine(root, "alias.HEIF"));
        File.WriteAllText(Path.Combine(root, "broken.mp4"), "not a video");
        File.WriteAllText(Path.Combine(root, "broken.heic"), "not a photo");
        var live = File.Exists(Path.Combine(fixtures, "live.heic")) ? "live.heic" : "live.jpg";
        if (live == "live.heic") File.Copy(Catalog.ResolveMediaPath(fixtures, live), Path.Combine(root, live));
        else
        {
            using var still = new ImageMagick.MagickImage(ImageMagick.MagickColors.Blue, 320, 180);
            var exif = new ImageMagick.ExifProfile();
            exif.SetValue(ImageMagick.ExifTag.MakerNote, Convert.FromHexString("4170706C6520694F530000014D4D000100110002000000250000002000000000")
                .Concat("12345678-1234-4321-abcd-0123456789ab\0"u8.ToArray()).ToArray());
            still.SetProfile(exif);
            still.Write(Path.Combine(root, live));
        }
        var ffmpeg = Path.GetFullPath("runtime/ffmpeg-fixtures-8.1.2/ffmpeg-8.1.2-essentials_build/bin/ffmpeg.exe");
        using (var tool = File.OpenRead(ffmpeg))
            Check(Convert.ToHexString(SHA256.HashData(tool)) == "1326DDE4C84FF1F96FE6B8916C5BED29E163E9B5DCCF995F6F3DB069D143EC5E", "fixture generator hash");
        using (var remux = Process.Start(new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false, CreateNoWindow = true,
            ArgumentList = { "-v", "error", "-nostdin", "-n", "-i", Path.Combine(root, "h264.mp4"),
                "-t", "2", "-c", "copy", "-an", "-movflags", "use_metadata_tags",
                "-metadata", "com.apple.quicktime.content.identifier=12345678-1234-4321-ABCD-0123456789AB",
                Path.Combine(root, "motion.mov") }
        })!)
        {
            await remux.WaitForExitAsync();
            Check(remux.ExitCode == 0, "test movie with Live Photo metadata");
        }
        foreach (var (file, video, audio) in new[] { ("legacy.AVI", "mpeg4", "mp3"), ("sample.mkv", "copy", "copy"), ("legacy.wmv", "wmv2", "wmav2") })
        {
            using var encode = Process.Start(new ProcessStartInfo(ffmpeg)
            {
                UseShellExecute = false, CreateNoWindow = true,
                ArgumentList = { "-v", "error", "-nostdin", "-n", "-i", Path.Combine(root, "h264.mp4"),
                    "-c:v", video, "-c:a", audio, Path.Combine(root, file) }
            })!;
            await encode.WaitForExitAsync();
            Check(encode.ExitCode == 0, "generated " + file);
        }
        foreach (var path in Directory.GetFiles(root)) File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        var hashes = Directory.GetFiles(root).ToDictionary(path => path, path => SHA256.HashData(File.ReadAllBytes(path)));
        await window.ScanFolderAsync(root);
        Check(window.PhotoList.Items.Count == 12, "HEIC/HEIF and video indexed");
        var items = window.PhotoList.Items.Cast<PhotoItem>().ToList();
        foreach (var name in new[] { "example.heic", "alias.HEIF" })
        {
            var item = items.Single(item => item.Record.RelativePath == name);
            Check(item.Record.Error is null && item.Record.Width == 1280 && item.Record.Height == 854, "HEIC metadata " + name);
            window.PhotoList.SelectedItem = item;
            await window.PreviewTask;
            Check(window.Preview.Source is BitmapSource { PixelWidth: 1280, PixelHeight: 854 }, "HEIC preview " + name);
        }
        foreach (var name in new[] { "legacy.AVI", "sample.mkv", "legacy.wmv", "h264.mp4", "hevc10.mov", "hevc10.mp4" })
        {
            window.PhotoList.SelectedItem = items.Single(item => item.Record.RelativePath == name);
            await window.PreviewTask;
            Check(window.Metadata.Text.Contains("정보 없음(위치 추정하지 않음)") && window.Metadata.Text.Contains("320 × 180")
                && window.RawTags.Text.Contains("\"MetadataStatus\":\"read\""), "video probed without invented location " + name);
            var pane = window.VideoPanel;
            var player = pane.Player ?? throw new Exception("FAIL: video player not created");
            player.Mute = true;
            Check(pane.EngineVersion.StartsWith("3.0.24") && pane.PlayButton.IsEnabled && !player.IsPlaying,
                "latest stable engine ready without autoplay " + name);
            using var media = player.Media ?? throw new Exception("FAIL: video media missing");
            Click(pane.PlayButton);
            await UntilAsync(() => player.IsPlaying && player.Time > 250 &&
                media.Statistics is { DecodedVideo: > 0, DisplayedPictures: > 0, PlayedAudioBuffers: > 0 }, "video and audio output " + name);
            Click(pane.PauseButton);
            await UntilAsync(() => player.State == VLCState.Paused, "pause " + name);
            Check(media.Statistics is { DecodedAudio: > 0 }, "audio decoded while muted " + name);
            var snapshot = Path.Combine(output, name + "-frame.png");
            Check(player.TakeSnapshot(0, snapshot, 0, 0), "decoded video snapshot requested " + name);
            await UntilAsync(() => File.Exists(snapshot) && new FileInfo(snapshot).Length > 512, "snapshot saved " + name);
            using (var frame = new ImageMagick.MagickImage(snapshot))
                Check(frame.Width == 320 && frame.Height == 180, "snapshot pixel dimensions " + name);
            await UntilAsync(() => player.IsSeekable, "seekable " + name);
            pane.Seek.Value = 0.6;
            await UntilAsync(() => player.Position > 0.45, "seek " + name);
            pane.Volume.Value = 42;
            await UntilAsync(() => player.Volume == 42, "volume " + name);
            var decodedBeforeResume = media.Statistics is { } previousStats ? previousStats.DecodedVideo : 0;
            Click(pane.PlayButton);
            await UntilAsync(() => player.IsPlaying, "resume " + name);
            await UntilAsync(() => player.Time >= 6000 && media.Statistics is { } afterStats && afterStats.DecodedVideo > decodedBeforeResume,
                "resumed video advances and decodes " + name);
            Click(pane.StopButton);
            await UntilAsync(() => !player.IsPlaying, "stop " + name);
        }
        window.PhotoList.SelectedItem = items.Single(item => item.Record.RelativePath == "broken.mp4");
        await window.PreviewTask;
        Check(!window.VideoPanel.PlayButton.IsEnabled && window.PreviewHint.Text.Contains("실패"), "invalid video fails visibly");
        window.PhotoList.SelectedItem = items.Single(item => item.Record.RelativePath == "h264.mp4");
        await window.PreviewTask;
        window.VideoPanel.Player!.Mute = true;
        Click(window.VideoPanel.PlayButton);
        await UntilAsync(() => window.VideoPanel.Player.IsPlaying, "switch test playing");
        window.PhotoList.SelectedItem = items.Single(item => item.Record.RelativePath == "example.heic");
        await window.PreviewTask;
        Check(!window.VideoPanel.Player.IsPlaying && window.VideoPanel.Visibility == Visibility.Collapsed, "photo selection stops video");
        var paired = items.Single(item => item.Record.RelativePath == live);
        Check(paired.StateLabel == "LIVE 사진" && items.Single(i => i.StateLabel == "LIVE 영상").Record.RelativePath == "motion.mov",
            "paired rows labelled " + live);
        window.PhotoList.SelectedItem = paired;
        await window.PreviewTask;
        var bitmap = window.Preview.Source;
        Check(bitmap != null && window.LiveButton.IsVisible && !window.VideoPanel.Player.IsPlaying, "still first without autoplay");
        Click(window.LiveButton);
        await UntilAsync(() => window.VideoPanel.Player.IsPlaying && window.VideoPanel.Player.Time > 100, "paired video plays");
        using (var motion = window.VideoPanel.Player.Media)
            Check(motion?.Statistics is { DecodedVideo: > 0 }, "paired video decoded");
        await UntilAsync(() => window.Viewer.IsVisible && !window.VideoPanel.IsVisible, "end returns to photo");
        Check(ReferenceEquals(window.Preview.Source, bitmap) && ReferenceEquals(window.PhotoList.SelectedItem, paired)
            && !window.PreviewHint.Text.Contains("실패"), "still and selection retained");
        Click(window.LiveButton);
        await UntilAsync(() => window.VideoPanel.Player.IsPlaying, "replay paired video");
        Click(window.LiveButton);
        Check(window.Viewer.IsVisible && !window.VideoPanel.Player.IsPlaying, "manual return to still");
        Click(window.LiveButton);
        await UntilAsync(() => window.VideoPanel.Player.IsPlaying, "play before fullscreen");
        var show = window.CreateSlideshow(false);
        Check(show != null && !window.VideoPanel.Player.IsPlaying && window.Viewer.IsVisible, "fullscreen stops live movie");
        show!.Close();
        Click(window.LiveButton);
        window.PhotoList.SelectedItem = items.Single(item => item.Record.RelativePath == "example.heic");
        await window.PreviewTask;
        Check(!window.VideoPanel.Player.IsPlaying && !window.LiveButton.IsVisible, "selection cancels pending live playback");
        var closing = new MainWindow(Path.Combine(output, "catalog.sqlite")) { ShowInTaskbar = false, ShowActivated = false };
        closing.Show();
        await closing.ScanFolderAsync(root);
        closing.PhotoList.SelectedItem = closing.PhotoList.Items.Cast<PhotoItem>().Single(item => item.Record.RelativePath == "hevc10.mov");
        await closing.PreviewTask;
        closing.VideoPanel.Player!.Mute = true;
        Click(closing.VideoPanel.PlayButton);
        await UntilAsync(() => closing.VideoPanel.Player.IsPlaying, "close test playing");
        closing.Close();
        Check(!closing.IsVisible, "close while playing completes");
        await CheckMixedAsync(window, items, Path.Combine(output, "catalog.sqlite"));
        Check(hashes.All(pair => pair.Value.SequenceEqual(SHA256.HashData(File.ReadAllBytes(pair.Key)))), "all source hashes unchanged");
        File.WriteAllText(Path.Combine(output, "result.txt"), "PASS: HEIC/HEIF, MP4, MOV, AVI, MKV, WMV, fullscreen and mixed show; original hashes unchanged.");
        Console.WriteLine("PASS: iPhone media integration test completed");
    }

    private static async Task CheckMixedAsync(MainWindow window, List<PhotoItem> items, string database)
    {
        string[] order = ["example.heic", "motion.mov", "broken.mp4", "alias.HEIF", "sample.mkv"];
        for (var i = 0; i < order.Length; i++)
            Catalog.CorrectDate(database, items.Single(x => x.Record.RelativePath == order[i]).Record, new DateOnly(2035, 1, 5 - i));
        window.FromDate.SelectedDate = new DateTime(2035, 1, 1);
        window.ToDate.SelectedDate = new DateTime(2035, 1, 5);
        await window.RefreshRowsAsync();
        window.SlideInterval.Text = "1";
        window.VideoPanel.Volume.Value = 0;
        window.PhotoList.SelectedIndex = 4;
        await window.PreviewTask;
        Check(window.FullScreen.IsEnabled && window.Slideshow.IsEnabled && !window.Zoom.IsEnabled, "video toolbar");
        Click(window.VideoPanel.PlayButton);
        await UntilAsync(() => window.VideoPanel.Player!.Time > 1400, "preview before fullscreen");
        var single = window.CreateSlideshow(false)!;
        single.Show();
        try
        {
            await UntilAsync(() => single.Movie.Player?.IsPlaying == true && single.Movie.Player.Time > 0, "fullscreen MKV starts");
            Check(single.Current?.RelativePath == "sample.mkv" && single.Movie.Player!.Time >= 1000
                && !window.VideoPanel.Player!.IsPlaying && !single.IsPlaying, "fullscreen continues selected movie without overlap");
            using var movie = single.Movie.Player!.Media!;
            await UntilAsync(() => movie.Statistics is { DisplayedPictures: > 0, PlayedAudioBuffers: > 0 }, "fullscreen output");
            Click(single.Movie.PauseButton);
            await UntilAsync(() => single.Movie.Player!.State == VLCState.Paused, "fullscreen pause");
            Click(single.Movie.PlayButton);
            await UntilAsync(() => single.Movie.Player!.IsPlaying, "fullscreen resume");
            single.Movie.Seek.Value = 0.85;
            await UntilAsync(() => single.Hint.Text.Contains("재생 완료"), "fullscreen stops after one movie");
            Check(single.Current?.RelativePath == "sample.mkv" && !single.IsPlaying, "no advance after standalone playback");
        }
        finally { single.Close(); }
        window.PhotoList.SelectedIndex = 0;
        await window.PreviewTask;
        var mixed = window.CreateSlideshow(true)!;
        mixed.Show();
        try
        {
            await UntilAsync(() => mixed.Photo.Source != null, "mixed photo first");
            await UntilAsync(() => mixed.Movie.Player?.Time > 200, "mixed movie playing");
            Click(mixed.PlayPause);
            await UntilAsync(() => mixed.Movie.Player!.State == VLCState.Paused, "mixed pause");
            await Task.Delay(1100);
            Check(mixed.Current?.RelativePath == "motion.mov" && !mixed.IsPlaying, "mixed paused past photo interval");
            Click(mixed.PlayPause);
            await UntilAsync(() => mixed.Movie.Player!.Time > 1150, "movie outlasts photo timer");
            await UntilAsync(() => mixed.Current?.RelativePath == "alias.HEIF", "mixed skips invalid video at end of movie");
            Check(mixed.Photo.Source != null && !mixed.Movie.IsVisible && !mixed.Movie.Player!.IsPlaying, "mixed photo restored");
            await UntilAsync(() => mixed.Current?.RelativePath == "sample.mkv" && mixed.Movie.Player!.IsPlaying, "mixed next movie");
            await UntilAsync(() => mixed.Movie.Seek.IsEnabled, "mixed seek enabled");
            mixed.Movie.Seek.Value = 0.85;
            await UntilAsync(() => !mixed.IsPlaying && mixed.Hint.Text.Contains("마지막"), "mixed stops at filtered end");
            Click(mixed.Previous);
            await mixed.DisplayTask;
            Check(mixed.Current?.RelativePath == "alias.HEIF" && !mixed.Movie.IsVisible, "mixed previous photo");
            Click(mixed.Next);
            await mixed.DisplayTask;
            await UntilAsync(() => mixed.Movie.Player!.IsPlaying, "manual movie after photo");
        }
        finally { mixed.Close(); }
        Check(!mixed.IsPlaying && !mixed.IsVisible, "mixed close during playback");
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static async Task UntilAsync(Func<bool> condition, string message)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(12)) throw new Exception("FAIL: timeout " + message);
            await Task.Delay(40);
        }
        Console.WriteLine("PASS: " + message);
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception("FAIL: " + message);
        Console.WriteLine("PASS: " + message);
    }
}

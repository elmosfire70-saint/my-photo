// 일반 WPF 사진함 또는 합성 자료 전용 UI 검사를 실행합니다.
using System.IO;
using System.Windows;

namespace PhotoLibrary.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length != 0 && args is not ["--smoke-test", _] && args is not ["--slideshow-test", _]
            && args is not ["--map-test", _] && args is not ["--map-live-test", _] && args is not ["--iphone-test", _, _]
            && args is not ["--raw-test", _, _] && args is not ["--playback-test", _, _])
        {
            Console.Error.WriteLine("Usage: PhotoLibrary.Desktop [--smoke-test OUT | --slideshow-test OUT | --map-test OUT | --map-live-test OUT | --iphone-test OUT FIXTURES | --raw-test OUT FIXTURES | --playback-test OUT CLIP_UNDER_TEST_ARTIFACTS]");
            return 1;
        }
        var testing = args.Length > 0;
        if (testing)
        {
            var output = Path.GetFullPath(args[1]);
            if (!output.StartsWith(Path.GetFullPath("test-artifacts") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || Directory.Exists(output) || File.Exists(output)) return 1;
            for (var parent = Directory.GetParent(output); parent is not null; parent = parent.Parent)
                if (parent.Exists && parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) return 1;
        }
        var database = testing ? Path.Combine(Path.GetFullPath(args[1]), "catalog.sqlite")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyPhoto", "catalog.sqlite");
        // 창 크기 변경·폴더 선택 중 그래픽 장치 응답 지연에 대비해 사진함의 WPF 가속만 우회합니다.
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        var app = new Application();
        var window = new MainWindow(database, onlineMaps: !testing, checkStartup: !testing);
        var result = 0;
        if (testing)
        {
            window.ShowActivated = false;
            window.ShowInTaskbar = false;
            window.Loaded += async (_, _) =>
            {
                try
                {
                    if (args[0] == "--iphone-test") await IphoneSmokeTest.RunAsync(window, args[1], args[2]);
                    else if (args[0] == "--playback-test") await IphoneSmokeTest.PlaybackAsync(window, args[1], args[2]);
                    else if (args[0] == "--raw-test") await RawSmokeTest.RunAsync(window, args[1], args[2]);
                    else if (args[0] == "--slideshow-test") await SlideshowSmokeTest.RunAsync(window, args[1]);
                    else if (args[0] is "--map-test" or "--map-live-test") await MapSmokeTest.RunAsync(window, args[1], args[0] == "--map-live-test");
                    else await UiSmokeTest.RunAsync(window, args[1]);
                }
                catch (Exception exception) { Console.Error.WriteLine(exception); result = 1; }
                finally { window.Close(); }
            };
        }
        app.Run(window);
        return result;
    }
}

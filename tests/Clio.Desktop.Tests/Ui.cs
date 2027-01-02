using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Clio.Application;
using Clio.Demo;
using Clio.Presentation;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Clio.Desktop.Tests;

/// <summary>所有測試共用一個 WPF 執行緒與 Application。</summary>
internal static class UiThread
{
    private static readonly Lazy<Dispatcher> Shared = new(() =>
    {
        var ready = new TaskCompletionSource<Dispatcher>();
        var thread = new Thread(() =>
        {
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return ready.Task.GetAwaiter().GetResult();
    });

    public static Task Run(Func<Task> test) => Shared.Value.InvokeAsync(test).Task.Unwrap();
}

internal sealed class FakePicker : ISourcePicker
{
    public IReadOnlyList<string> Next { get; set; } = [];

    public int FileCalls { get; private set; }

    public int FolderCalls { get; private set; }

    public Task<IReadOnlyList<string>> PickFilesAsync()
    {
        FileCalls++;
        return Task.FromResult(Next);
    }

    public Task<IReadOnlyList<string>> PickFolderAsync()
    {
        FolderCalls++;
        return Task.FromResult(Next);
    }
}

/// <summary>把每個路徑換成很長的文字。</summary>
internal sealed class LongPathQueries(DemoBackend inner) : ILogQueryService
{
    public static readonly string Path = "/api/" + string.Concat(Enumerable.Repeat("very-long-segment%20", 30));

    public async Task<Page<RequestSummary>> GetRequestsAsync(PageQuery query, CancellationToken cancellationToken)
    {
        var page = await inner.GetRequestsAsync(query, cancellationToken);
        return page with { Items = [.. page.Items.Select(r => r with { UriStem = Path })] };
    }

    public Task<Page<IssueSummary>> GetIssuesAsync(PageQuery query, CancellationToken cancellationToken) =>
        inner.GetIssuesAsync(query, cancellationToken);

    public async Task<RequestDetail?> GetRequestDetailAsync(EntryKey key, CancellationToken cancellationToken) =>
        await inner.GetRequestDetailAsync(key, cancellationToken) is { } detail
            ? detail with { Fields = [new("cs-uri-stem", Path)] }
            : null;
}

/// <summary>開啟真實的主視窗，以系統按鍵輸入操作。</summary>
internal sealed class TestWindow : IDisposable
{
    public FakePicker Picker { get; } = new();

    public ShellViewModel Shell { get; }

    public MainWindow Window { get; }

    public TestWindow(
        double width, double height, Func<TimeSpan, CancellationToken, Task>? delay = null, Func<DemoBackend, ILogQueryService>? queries = null)
    {
        var demo = new DemoBackend(delay ?? ((_, _) => Task.CompletedTask));
        Shell = new(Picker, demo, demo, queries?.Invoke(demo) ?? demo, TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8"));
        Window = Show(width, height);
    }

    /// <summary>以其他服務組裝的主視窗。</summary>
    public TestWindow(double width, double height, Func<FakePicker, ShellViewModel> shell)
    {
        Shell = shell(Picker);
        Window = Show(width, height);
    }

    private MainWindow Show(double width, double height)
    {
        var window = new MainWindow(Shell) { Width = width, Height = height, WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
        window.Show();
        window.Activate();
        Native.SetForegroundWindow(new WindowInteropHelper(window).Handle);
        return window;
    }

    public T Find<T>(string name) where T : FrameworkElement =>
        (T)(Window.FindName(name) ?? Explorer.FindName(name) ?? ((SettingsView)Window.FindName("SettingsPage")).FindName(name) ?? ((AnalysisView)Explorer.FindName("AnalysisPage")).FindName(name)
            ?? ((ExportView)Window.FindName("ExportPage")).FindName(name)
            ?? throw new InvalidOperationException(name));

    private ExplorerView Explorer => (ExplorerView)Window.FindName("ExplorerView");

    public async Task Import(DemoScenario scenario)
    {
        await Open(scenario);
        Shell.StartImportCommand.Execute();
        await Idle();
    }

    public async Task Open(DemoScenario scenario, bool folder = false)
    {
        Picker.Next = [DemoPath.Create(scenario, folder)];
        Shell.OpenFilesCommand.Execute();
        await Idle();
    }

    public static async Task Idle() =>
        await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

    /// <summary>只把輸入送給自己的視窗。其他程式短暫取得前景時，最多等待兩秒搶回。</summary>
    private async Task EnsureForeground()
    {
        var handle = new WindowInteropHelper(Window).Handle;
        for (var i = 0; i < 40; i++)
        {
            if (Native.GetForegroundWindow() == handle)
            {
                return;
            }

            Window.Activate();
            Native.SetForegroundWindow(handle);
            await Task.Delay(50);
        }

        Assert.Fail("測試視窗不在前景，無法送出輸入。");
    }

    public async Task Press(params Key[] keys)
    {
        await EnsureForeground();
        foreach (var key in keys)
        {
            Native.Key(KeyInterop.VirtualKeyFromKey(key), down: true);
        }

        foreach (var key in keys.Reverse())
        {
            Native.Key(KeyInterop.VirtualKeyFromKey(key), down: false);
        }

        await Task.Delay(60);
        await Idle();
    }

    /// <summary>重複按鍵直到焦點到達指定位置。</summary>
    public async Task Move(Key key, string target)
    {
        for (var i = 0; i < 30 && Focused != target; i++)
        {
            await Press(key);
        }

        Assert.Equal(target, Focused);
    }

    /// <summary>以系統滑鼠輸入點選元件中央。</summary>
    public async Task Click(FrameworkElement element)
    {
        await EnsureForeground();
        var point = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
        Native.Click((int)point.X, (int)point.Y);
        await Task.Delay(60);
        await Idle();
    }

    /// <summary>以系統滑鼠在元件內拖曳。<paramref name="beforeRelease"/> 在放開前執行。</summary>
    public async Task Drag(FrameworkElement element, Point from, Point to, Func<Task>? beforeRelease = null)
    {
        await EnsureForeground();
        var (start, end) = (element.PointToScreen(from), element.PointToScreen(to));
        Native.Move((int)start.X, (int)start.Y);
        await Task.Delay(60);
        Native.Button(down: true);
        try
        {
            for (var i = 1; i <= 4; i++)
            {
                await Task.Delay(40);
                Native.Move((int)(start.X + (end.X - start.X) * i / 4), (int)(start.Y + (end.Y - start.Y) * i / 4));
            }

            await Task.Delay(60);
            await Idle();
            if (beforeRelease is not null)
            {
                await beforeRelease();
            }
        }
        finally
        {
            Native.Button(down: false);
        }

        await Task.Delay(60);
        await Idle();
    }

    public static string Focused => Keyboard.FocusedElement switch
    {
        ListViewItem { DataContext: RowViewModel row } => $"{row.Source}:{row.Line}",
        ListViewItem { DataContext: TrendBucketRow bucket } => $"Bucket:{bucket.Index}",
        ListViewItem { DataContext: GroupRowViewModel group } => $"Group:{group.Name}",
        TreeViewItem { DataContext: SourceNode node } => $"Tree:{node.Name}",
        CheckBox { DataContext: ExportFieldOption option } => $"Field:{option.Name}",
        TextBox box => System.Windows.Automation.AutomationProperties.GetName(box),
        TabItem tab => tab.IsSelected ? "SelectedTab" : "Tab",
        FrameworkElement element => element.Name.Length > 0 ? element.Name : element.GetType().Name,
        var other => other?.ToString() ?? "(none)",
    };

    /// <summary>以指定縮放輸出視窗內容。設定 CLIO_SCREENSHOTS 時才寫檔。</summary>
    public void Capture(string name, double scale = 1)
    {
        if (Environment.GetEnvironmentVariable("CLIO_SCREENSHOTS") is not { Length: > 0 } folder)
        {
            return;
        }

        var content = (FrameworkElement)Window.Content;
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(content.ActualWidth * scale), (int)Math.Ceiling(content.ActualHeight * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var background = new DrawingVisual();
        using (var context = background.RenderOpen())
        {
            context.DrawRectangle(Window.Background, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        }

        bitmap.Render(background);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
    }

    public void Dispose() => Window.Close();
}

internal static class Native
{
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    public static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int x, int y, uint data, nuint extra);

    public static void Click(int x, int y)
    {
        SetCursorPos(x, y);
        mouse_event(0x0002, 0, 0, 0, 0);
        mouse_event(0x0004, 0, 0, 0, 0);
    }

    public static void Move(int x, int y) => SetCursorPos(x, y);

    public static void Button(bool down) => mouse_event(down ? 0x0002u : 0x0004u, 0, 0, 0, 0);

    public static void Key(int virtualKey, bool down)
    {
        // 方向鍵等需要 KEYEVENTF_EXTENDEDKEY，否則會被視為數字鍵盤。
        var extended = virtualKey is >= 0x21 and <= 0x28 ? 1u : 0u;
        keybd_event((byte)virtualKey, 0, extended | (down ? 0u : 2u), 0);
    }
}

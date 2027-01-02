param($shots, $count)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Collections.Generic; using System.Diagnostics; using System.Runtime.InteropServices; using System.Threading;
public static class Ui {
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr c);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w);
  [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr w, uint m, IntPtr a, IntPtr b, uint flags, uint ms, out IntPtr r);
  static Thread thread; static volatile bool stop; static List<double> times; static long peak;
  // 每 15 毫秒送一個空訊息給視窗，回應時間就是 UI 執行緒忙碌的時間。
  public static void Start(IntPtr window, int pid) {
    stop = false; times = new List<double>(); peak = 0;
    thread = new Thread(() => {
      var process = Process.GetProcessById(pid);
      while (!stop) {
        var watch = Stopwatch.StartNew(); IntPtr r;
        SendMessageTimeoutW(window, 0, IntPtr.Zero, IntPtr.Zero, 0, 10000, out r);
        times.Add(watch.Elapsed.TotalMilliseconds);
        if (times.Count % 10 == 0) { process.Refresh(); peak = Math.Max(peak, process.WorkingSet64); }
        Thread.Sleep(15);
      }
    });
    thread.Start();
  }
  public static string Stop() {
    stop = true; thread.Join(); times.Sort(); var n = times.Count;
    return string.Format("ui samples {0}, median {1:F1} ms, p99 {2:F1} ms, max {3:F1} ms, over 100 ms {4}, peak working set {5} MB",
      n, times[n / 2], times[(int)(n * 0.99)], times[n - 1], times.FindAll(t => t > 100).Count, peak / 1048576);
  }
}
'@
[Ui]::SetProcessDpiAwarenessContext([IntPtr]::new(-4)) | Out-Null
New-Item -ItemType Directory -Force $shots | Out-Null
$log = Join-Path $env:RUNNER_TEMP 'large.log'
python docs/deliveries/005e/large.py write $count $log
"log: $([int]((Get-Item $log).Length / 1MB)) MB, cpu: $((Get-CimInstance Win32_Processor).Name) x $env:NUMBER_OF_PROCESSORS, ram: $([int]((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB)) GB"
$out = Join-Path $env:RUNNER_TEMP 'out'
New-Item -ItemType Directory -Force $out | Out-Null
function Shot($name) {
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = [Drawing.Bitmap]::new($b.Width, $b.Height)
  [Drawing.Graphics]::FromImage($bmp).CopyFromScreen(0, 0, 0, 0, $bmp.Size)
  $bmp.Save("$shots\$name.png")
}
function Keys($k) { [Windows.Forms.SendKeys]::SendWait($k); Start-Sleep -Milliseconds 800 }
$p = Start-Process (Get-ChildItem src/Clio.Desktop/bin/Release -Recurse -Filter Clio.exe)[0].FullName -PassThru
for ($i = 0; $i -lt 120 -and $p.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $p.Refresh() }
Start-Sleep 2
$window = $p.MainWindowHandle
[Ui]::SetForegroundWindow($window) | Out-Null
$root = [Windows.Automation.AutomationElement]::FromHandle($window)
function Find($id) { $root.FindFirst('Descendants', [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, $id)) }
function WaitFor($id) {
  for ($i = 0; $i -lt 240; $i++) { $e = Find $id; if ($e -and -not $e.Current.IsOffscreen -and $e.Current.IsEnabled) { return $e }; Start-Sleep -Milliseconds 250 }
  Shot 'timeout'; throw "timeout $id"
}
Keys '^o'; Start-Sleep 2
Keys $log; Keys '{ENTER}'; Start-Sleep 2
[Ui]::Start($window, $p.Id)
$watch = [Diagnostics.Stopwatch]::StartNew()
Keys '{ENTER}'
$null = WaitFor 'ExportButton'
"import: $($watch.Elapsed.TotalSeconds.ToString('F1')) s; $([Ui]::Stop())"
(Find 'ExportButton').SetFocus(); Keys '{ENTER}'
$null = WaitFor 'ExportFileButton'; Start-Sleep 2

function Save($name) {
  (Find 'ExportFileButton').SetFocus(); Keys '{ENTER}'; Start-Sleep 2
  Keys "$out\$name"
  [Ui]::Start($window, $p.Id)
  $script:watch = [Diagnostics.Stopwatch]::StartNew()
  [Windows.Forms.SendKeys]::SendWait('{ENTER}')
}
foreach ($ext in 'csv', 'xlsx', 'json') {
  if ($ext -ne 'csv') { (WaitFor 'FormatBox').SetFocus(); Keys '{DOWN}' }
  Save "large.$ext"
  if ($ext -eq 'xlsx') { Start-Sleep 3; Shot 'large-busy' }
  while (-not (Test-Path "$out\large.$ext")) { if ($watch.Elapsed.TotalSeconds -gt 90) { Shot 'timeout'; throw "timeout $ext" }; Start-Sleep -Milliseconds 50 }
  "${ext}: $($watch.Elapsed.TotalSeconds.ToString('F1')) s, $([int]((Get-Item "$out\large.$ext").Length / 1MB)) MB; $([Ui]::Stop())"
  Start-Sleep 1
}
Shot 'large-completed'

# 匯出到一半取消，核對沒有留下任何檔案。
Save 'canceled.json'
while (-not (Get-ChildItem $out -Filter *.tmp | ? { $_.Length -gt 5MB })) { if ($watch.Elapsed.TotalSeconds -gt 60) { throw 'timeout cancel' }; Start-Sleep -Milliseconds 50 }
$cancel = WaitFor 'CancelExportButton'
$size = [int]((Get-ChildItem $out -Filter *.tmp)[0].Length / 1MB)
$watch.Restart()
$cancel.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
while (Get-ChildItem $out -Filter *.tmp) { if ($watch.Elapsed.TotalSeconds -gt 60) { throw 'timeout cleanup' }; Start-Sleep -Milliseconds 10 }
"cancel at $size MB: cleaned in $($watch.ElapsedMilliseconds) ms; $([Ui]::Stop())"
"files: $((Get-ChildItem $out).Name -join ', ')"
Start-Sleep 1
Keys '{ESC}'
"closing"
$p.CloseMainWindow() | Out-Null
"exited: $($p.WaitForExit(15000)) code $($p.ExitCode)"
"left in data: $((Get-ChildItem "$env:LOCALAPPDATA\Clio" -Recurse -ErrorAction Ignore).FullName -join ', ')"

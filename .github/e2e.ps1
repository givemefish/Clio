param($shots)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Hc {
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct H { public int size; public int flags; public string scheme; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SystemParametersInfoW(int a, int b, ref H h, int w);
  public static bool On() { var h = new H { flags = 1, scheme = "High Contrast Black" }; h.size = Marshal.SizeOf(h); return SystemParametersInfoW(0x43, h.size, ref h, 2); }
  [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr c);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w);
}
'@
[Hc]::SetProcessDpiAwarenessContext([IntPtr]::new(-4)) | Out-Null
New-Item -ItemType Directory -Force $shots | Out-Null
$logs = Join-Path $env:RUNNER_TEMP 'logs'
New-Item -ItemType Directory -Force $logs | Out-Null
Set-Content "$logs\A.log" "#Fields: date time cs-uri-stem sc-status time-taken sc-bytes cs-bytes`n2026-08-01 10:00:00 /pay 200 0 100 10`n2026-08-01 10:01:00 /pay 503 900 200 20`n2026-08-01 10:01:59.9999999 /pay 200 100 - 0`n2026-08-01 10:03:00 /cart 404 - 0 -`n- - /pay 502 800 600 60" -NoNewline
function Shot($name) {
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = [Drawing.Bitmap]::new($b.Width, $b.Height)
  [Drawing.Graphics]::FromImage($bmp).CopyFromScreen(0, 0, 0, 0, $bmp.Size)
  $bmp.Save("$shots\003e-$name.png")
}
function Keys($k) { [Windows.Forms.SendKeys]::SendWait($k); Start-Sleep -Milliseconds 800 }
$data = "$env:LOCALAPPDATA\Clio"
"data before: $(Test-Path $data)"
$p = Start-Process (Get-ChildItem src/Clio.Desktop/bin/Release -Recurse -Filter Clio.exe)[0].FullName -PassThru
Start-Sleep 4
[Hc]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
"high contrast: $([Hc]::On())"
Start-Sleep 2
[Hc]::SetForegroundWindow($p.MainWindowHandle) | Out-Null
Keys '^o'; Start-Sleep 2
Shot 'hc-0-dialog'
Keys "$logs\A.log"; Keys '{ENTER}'; Start-Sleep 2
Shot 'hc-1-confirm'
Keys '{ENTER}'; Start-Sleep 3
$root = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
function Find($id) { $root.FindFirst('Descendants', [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, $id)) }
(Find 'AnalysisTab').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 2
(Find 'ByUriButton').GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 2
(Find 'GroupList').SetFocus(); Start-Sleep 1
Keys '{DOWN}'
(Find 'ApplyGroupButton').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2
(Find 'ViewMatchesButton').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2
Keys '{DOWN}'
Keys '{DOWN}'
Shot 'hc-2-matches'
Keys '{ENTER}'; Start-Sleep 1
Shot 'hc-3-detail'
Keys '{ESC}'
"sessions while open: $((Get-ChildItem $data\Sessions -ErrorAction Ignore).Count)"
Keys '%{F4}'
"exited: $($p.WaitForExit(8000)) code $($p.ExitCode)"
"left in data: $((Get-ChildItem $data -Recurse -ErrorAction Ignore).FullName -join ', ')"
Move-Item "$logs\A.log" "$logs\moved.log"
"input movable: True"


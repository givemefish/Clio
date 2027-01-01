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
Set-Content "$logs\A.log" "#Version: 1.0`n#Fields: date time cs-uri-stem sc-status time-taken sc-bytes`n2026-08-01 14:00:00 /orders 200 0 4294967296`n#Fields: sc-status cs-uri-stem time-taken x-trace`n503 /orders - t-7`n500 /broken`n200 /health 8 t-9" -NoNewline
function Shot($name) {
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = [Drawing.Bitmap]::new($b.Width, $b.Height)
  [Drawing.Graphics]::FromImage($bmp).CopyFromScreen(0, 0, 0, 0, $bmp.Size)
  $bmp.Save("$shots\002e-$name.png")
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
Keys '{DOWN}'; Keys '{HOME}'; Keys '{DOWN}'; Keys '{DOWN}'; Keys '{ENTER}'; Start-Sleep 1
Shot 'hc-2-detail'
$root = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
$text = $root.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name } | ? { $_ }
"names: " + ($text -join ' | ')
"masked only: $(-not ($text -match 't-[79]'))"
"sessions while open: $((Get-ChildItem $data\Sessions -ErrorAction Ignore).Count)"
Keys '%{F4}'
"exited: $($p.WaitForExit(8000)) code $($p.ExitCode)"
"left in data: $((Get-ChildItem $data -Recurse -ErrorAction Ignore).FullName -join ', ')"
Move-Item "$logs\A.log" "$logs\moved.log"
"input movable: True"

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
Set-Content "$logs\A.log" "#Fields: date time c-ip cs-uri-stem sc-status cs(User-Agent) cs(Referer) X-Forwarded-For`n2026-08-01 10:00:00 10.0.0.2 /pay 200 Mozilla/5.0+(Windows+NT+10.0;+Win64;+x64)+AppleWebKit/537.36+(KHTML,+like+Gecko)+Chrome/143.0.0.0+Safari/537.36 https://ref.example/SECRET 1.2.3.4,+10.0.0.1`n2026-08-01 10:01:00 198.51.100.9 /pay 503 - - 1.2.3.4" -NoNewline
$out = Join-Path $env:RUNNER_TEMP 'out'
New-Item -ItemType Directory -Force $out | Out-Null
function Shot($name) {
  $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds
  $bmp = [Drawing.Bitmap]::new($b.Width, $b.Height)
  [Drawing.Graphics]::FromImage($bmp).CopyFromScreen(0, 0, 0, 0, $bmp.Size)
  $bmp.Save("$shots\005d-$name.png")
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
$root = [Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
function Find($id) { $root.FindFirst('Descendants', [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty, $id)) }
function Invoke($id) { (Find $id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 2 }
function Box($name) {
  $type = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::CheckBox)
  $named = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $name)
  $root.FindFirst('Descendants', [Windows.Automation.AndCondition]::new($type, $named))
}
Keys '^o'; Start-Sleep 2
Keys "$logs\A.log"; Keys '{ENTER}'; Start-Sleep 2
Keys '{ENTER}'; Start-Sleep 3
Shot 'hc-0-entry'
Invoke 'ExportButton'
Shot 'hc-1-export'
(Box '對端 IP，peer_ip，可能含個資').SetFocus(); Keys ' '; Start-Sleep 1
Shot 'hc-2-fields'
(Find 'ExportFileButton').SetFocus(); Keys '{ENTER}'; Start-Sleep 2
Shot 'hc-3-dialog'
Keys "$out\first"; Keys '{ENTER}'; Start-Sleep 3
Shot 'hc-4-completed'
"files: $((Get-ChildItem $out).Name -join ', ')"
(Find 'ExportFileButton').SetFocus(); Keys '{ENTER}'; Start-Sleep 2
Keys "$out\first.csv"; Keys '{ENTER}'; Start-Sleep 2
Shot 'hc-5-overwrite'
Keys '%y'; Start-Sleep 3
Shot 'hc-6-replaced'
(Find 'ExportFileButton').SetFocus(); Keys '{ENTER}'; Start-Sleep 2
Keys "$logs\A.log"; Keys '{ENTER}'; Start-Sleep 2
Shot 'hc-7-input-prompt'
Keys '%y'; Start-Sleep 2
Shot 'hc-8-refused'
"input unchanged: $((Get-Content "$logs\A.log" -Raw).StartsWith('#Fields'))"
"files: $((Get-ChildItem $out).Name -join ', ')"
$text = $root.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | % { $_.Current.Name } | ? { $_ }
"names: " + ($text -join ' | ')
"no secret: $(-not ($text -match 'SECRET'))"
Keys '{ESC}'
Keys '%{F4}'
"exited: $($p.WaitForExit(8000)) code $($p.ExitCode)"
"left in data: $((Get-ChildItem $data -Recurse -ErrorAction Ignore).FullName -join ', ')"

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type 'using System.Runtime.InteropServices; public static class Seq { [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber(); }'
$bmp = [Drawing.Bitmap]::new(40, 30); [Drawing.Graphics]::FromImage($bmp).Clear([Drawing.Color]::Teal)
$d = [Windows.Forms.DataObject]::new()
$d.SetImage($bmp)
$d.SetText('<b>rich</b>', 'Html'); $d.SetText('plain')
$f = [Collections.Specialized.StringCollection]::new(); [void]$f.Add("$env:windir\win.ini"); $d.SetFileDropList($f)
[Windows.Forms.Clipboard]::SetDataObject($d, $true)
function State {
  $o = [Windows.Forms.Clipboard]::GetDataObject(); $i = [Windows.Forms.Clipboard]::GetImage()
  "seq=$([Seq]::GetClipboardSequenceNumber()) image=$($i.Width)x$($i.Height)/$($i.GetPixel(5,5)) files=$([Windows.Forms.Clipboard]::GetFileDropList() -join ';') text=$([Windows.Forms.Clipboard]::GetText()) html=$([Windows.Forms.Clipboard]::GetText('Html').Length) formats=$($o.GetFormats($false) -join ',')"
}
$a = State; "before : $a"
dotnet test tests/Clio.Desktop.Tests -c Release --no-build --nologo --filter 'FullyQualifiedName~E3_sensitive'
$ok = $LASTEXITCODE -eq 0
$b = State; "success: $b"
$t = 'tests/Clio.Desktop.Tests/DetailWindowTests.cs'
$src = Get-Content $t -Raw
$new = $src.Replace('            AssertNotCopied(before);', "            AssertNotCopied(before);`n            Assert.Fail(`"probe: fail midway`");")
if ($new -eq $src) { throw 'patch' }
Set-Content $t $new -NoNewline
dotnet test tests/Clio.Desktop.Tests -c Release --nologo --filter 'FullyQualifiedName~E3_sensitive'
$failed = $LASTEXITCODE -ne 0
git checkout $t
$c = State; "midway : $c"
"preserved: success=$($a -eq $b) midway=$($a -eq $c) ; passed=$ok failedAsPlanned=$failed"
if (!($ok -and $failed -and $a -eq $b -and $a -eq $c)) { exit 1 }

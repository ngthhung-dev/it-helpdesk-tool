# Mo WPS that, sua va Ctrl+S khi con / da doi ten koperationdocstrategy.dll: thu vien co duoc nap khong, luu co duoc khong.
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory shots -Force | Out-Null
$p = Start-Process winget -ArgumentList 'install','--id','Kingsoft.WPSOffice','-e','--silent','--accept-package-agreements','--accept-source-agreements','--disable-interactivity' -PassThru -NoNewWindow -RedirectStandardOutput "$env:TEMP\w.txt"
if (-not $p.WaitForExit(600000)) { taskkill /T /F /PID $p.Id | Out-Null; 'winget qua 10 phut' }
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type 'using System; using System.Runtime.InteropServices; public static class U { [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int n); }'
function Shot($n) { $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $m = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($m); $g.CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $m.Save("$PWD\shots\$n.png"); $g.Dispose(); $m.Dispose() }
$ad = (Get-ChildItem "$env:LOCALAPPDATA\Kingsoft\WPS Office" -Recurse -Directory -Filter addons | Select-Object -First 1).FullName
$dll = "$ad\koperationdocstrategy\koperationdocstrategy.dll"
$exe = "$(Split-Path $ad)\wps.exe"
function Try-Save($tag) {
  "== $tag"
  $f = "$env:TEMP\$tag.rtf"; Set-Content $f '{\rtf1 Xin chao\par}' -Encoding ascii
  $h0 = (Get-FileHash $f).Hash
  Start-Process $exe -ArgumentList "`"$f`""
  Start-Sleep 20
  $w = Get-Process wps -ErrorAction SilentlyContinue | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1
  "cua so: $($w.Id) '$($w.MainWindowTitle)'"
  if ($w) { [U]::ShowWindow($w.MainWindowHandle, 3) | Out-Null; [U]::SetForegroundWindow($w.MainWindowHandle) | Out-Null }
  Start-Sleep 1; Shot "$tag-1"
  [Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1
  foreach ($i in 1..3) { [Windows.Forms.SendKeys]::SendWait("dong $i "); Start-Sleep 1; [Windows.Forms.SendKeys]::SendWait('^s'); Start-Sleep 5 }
  Shot "$tag-2"
  "file da doi sau khi luu: $((Get-FileHash $f).Hash -ne $h0), kich thuoc $((Get-Item $f).Length)"
  $mods = Get-Process wps -ErrorAction SilentlyContinue | ForEach-Object { try { $_.Modules.ModuleName } catch { } } | Where-Object { $_ -match 'koperation' } | Select-Object -Unique
  "module koperation*: $($mods -join ', ')"
  "wps con song: $(@(Get-Process wps -ErrorAction SilentlyContinue).Count)"
  Get-Process | Where-Object { $_.Path -like '*Kingsoft*' } | Stop-Process -Force -ErrorAction SilentlyContinue
  Start-Sleep 3
}
Try-Save 'truoc'
Rename-Item $dll "$dll.ithd-off"
Try-Save 'sau'
"dll co tu quay lai: $(Test-Path $dll)"
Get-WinEvent -FilterHashtable @{LogName='Application'; ProviderName='Application Error'} -MaxEvents 5 -ErrorAction SilentlyContinue | ForEach-Object { ($_.Message -split "`n")[0] }

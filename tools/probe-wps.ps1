# Doc thanh phan koperationdocstrategy\ksavepopup cua WPS (hop "Saved successfully ... WPS Pro+").
$ErrorActionPreference = 'Continue'
$p = Start-Process winget -ArgumentList 'install','--id','Kingsoft.WPSOffice','-e','--silent','--accept-package-agreements','--accept-source-agreements','--disable-interactivity' -PassThru -NoNewWindow -RedirectStandardOutput "$env:TEMP\w.txt"
if (-not $p.WaitForExit(600000)) { taskkill /T /F /PID $p.Id | Out-Null; 'winget qua 10 phut' }
$ad = (Get-ChildItem "$env:LOCALAPPDATA\Kingsoft\WPS Office" -Recurse -Directory -Filter addons | Select-Object -First 1).FullName
$o6 = Split-Path $ad
foreach ($n in 'koperationdocstrategy','koperationstrategy') {
  "== $n"
  $d = Join-Path $ad $n
  Get-ChildItem $d -Recurse -File | Where-Object { $_.FullName -notmatch '\.(png|svg|gif|webp|woff2?)$' } | Select-Object -First 90 | ForEach-Object { "$($_.FullName.Substring($d.Length)) $($_.Length)" }
}
$pop = "$ad\koperationdocstrategy\mui\default\html\ksavepopup"
"== index"; Get-ChildItem $pop -Recurse -Filter *.html | ForEach-Object { $_.FullName; (Get-Content $_.FullName -Raw) }
"== app.js"
$js = Get-Content "$pop\js\app.js" -Raw
for ($i = 0; $i -lt $js.Length; $i += 700) { $js.Substring($i, [Math]::Min(700, $js.Length - $i)) }
"== chuoi dll"
$dll = Get-ChildItem "$ad\koperationdocstrategy" -Filter *.dll | Select-Object -First 1
$b = [IO.File]::ReadAllBytes($dll.FullName)
$t = [Text.Encoding]::ASCII.GetString($b) + "`n" + [Text.Encoding]::Unicode.GetString($b) + "`n" + [Text.Encoding]::Unicode.GetString($b, 1, $b.Length - 2)
[regex]::Matches($t, '[\x20-\x7e]{5,200}') | ForEach-Object Value | Where-Object { $_ -match 'popup|savep|strategy|registry|Software|html|enable|disable|switch|interval|config|http|limit|frequen' } | Select-Object -Unique -First 260
"== ai nap dll nay"
Get-ChildItem $o6 -Recurse -Include *.dll,*.exe,*.cfg,*.xml,*.json,*.ini,*.kuip | Where-Object Length -lt 200MB | ForEach-Object {
  $x = [IO.File]::ReadAllBytes($_.FullName); $s = [ReadOnlySpan[byte]]
  $a = [Text.Encoding]::Latin1.GetString($x)
  if ($a.Contains('koperationdocstrategy') -or $a.Contains("k`0o`0p`0e`0r`0a`0t`0i`0o`0n`0d`0o`0c`0s`0t`0r`0a`0t`0e`0g`0y")) { $_.FullName.Substring($o6.Length) }
}

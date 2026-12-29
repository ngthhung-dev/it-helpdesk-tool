# Tim thanh phan WPS hien hop "Saved successfully / Unlock 350+ ... WPS Pro+" khi luu file.
$ErrorActionPreference = 'Continue'
winget source update 2>&1 | Out-Null
$sw = [Diagnostics.Stopwatch]::StartNew()
$p = Start-Process winget -ArgumentList 'install','--id','Kingsoft.WPSOffice','-e','--silent','--accept-package-agreements','--accept-source-agreements','--disable-interactivity' -PassThru -NoNewWindow -RedirectStandardOutput "$env:TEMP\w.txt"
if (-not $p.WaitForExit(600000)) { taskkill /T /F /PID $p.Id | Out-Null; "winget qua 10 phut" }
"winget ma $($p.ExitCode) sau $([int]$sw.Elapsed.TotalSeconds)s"
$roots = "$env:LOCALAPPDATA\Kingsoft\WPS Office", "${env:ProgramFiles(x86)}\Kingsoft\WPS Office", "$env:ProgramFiles\Kingsoft\WPS Office", "$env:ProgramFiles\WPS Office", "${env:ProgramFiles(x86)}\WPS Office" | Where-Object { Test-Path $_ }
"roots: $($roots -join ' | ')"
if (-not $roots) { Get-Content "$env:TEMP\w.txt" -Tail 15; return }
$files = Get-ChildItem $roots -Recurse -File
"so file $($files.Count)"
"== addons"
$add = Get-ChildItem $roots -Recurse -Directory -Filter addons | Select-Object -First 1
"$($add.FullName)"
(Get-ChildItem $add.FullName -Directory).Name -join ', '
"== chuoi trong file"
Add-Type @"
using System; using System.IO; using System.Text; using System.Collections.Generic;
public static class S { 
  public static string Find(string f, string[] pats) {
    byte[] b; try { b = File.ReadAllBytes(f); } catch { return null; }
    var span = new ReadOnlySpan<byte>(b); var r = new List<string>();
    foreach (var p in pats) { int i = span.IndexOf(Encoding.ASCII.GetBytes(p)); string k = "a"; if (i < 0) { i = span.IndexOf(Encoding.Unicode.GetBytes(p)); k = "u"; }
      if (i < 0) { i = span.IndexOf(Encoding.BigEndianUnicode.GetBytes(p)); k = "be"; }
      if (i >= 0) r.Add(p + "@" + k + i); }
    return r.Count == 0 ? null : string.Join("; ", r);
  } }
"@
$pats = 'Saved successfully','powerful features','work smarter','view your rights','350+','savesuccess','save_success','SaveSuccess','savetip','saveguide','WPS Pro+'
foreach ($f in $files | Where-Object { $_.Length -lt 300MB }) {
  $m = [S]::Find($f.FullName, $pats)
  if ($m) { "$($f.FullName.Substring($roots[0].Length)) [$($f.Length)] $m" }
}
"== file cau hinh"
$files | Where-Object { $_.Name -match '\.(ini|cfg|json|xml)$' -and $_.FullName -match 'cfgs|promo|pay|vip|guide|popup|tips' } | Select-Object -First 60 | ForEach-Object { "$($_.FullName.Substring($roots[0].Length)) $($_.Length)" }
foreach ($n in 'oem.ini','setup.cfg','product.dat') { $files | Where-Object Name -eq $n | Select-Object -First 1 | ForEach-Object { "--- $($_.FullName)"; Get-Content $_.FullName -TotalCount 60 } }
"== registry"
reg query "HKCU\Software\Kingsoft\Office\6.0" /s 2>$null | Select-Object -First 120

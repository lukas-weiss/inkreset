# SPDX-License-Identifier: EUPL-1.2
# SPDX-FileCopyrightText: 2026 Lukas Weiß
# Startet InkReset, rendert nur dessen Fenster per PrintWindow (kein Bildschirmfoto) und schliesst es wieder.
# Aufruf: powershell -File screenshot.ps1 -Exe InkReset.exe -Out bild.png -Arguments "--theme dark --autoconnect" -Wait 9
param([string]$Exe, [string]$Out, [string]$Arguments = "", [int]$Wait = 5, [int]$Width = 0, [int]$Height = 0)
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public class W {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int hh, bool repaint);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
  public struct RECT { public int L, T, R, B; } }
"@
$p = if ($Arguments) { Start-Process $Exe -ArgumentList $Arguments -PassThru } else { Start-Process $Exe -PassThru }
Start-Sleep -Seconds 2
$p.Refresh()
$h = $p.MainWindowHandle
[W]::ShowWindow($h, 9) | Out-Null   # SW_RESTORE, falls maximiert
if ($Width -gt 0) { [W]::MoveWindow($h, 40, 40, $Width, $Height, $true) | Out-Null }
Start-Sleep -Seconds $Wait
$p.Refresh()
if ($p.HasExited) { "EXITED " + $p.ExitCode; exit 1 }
$r = New-Object W+RECT
[W]::GetWindowRect($h, [ref]$r) | Out-Null
$bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
[W]::PrintWindow($h, $hdc, 2) | Out-Null
$g.ReleaseHdc($hdc)
$bmp.Save($Out)
$p.CloseMainWindow() | Out-Null
Start-Sleep -Milliseconds 800
if (!$p.HasExited) { $p.Kill() }
"OK"

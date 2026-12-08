# 实验:Win32 原生方式放置 CF_DIB + PNG,验证 GetImage 可读
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System;
using System.Runtime.InteropServices;
public class RawClip {
    [DllImport("user32.dll")] public static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32.dll")] public static extern bool EmptyClipboard();
    [DllImport("user32.dll")] public static extern IntPtr SetClipboardData(uint fmt, IntPtr mem);
    [DllImport("user32.dll")] public static extern bool CloseClipboard();
    [DllImport("user32.dll")] public static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll")] public static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll")] public static extern IntPtr GlobalLock(IntPtr mem);
    [DllImport("kernel32.dll")] public static extern bool GlobalUnlock(IntPtr mem);
    [DllImport("kernel32.dll")] public static extern IntPtr GlobalFree(IntPtr mem);

    public static bool Set(byte[] dib, byte[] png) {
        IntPtr hd = IntPtr.Zero, hp = IntPtr.Zero;
        try {
            hd = GlobalAlloc(2, (UIntPtr)dib.Length);
            IntPtr p = GlobalLock(hd);
            Marshal.Copy(dib, 0, p, dib.Length);
            GlobalUnlock(hd);

            hp = GlobalAlloc(2, (UIntPtr)png.Length);
            p = GlobalLock(hp);
            Marshal.Copy(png, 0, p, png.Length);
            GlobalUnlock(hp);

            if (!OpenClipboard(IntPtr.Zero)) return false;
            try {
                if (!EmptyClipboard()) return false;
                if (SetClipboardData(8, hd) == IntPtr.Zero) return false;
                hd = IntPtr.Zero;
                uint f = RegisterClipboardFormat("PNG");
                if (f != 0 && SetClipboardData(f, hp) != IntPtr.Zero) hp = IntPtr.Zero;
                return true;
            } finally { CloseClipboard(); }
        } finally {
            if (hd != IntPtr.Zero) GlobalFree(hd);
            if (hp != IntPtr.Zero) GlobalFree(hp);
        }
    }
}
"@

$bmp = New-Object System.Drawing.Bitmap 320, 240
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.Clear([System.Drawing.Color]::Tomato)
$g.FillEllipse([System.Drawing.Brushes]::White, 40, 40, 120, 80)
$g.Dispose()

$ms = New-Object System.IO.MemoryStream
$bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
$png = $ms.ToArray()

$ms = New-Object System.IO.MemoryStream
$bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Bmp)
$all = $ms.ToArray()
$dib = New-Object byte[] ($all.Length - 14)
[Array]::Copy($all, 14, $dib, 0, $dib.Length)
$bmp.Dispose()

$ok = [RawClip]::Set($dib, $png)
Write-Host "RawClip.Set: $ok"

$img = [System.Windows.Forms.Clipboard]::GetImage()
if ($null -eq $img) {
    Write-Host 'GetImage: FAILED (null)'
} else {
    Write-Host "GetImage: $($img.Width)x$($img.Height)"
    $img.Dispose()
}
$formats = [System.Windows.Forms.Clipboard]::GetDataObject().GetFormats()
Write-Host "formats: $($formats -join ', ')"
$p = [System.Windows.Forms.Clipboard]::GetData('PNG')
if ($p -is [byte[]]) { Write-Host "PNG: $($p.Length) bytes" } else { Write-Host "PNG: $($p.GetType().Name)" }

# 验证截图后剪贴板格式(按 Claude Code 在 Windows 上的读取路径 GetImage 检查)
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public class ClipTest {
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

    public static IntPtr[] FindWindows(uint pid) {
        List<IntPtr> list = new List<IntPtr>();
        EnumWindows(delegate(IntPtr h, IntPtr l) {
            uint wp;
            GetWindowThreadProcessId(h, out wp);
            if (wp == pid) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }

    public static int FireHotkey(IntPtr[] hwnds) {
        int n = 0;
        foreach (IntPtr h in hwnds) {
            if (PostMessage(h, 0x0312, (IntPtr)1, IntPtr.Zero)) n++;
        }
        return n;
    }
}
"@
[ClipTest]::SetProcessDPIAware() | Out-Null

$p = Get-Process AltAShot -ErrorAction Stop | Select-Object -First 1
$hwnds = [ClipTest]::FindWindows([uint32]$p.Id)
Write-Host "windows: $($hwnds.Count)"
[ClipTest]::FireHotkey($hwnds) | Out-Null
Start-Sleep -Milliseconds 1200

# 拖拽 200,200 -> 600,400
[ClipTest]::SetCursorPos(200, 200) | Out-Null
Start-Sleep -Milliseconds 150
[ClipTest]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 120
for ($i = 1; $i -le 10; $i++) {
    [ClipTest]::SetCursorPos(200 + ($i * 40), 200 + ($i * 20)) | Out-Null
    Start-Sleep -Milliseconds 25
}
[ClipTest]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 1500

# 按 Claude Code 的方式检查
$img = [System.Windows.Forms.Clipboard]::GetImage()
if ($null -eq $img) {
    Write-Host 'GetImage: FAILED (null)'
} else {
    Write-Host "GetImage: $($img.Width)x$($img.Height)"
    $img.Dispose()
}

$formats = [System.Windows.Forms.Clipboard]::GetDataObject().GetFormats()
Write-Host "formats: $($formats -join ', ')"

$png = [System.Windows.Forms.Clipboard]::GetData('PNG')
if ($png -is [byte[]]) {
    Write-Host "PNG format: $($png.Length) bytes"
} else {
    Write-Host "PNG format: $($png.GetType().Name)"
}

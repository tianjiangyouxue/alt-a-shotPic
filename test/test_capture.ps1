# 端到端测试 v2:用 C# 辅助做窗口枚举与消息发送
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public class CaptureTest {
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

    public static int PostHotkeyAll(IntPtr[] hwnds) {
        int n = 0;
        foreach (IntPtr h in hwnds) {
            if (PostMessage(h, 0x0312, (IntPtr)1, IntPtr.Zero)) n++;
        }
        return n;
    }
}
"@
[CaptureTest]::SetProcessDPIAware() | Out-Null

$exe = 'E:\project\AltAShot\AltAShot.exe'
$saveDir = Join-Path ([Environment]::GetFolderPath('MyPictures')) 'AltAShot'
$testDir = 'E:\project\AltAShot\test'

# 自动保存开启,便于验证
$k = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Software\AltAShot')
$k.SetValue('AutoSave', 1, 'DWord')
$k.Close()

foreach ($proc in [System.Diagnostics.Process]::GetProcessesByName('AltAShot')) {
    try { $proc.Kill(); $proc.WaitForExit(3000) | Out-Null } catch {}
}
Start-Sleep -Milliseconds 600

$before = @(Get-ChildItem $saveDir -Filter *.png -ErrorAction SilentlyContinue).Count

$p = Start-Process $exe -PassThru
Start-Sleep -Seconds 2
$p.Refresh()
Write-Host "pid=$($p.Id) alive=$(-not $p.HasExited)"

$hwnds = [CaptureTest]::FindWindows([uint32]$p.Id)
Write-Host "top-level windows: $($hwnds.Count)"

$posted = [CaptureTest]::PostHotkeyAll($hwnds)
Write-Host "WM_HOTKEY posted to: $posted window(s)"
Start-Sleep -Milliseconds 1200

# 调试截图:检查覆盖层是否出现
$vs = [System.Windows.Forms.SystemInformation]::VirtualScreen
$dbg = New-Object System.Drawing.Bitmap([int]$vs.Width, [int]$vs.Height)
$g = [System.Drawing.Graphics]::FromImage($dbg)
$g.CopyFromScreen($vs.Left, $vs.Top, 0, 0, $vs.Size)
$g.Dispose()
$dbg.Save((Join-Path $testDir 'debug_overlay.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$dbg.Dispose()
Write-Host 'debug_overlay.png saved'

# 模拟拖拽 300,200 -> 708,452
[CaptureTest]::SetCursorPos(300, 200) | Out-Null
Start-Sleep -Milliseconds 150
[CaptureTest]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 120
for ($i = 1; $i -le 12; $i++) {
    [CaptureTest]::SetCursorPos(300 + ($i * 34), 200 + ($i * 21)) | Out-Null
    Start-Sleep -Milliseconds 25
}
[CaptureTest]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
Start-Sleep -Milliseconds 1500

$after = @(Get-ChildItem $saveDir -Filter *.png -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending)
Write-Host "png count: before=$before after=$($after.Count)"
if ($after.Count -gt $before) {
    Write-Host "NEW FILE: $($after[0].FullName)  size=$($after[0].Length)"
} else {
    Write-Host 'NO NEW FILE'
}

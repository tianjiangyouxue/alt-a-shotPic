# 验证自定义快捷键:默认 Alt+A -> 配置 Ctrl+Alt+S -> 恢复默认
$ErrorActionPreference = 'Stop'

Add-Type @"
using System;
using System.Runtime.InteropServices;
public class HkTest {
    [DllImport("user32.dll", SetLastError=true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
    public static bool Free(uint mods, uint vk, int id) {
        bool ok = RegisterHotKey(IntPtr.Zero, id, mods, vk);
        if (ok) UnregisterHotKey(IntPtr.Zero, id);
        return ok;
    }
}
"@

$exe = 'E:\project\AltAShot\AltAShot.exe'
$reg = [Microsoft.Win32.Registry]::CurrentUser

function Restart-App {
    Get-Process AltAShot -ErrorAction SilentlyContinue | ForEach-Object {
        try { $_.Kill(); $_.WaitForExit(3000) | Out-Null } catch {}
    }
    Start-Sleep -Milliseconds 700
    Start-Process $exe | Out-Null
    Start-Sleep -Seconds 2
}

function Check {
    param($label, $mods, $vk, $expectFree)
    $free = [HkTest]::Free([uint32]$mods, [uint32]$vk, 900)
    $mark = if ($free -eq $expectFree) { 'PASS' } else { 'FAIL' }
    Write-Host ("{0}: free={1} expect={2}  {3}" -f $label, $free, $expectFree, $mark)
}

Write-Host '== 1) default Alt+A =='
Restart-App
Check 'Alt+A'      1 0x41 $false
Check 'Ctrl+Alt+S' 3 0x53 $true

Write-Host '== 2) configured Ctrl+Alt+S =='
$k = $reg.CreateSubKey('Software\AltAShot')
$k.SetValue('HotkeyMods', 3, 'DWord')
$k.SetValue('HotkeyVk', 0x53, 'DWord')
$k.Close()
Restart-App
Check 'Alt+A'      1 0x41 $true
Check 'Ctrl+Alt+S' 3 0x53 $false

Write-Host '== 3) restored default =='
$k = $reg.OpenSubKey('Software\AltAShot', $true)
$k.DeleteValue('HotkeyMods', $false)
$k.DeleteValue('HotkeyVk', $false)
$k.Close()
Restart-App
Check 'Alt+A'      1 0x41 $false
Check 'Ctrl+Alt+S' 3 0x53 $true

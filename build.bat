@echo off
rem 重新编译 AltAShot(需要系统自带 .NET Framework 4.x)
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo [ERROR] csc.exe not found
    exit /b 1
)

"%CSC%" -nologo -codepage:65001 -target:winexe -optimize+ ^
    -out:AltAShot.exe -win32icon:AltAShot.ico ^
    -r:System.Drawing.dll -r:System.Windows.Forms.dll ^
    Program.cs

if errorlevel 1 (
    echo [FAILED] build error
    exit /b 1
)
echo [OK] AltAShot.exe built

@echo off
setlocal
cd /d "%~dp0" || exit /b 1
if not exist out mkdir out
set "fw=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%fw%\csc.exe" set "fw=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
set refs=/nologo /r:System.IO.Compression.dll /optimize+ /nowarn:0649 /platform:anycpu /lib:"%fw%\WPF" /r:WindowsBase.dll /r:PresentationFramework.dll /r:PresentationCore.dll /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Drawing.dll /resource:Window.xaml,Window.xaml /resource:Menu.xaml,Menu.xaml /win32manifest:Meter.manifest /win32icon:Meter.ico
"%fw%\csc.exe" %refs% /target:exe /main:Checks /out:out\Checks.exe Meter.cs Updater.cs Account.cs Checks.cs || exit /b 1
out\Checks.exe || exit /b 1
"%fw%\csc.exe" %refs% /target:winexe /out:out\MatrixTokenMeter.exe Meter.cs Updater.cs Account.cs || exit /b 1
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $hash=(Get-FileHash -Algorithm SHA256 .\out\MatrixTokenMeter.exe).Hash.ToLowerInvariant(); [IO.File]::WriteAllText((Join-Path (Get-Location).Path 'out\SHA256SUMS.txt'),$hash+'  MatrixTokenMeter.exe'+[Environment]::NewLine,[Text.Encoding]::ASCII); Write-Output $hash" || exit /b 1
echo Built out\MatrixTokenMeter.exe

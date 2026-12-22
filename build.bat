@echo off
setlocal

set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%CSC%" (
  echo [ERROR] .NET Framework 4.x compiler csc.exe not found.
  exit /b 1
)

if not exist "%~dp0dist" mkdir "%~dp0dist"

echo Building CitrixSyncClipboard.exe ...
"%CSC%" /nologo /utf8output /codepage:65001 /target:winexe /platform:anycpu /optimize+ ^
  /out:"%~dp0dist\CitrixSyncClipboard.exe" ^
  /r:System.dll ^
  /r:System.Drawing.dll ^
  /r:System.Windows.Forms.dll ^
  "%~dp0src\SyncProtocol.cs" ^
  "%~dp0src\SyncEngine.cs" ^
  "%~dp0src\MainForm.cs" ^
  "%~dp0src\Program.cs"

if errorlevel 1 (
  echo [ERROR] Build failed.
  exit /b 1
)

echo [OK] Built: %~dp0dist\CitrixSyncClipboard.exe
for %%I in ("%~dp0dist\CitrixSyncClipboard.exe") do echo Size: %%~zI bytes

powershell -NoProfile -Command "$name = [string]([char]0x4F7F)+[char]0x7528+[char]0x6307+[char]0x5357+'.txt'; $src = Join-Path '%~dp0' $name; $dst = Join-Path '%~dp0dist' $name; if (Test-Path $src) { $txt = [System.IO.File]::ReadAllText($src, [System.Text.Encoding]::UTF8); [System.IO.File]::WriteAllText($dst, $txt.Replace(\"`r`n\", \"`n\").Replace(\"`n\", \"`r`n\"), (New-Object System.Text.UTF8Encoding($true))); Write-Output ('[OK] Copied: ' + $dst) }"
exit /b 0

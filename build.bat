@echo off
setlocal

set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%CSC%" (
  echo [ERROR] .NET Framework 4.x compiler csc.exe not found.
  exit /b 1
)

if not exist "%~dp0dist" mkdir "%~dp0dist"

set "APP_VER="
for /f "tokens=6 delims=; " %%V in ('findstr /c:"CurrentVersion =" "%~dp0src\UpdateChecker.cs"') do set "APP_VER=%%~V"
if "%APP_VER%"=="" (
  echo [ERROR] Failed to read CurrentVersion from src\UpdateChecker.cs.
  exit /b 1
)

set "EXE_OUT=%~dp0dist\citrix-clipboard-push-v%APP_VER%.exe"
set "GUIDE_SRC=%~dp0citrix-clipboard-push-guide.txt"
set "GUIDE_DST=%~dp0dist\citrix-clipboard-push-guide.txt"
set "GUIDE_TMP=%~dp0dist\_usage_guide.tmp"

powershell -NoProfile -Command "$src = '%GUIDE_SRC%'; $dst = '%GUIDE_DST%'; $tmp = '%GUIDE_TMP%'; if (Test-Path $src) { $txt = [System.IO.File]::ReadAllText($src, [System.Text.Encoding]::UTF8); $norm = $txt.Replace(\"`r`n\", \"`n\").Replace(\"`n\", \"`r`n\"); [System.IO.File]::WriteAllText($dst, $norm, (New-Object System.Text.UTF8Encoding($true))); [System.IO.File]::WriteAllText($tmp, $norm, (New-Object System.Text.UTF8Encoding($false))); Write-Output ('[OK] Prepared guide: ' + $dst) } else { [System.IO.File]::WriteAllText($tmp, '', (New-Object System.Text.UTF8Encoding($false))) }"

echo Building citrix-clipboard-push-v%APP_VER%.exe ...
"%CSC%" /nologo /utf8output /codepage:65001 /target:winexe /platform:anycpu /optimize+ ^
  /out:"%EXE_OUT%" ^
  /win32icon:"%~dp0src\app.ico" ^
  /resource:"%GUIDE_TMP%",CitrixSyncClipboard.UsageGuide.txt ^
  /r:System.dll ^
  /r:System.Drawing.dll ^
  /r:System.Windows.Forms.dll ^
  "%~dp0src\SyncProtocol.cs" ^
  "%~dp0src\UpdateChecker.cs" ^
  "%~dp0src\SyncEngine.cs" ^
  "%~dp0src\AboutDialog.cs" ^
  "%~dp0src\AutoStartGuideDialog.cs" ^
  "%~dp0src\MainForm.cs" ^
  "%~dp0src\Program.cs"

set "BUILD_ERR=%ERRORLEVEL%"
if exist "%GUIDE_TMP%" del /q "%GUIDE_TMP%"

if not "%BUILD_ERR%"=="0" (
  echo [ERROR] Build failed.
  exit /b 1
)

echo [OK] Built: %EXE_OUT%
for %%I in ("%EXE_OUT%") do echo Size: %%~zI bytes
exit /b 0

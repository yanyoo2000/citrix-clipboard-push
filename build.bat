@echo off
setlocal

set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%CSC%" (
  echo [ERROR] .NET Framework 4.x compiler csc.exe not found.
  exit /b 1
)

if not exist "%~dp0dist" mkdir "%~dp0dist"

set "GUIDE_TMP=%~dp0dist\_usage_guide.tmp"
set "OUT_TMP=%~dp0dist\_build_out.exe"
powershell -NoProfile -Command "$name = [string]([char]0x4F7F)+[char]0x7528+[char]0x6307+[char]0x5357+'.txt'; $src = Join-Path '%~dp0' $name; $dst = Join-Path '%~dp0dist' $name; $tmp = '%GUIDE_TMP%'; if (Test-Path $src) { $txt = [System.IO.File]::ReadAllText($src, [System.Text.Encoding]::UTF8); $norm = $txt.Replace(\"`r`n\", \"`n\").Replace(\"`n\", \"`r`n\"); [System.IO.File]::WriteAllText($dst, $norm, (New-Object System.Text.UTF8Encoding($true))); [System.IO.File]::WriteAllText($tmp, $norm, (New-Object System.Text.UTF8Encoding($false))); Write-Output ('[OK] Prepared guide: ' + $dst) } else { [System.IO.File]::WriteAllText($tmp, '', (New-Object System.Text.UTF8Encoding($false))) }"

echo Building executable ...
"%CSC%" /nologo /utf8output /codepage:65001 /target:winexe /platform:anycpu /optimize+ ^
  /out:"%OUT_TMP%" ^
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
  if exist "%OUT_TMP%" del /q "%OUT_TMP%"
  echo [ERROR] Build failed.
  exit /b 1
)

powershell -NoProfile -Command "$exeName = [string]([char]0x526A)+[char]0x8D34+[char]0x677F+[char]0x4F20+[char]0x5165+[char]0x4E91+[char]0x684C+[char]0x9762+'.exe'; $dst = Join-Path '%~dp0dist' $exeName; try { [System.IO.File]::Copy('%OUT_TMP%', $dst, $true); Remove-Item '%OUT_TMP%' -Force -ErrorAction SilentlyContinue; $old = Join-Path '%~dp0dist' 'CitrixSyncClipboard.exe'; if (Test-Path $old) { Remove-Item $old -Force -ErrorAction SilentlyContinue }; $len = (Get-Item $dst).Length; Write-Output ('[OK] Built: ' + $dst); Write-Output ('Size: ' + $len + ' bytes') } catch { Remove-Item '%OUT_TMP%' -Force -ErrorAction SilentlyContinue; Write-Error ('Failed to write output exe: ' + $_.Exception.Message); exit 1 }"
if errorlevel 1 (
  echo [ERROR] Build failed.
  exit /b 1
)

exit /b 0

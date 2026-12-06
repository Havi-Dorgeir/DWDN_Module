@echo off
setlocal EnableDelayedExpansion
title DWDN - Unblock Module DLLs

set "MOD_DIR=%~dp0"
echo ========================================
echo  DWDN Module - Unblock DLL Files
echo ========================================
echo Target directory: !MOD_DIR!
echo.

powershell.exe -NoProfile -ExecutionPolicy Bypass -Command ^
  "$root = $env:MOD_DIR;" ^
  "$files = @(Get-ChildItem -LiteralPath $root -Filter '*.dll' -Recurse -File -ErrorAction SilentlyContinue);" ^
  "if ($files.Count -eq 0) { Write-Host 'No DLL files found.' -ForegroundColor Yellow; exit 0 };" ^
  "$unblocked = 0; $alreadyOk = 0; $failed = 0;" ^
  "foreach ($f in $files) {" ^
  "  $rel = if ($f.FullName.StartsWith($root, [System.StringComparison]::OrdinalIgnoreCase)) { $f.FullName.Substring($root.Length) } else { $f.FullName };" ^
  "  $zone = Get-Item -LiteralPath $f.FullName -Stream 'Zone.Identifier' -ErrorAction SilentlyContinue;" ^
  "  if ($null -ne $zone) {" ^
  "    try {" ^
  "      Unblock-File -LiteralPath $f.FullName -ErrorAction Stop;" ^
  "      Write-Host ('[UNBLOCKED] ' + $rel) -ForegroundColor Green;" ^
  "      $unblocked++;" ^
  "    } catch {" ^
  "      Write-Host ('[FAILED]    ' + $rel + ' - ' + $_.Exception.Message) -ForegroundColor Red;" ^
  "      $failed++;" ^
  "    }" ^
  "  } else {" ^
  "    $alreadyOk++;" ^
  "  }" ^
  "};" ^
  "Write-Host '';" ^
  "Write-Host ('Done. Total: {0} | Unblocked: {1} | Already unblocked: {2} | Failed: {3}' -f $files.Count, $unblocked, $alreadyOk, $failed) -ForegroundColor Cyan;" ^
  "if ($failed -gt 0) { Write-Host 'Some files could not be unblocked. Close the game and try running this script as Administrator.' -ForegroundColor Yellow; exit 1 }"

set "EXIT_CODE=%ERRORLEVEL%"
echo.
if not "%EXIT_CODE%"=="0" (
  echo Finished with errors ^(exit code %EXIT_CODE%^).
)
pause
exit /b %EXIT_CODE%

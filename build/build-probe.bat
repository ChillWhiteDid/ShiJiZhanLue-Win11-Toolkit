@echo off
rem ============================================================
rem  build-probe.bat - build shim\probe\probe.exe (MinGW i686)
rem  Keep this file PURE ASCII (cmd parses GBK trail bytes).
rem  TMP/TEMP redirected into out\tmp (default %TEMP% not writable).
rem  gcc lookup: TGS_GCC -> PATH -> ..\..\tools\mingw\mingw32\bin
rem ============================================================
setlocal
set "ROOT=%~dp0.."
set "GCC="
if defined TGS_GCC set "GCC=%TGS_GCC%"
if not defined GCC (
  for %%I in (gcc.exe) do if not "%%~$PATH:I"=="" set "GCC=%%~$PATH:I"
)
if not defined GCC if exist "%ROOT%\..\..\tools\mingw\mingw32\bin\gcc.exe" set "GCC=%ROOT%\..\..\tools\mingw\mingw32\bin\gcc.exe"
set "TMP=%ROOT%\out\tmp"
set "TEMP=%TMP%"
if not exist "%TMP%" mkdir "%TMP%"

if not defined GCC (
  echo [FAIL] MinGW-w64 i686 gcc not found.
  echo        Put gcc.exe on PATH or set TGS_GCC to its full path.
  exit /b 2
)

echo [1/2] compiling shim\probe\probe.c ...
"%GCC%" -O2 -Wall -o "%ROOT%\shim\probe\probe.exe" "%ROOT%\shim\probe\probe.c" -lddraw -lole32 -luser32 -lgdi32
if errorlevel 1 (
  echo [FAIL] compile error
  exit /b 1
)

echo [2/2] done: %ROOT%\shim\probe\probe.exe
exit /b 0

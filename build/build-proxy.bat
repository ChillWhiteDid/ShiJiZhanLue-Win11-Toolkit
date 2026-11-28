@echo off
rem ============================================================
rem  build-proxy.bat - build bin\ddraw.dll (app-local DDRAW proxy)
rem  Keep this file PURE ASCII (cmd parses GBK trail bytes).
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

echo [1/2] compiling shim\proxy\ddraw-proxy.c ...
"%GCC%" -O2 -Wall -shared -static-libgcc -o "%ROOT%\bin\ddraw.dll" "%ROOT%\shim\proxy\ddraw-proxy.c" -Wl,--kill-at -lgdi32 -luser32
if errorlevel 1 (
  echo [FAIL] compile error
  exit /b 1
)

echo [2/2] done: %ROOT%\bin\ddraw.dll
exit /b 0

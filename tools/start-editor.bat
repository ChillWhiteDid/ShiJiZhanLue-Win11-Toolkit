@echo off
chcp 936 >nul
setlocal
for %%I in ("%~dp0..") do set "ROOT=%%~fI\"
cd /d "%ROOT%"
set "APP=%ROOT%editor\src\TgsEdit.App\bin\Release\net48\TgsEdit.exe"

if not exist "%APP%" (
    echo [启动] 尚未构建，正在运行 build\build-editor.bat ...
    call "%ROOT%build\build-editor.bat"
    if errorlevel 1 (
        echo.
        echo [错误] 构建失败，请查看上面的输出。
        pause
        exit /b 1
    )
)

if not exist "%APP%" (
    echo [错误] 找不到编辑器：%APP%
    pause
    exit /b 1
)

set "ARGS=%*"
if not "%~1"=="" (
    if exist "%~1\" set "ARGS=--game "%~1""
)

start "" "%APP%" %ARGS%
endlocal
exit /b 0

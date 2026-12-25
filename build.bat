@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
set "ROOT=%CD%"
set "PROJECT=%ROOT%\MyEnv\MyEnv.csproj"

echo ========================================
echo   MyEnv 单文件发布
echo ========================================
echo.

if not exist "%PROJECT%" (
    echo [错误] 没有找到 MyEnv\MyEnv.csproj，请确认源码位于仓库根目录的 MyEnv 目录中。
    goto :fail
)

REM 版本号只在 MyEnv.csproj 的 <Version> 中维护，这里读取它并拼进最终 exe 文件名。
set "VERSION="
for /f "tokens=2 delims=<> " %%V in ('findstr /r /c:"<Version>[^<]*</Version>" "%PROJECT%"') do (
    if not defined VERSION set "VERSION=%%V"
)
if not defined VERSION (
    echo [错误] 没有从 MyEnv\MyEnv.csproj 读取到版本号 ^(<Version^>^)。
    goto :fail
)
set "EXE_NAME=MyEnv-%VERSION%.exe"
REM WinUI 单文件发布后会把资源索引解压到 %TEMP%\.net\<exe 文件名>\，运行时按 exe 文件名查找同名 .pri。
REM exe 改名后必须让 PRI 也同名，否则 MainWindow XAML 解析失败，所以发布时把 PRI 命名为 MyEnv-<版本号>.pri。
set "PRI_NAME=MyEnv-%VERSION%.pri"

echo       版本：%VERSION%
echo       产物：build\%EXE_NAME%
echo.

REM 只检测构建环境并给出提示，不自动安装任何工具。
where dotnet >nul 2>nul
if errorlevel 1 (
    echo [错误] 未找到 dotnet 命令，无法构建。
    echo 请先安装 .NET 10 SDK：https://dotnet.microsoft.com/download/dotnet/10.0
    goto :fail
)

set "SDK_FOUND="
for /f "tokens=1 delims=." %%V in ('dotnet --list-sdks 2^>nul') do (
    if %%V GEQ 10 set "SDK_FOUND=1"
)
if not defined SDK_FOUND (
    echo [错误] 未检测到 .NET 10 SDK。当前已安装的 SDK：
    dotnet --list-sdks
    echo.
    echo 请安装 .NET 10 SDK：https://dotnet.microsoft.com/download/dotnet/10.0
    goto :fail
)

if exist "%ROOT%\build\%EXE_NAME%" (
    tasklist /fi "imagename eq %EXE_NAME%" 2>nul | findstr /i /c:"%EXE_NAME%" >nul
    if not errorlevel 1 (
        echo [错误] 检测到 %EXE_NAME% 正在运行，请先退出应用再构建。
        goto :fail
    )
)

echo [1/3] 正在发布为自包含单文件 exe...
echo       项目：%PROJECT%
echo.
REM 清掉上次构建残留的旧 PRI，避免旧资源索引被一起打进单文件包。
for /r "%ROOT%\MyEnv\bin\x64\Release" %%F in (*.pri) do del /q "%%F" >nul 2>nul
if exist "%ROOT%\build\publish" rmdir /s /q "%ROOT%\build\publish"
dotnet publish "%PROJECT%" -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:ProjectPriFileName=%PRI_NAME% -o "%ROOT%\build\publish"
if errorlevel 1 goto :fail

echo.
echo [2/3] 把生成的可执行文件复制到 build 目录...
copy /y "%ROOT%\build\publish\MyEnv.exe" "%ROOT%\build\%EXE_NAME%" >nul
if errorlevel 1 goto :fail

echo.
echo [3/3] 清理中间发布目录...
rmdir /s /q "%ROOT%\build\publish"

echo.
echo 发布完成：%ROOT%\build\%EXE_NAME%
echo 该 exe 已包含 .NET 运行时和 Windows App SDK，可直接分发给其他用户。
echo.
pause
exit /b 0

:fail
echo.
echo 发布失败，请查看上方错误信息。
echo.
pause
exit /b 1

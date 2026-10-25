@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
set "ROOT=%CD%"

echo ========================================
echo   MyEnv 编译产物清理
echo ========================================
echo.

echo 正在删除 MyEnv\bin ...
if exist "%ROOT%\MyEnv\bin" rmdir /s /q "%ROOT%\MyEnv\bin"

echo 正在删除 MyEnv\obj ...
if exist "%ROOT%\MyEnv\obj" rmdir /s /q "%ROOT%\MyEnv\obj"

echo 正在删除 build\publish 与 build\MyEnv.exe ...
if exist "%ROOT%\build\publish" rmdir /s /q "%ROOT%\build\publish"
if exist "%ROOT%\build\MyEnv.exe" del /f /q "%ROOT%\build\MyEnv.exe"

if exist "%ROOT%\build\MyEnvHome" (
    echo.
    echo 已保留 build\MyEnvHome（运行时数据：服务、语言、配置与缓存）。
)

echo.
echo 清理完成。
echo.
pause
exit /b 0

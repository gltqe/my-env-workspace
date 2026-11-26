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

echo 正在删除 build ...
if exist "%ROOT%\build" rmdir /s /q "%ROOT%\build"
if exist "%ROOT%\build" echo 警告：build 未能完全删除，可能有程序正在占用其中的文件。

echo.
echo 清理完成。
echo.
pause
exit /b 0

@echo off
chcp 65001 >nul
title 打包 MyWorkTodos
cd /d "%~dp0"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0pack.ps1"
if errorlevel 1 (
    echo.
    echo ============ 打包失败，请查看上方错误信息 ============
) else (
    echo.
    echo ============ 打包成功 ============
)
echo.
pause

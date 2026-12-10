@echo off
REM Desinstala o servico MCP-Agent
REM Execute como Administrador

echo ============================================
echo   Desinstalando Servico MCP-Agent
echo ============================================
echo.

net session >nul 2>&1
if %errorLevel% neq 0 (
    echo [ERRO] Execute como Administrador!
    pause
    exit /b 1
)

set SERVICE_NAME=RNV-MCP-Agent

echo Parando servico %SERVICE_NAME%...
sc stop "%SERVICE_NAME%" 2>nul

echo Removendo servico...
sc delete "%SERVICE_NAME%"

if %errorLevel% equ 0 (
    echo.
    echo Servico removido com sucesso!
) else (
    echo.
    echo [AVISO] Servico nao encontrado ou ja removido.
)

echo.
pause

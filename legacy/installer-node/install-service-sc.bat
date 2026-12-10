@echo off
REM Instala o MCP-Agent como servico Windows usando sc.exe
REM Execute como Administrador

echo ============================================
echo   Instalando MCP-Agent como Servico Windows
echo ============================================
echo.

REM Verifica se esta rodando como admin
net session >nul 2>&1
if %errorLevel% neq 0 (
    echo [ERRO] Execute este script como Administrador!
    echo.
    echo Clique direito no script e selecione "Executar como administrador"
    pause
    exit /b 1
)

REM Define o caminho do Node.js
for /f "tokens=*" %%i in ('where node') do set NODE_PATH=%%i
if "%NODE_PATH%"=="" (
    echo [ERRO] Node.js nao encontrado!
    echo Instale o Node.js: https://nodejs.org/
    pause
    exit /b 1
)

echo Node.js encontrado: %NODE_PATH%
echo.

REM Define o caminho do script
set SCRIPT_PATH=%~dp0dist\index.js
if not exist "%SCRIPT_PATH%" (
    echo [ERRO] Script nao encontrado: %SCRIPT_PATH%
    pause
    exit /b 1
)

echo Script: %SCRIPT_PATH%
echo.

REM Cria o servico
set SERVICE_NAME=RNV-MCP-Agent
set DISPLAY_NAME=RNV MCP-Agent - Reforma Tributaria
set DESCRIPTION=MCP-Agent para conexao com SAP B1 (Reforma Tributaria)

echo Criando servico %SERVICE_NAME%...
sc create "%SERVICE_NAME%" binPath= "\"%NODE_PATH%\" \"%SCRIPT_PATH%\"" start= auto DisplayName= "%DISPLAY_NAME%"

if %errorLevel% neq 0 (
    echo.
    echo [ERRO] Falha ao criar servico!
    pause
    exit /b 1
)

REM Define a descricao
sc description "%SERVICE_NAME%" "%DESCRIPTION%"

REM Inicia o servico
echo.
echo Iniciando servico...
sc start "%SERVICE_NAME%"

if %errorLevel% neq 0 (
    echo.
    echo [AVISO] Servico criado mas nao iniciou automaticamente.
    echo Verifique os logs em: %~dp0logs
    echo.
    echo Para iniciar manualmente:
    echo   net start %SERVICE_NAME%
) else (
    echo.
    echo ============================================
    echo   Servico instalado e iniciado com sucesso!
    echo ============================================
)

echo.
echo Nome do servico: %SERVICE_NAME%
echo Display name: %DISPLAY_NAME%
echo.
echo Comandos utiles:
echo   sc query %SERVICE_NAME%     (ver status)
echo   sc stop %SERVICE_NAME%      (parar)
echo   sc start %SERVICE_NAME%     (iniciar)
echo   sc delete %SERVICE_NAME%    (remover)
echo.
echo Ou use services.msc para gerenciar visualmente.
echo.

pause

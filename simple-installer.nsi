; MCP-Agent Simple Installer
; Minimal NSIS script

Name "MCP-Agent"
OutFile "mcp-agent-setup.exe"
InstallDir "$PROGRAMFILES\RNV\MCP-Agent"
RequestExecutionLevel admin

Section "Install"
  SetOutPath "$INSTDIR"
  File /r "mcp-agent-dist\*.*"
  
  ; Create .env
  FileOpen $0 "$INSTDIR\.env" w
  FileWrite $0 "BRAIN_URL=http://hqdrc49m9ee85psebn5wpdjw.212.28.181.231.sslip.io$\r$\n"
  FileWrite $0 "BRAIN_TOKEN=c7ffeb028f3971c8b6ce0172895e7a74962c60935486dd3b5f9b9157e92d4663$\r$\n"
  FileWrite $0 "TENANT_ID=casa-do-produtor$\r$\n"
  FileWrite $0 "DB_TYPE=hana$\r$\n"
  FileWrite $0 "HANA_HOST=10.127.92.103$\r$\n"
  FileWrite $0 "HANA_PORT=30015$\r$\n"
  FileWrite $0 "HANA_USER=SYSTEM$\r$\n"
  FileWrite $0 "HANA_PASSWORD=produtor@B12024#$\r$\n"
  FileWrite $0 "HANA_SCHEMA=02CDPRODUTOR$\r$\n"
  FileClose $0
  
  ; Install dependencies
  nsExec::ExecToLog 'cmd /c "cd /d "$INSTDIR" && npm install --production"'
  
  ; Create uninstaller
  WriteUninstaller "$INSTDIR\uninstall.exe"
  
  ; Registry
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\MCP-Agent" "DisplayName" "MCP-Agent"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\MCP-Agent" "UninstallString" '"$INSTDIR\uninstall.exe"'
SectionEnd

Section "Uninstall"
  RMDir /r "$INSTDIR"
  DeleteRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\MCP-Agent"
SectionEnd

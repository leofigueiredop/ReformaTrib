# legacy/

Código e artefatos que **não rodam mais**. Nada aqui é referenciado pelo build do brain (`Dockerfile` na raiz copia só `packages/brain-dotnet/`) nem pelo instalador atual (`dist/agent-dotnet-installer.nsi` → `dist/agent-pub/`).

| Pasta | O que é |
|---|---|
| `node/` | O stack TypeScript/Node antigo (brain Socket.IO + agente + shared SQL, `package.json`, workspaces, `Dockerfile.node-legacy`, `agent.env.example`). **Contém os mesmos 9 bugs de nome de coluna que foram corrigidos só no port .NET** — ver a memória/commit `c1293b5`. Não usar. |
| `installer-node/` | Instalador NSIS da época do agente Node (`simple-installer.nsi`, `_svc`/uninstall .bat, `mcp-agent-setup.exe`). Substituído por `dist/rnv-mcp-agent-setup.exe`. |
| `auditoria/` | Scripts one-off de medição na HANA e as saídas `.json`/`.txt`/`.err` que sustentam `auditoria-sugestao-2027.md`. Preservados como evidência; não são re-executáveis sem `legacy/node/`. |

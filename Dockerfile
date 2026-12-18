FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY packages/brain-dotnet/Rnv.McpBrain.csproj ./packages/brain-dotnet/
RUN dotnet restore ./packages/brain-dotnet/Rnv.McpBrain.csproj
COPY packages/brain-dotnet/ ./packages/brain-dotnet/
# Rnv.McpBrain.csproj compila ../agent-dotnet/DiApi/TaxCodeBatch.cs (parser compartilhado brain/agent);
# sem este COPY o publish falha com CS2001.
COPY packages/agent-dotnet/DiApi/TaxCodeBatch.cs ./packages/agent-dotnet/DiApi/TaxCodeBatch.cs
RUN dotnet publish ./packages/brain-dotnet/Rnv.McpBrain.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
COPY --from=build /app ./
# Port 3010 matches the existing Coolify service mapping (was the Node brain's port) so the
# in-place swap needs no port/domain reconfiguration in Coolify.
ENV ASPNETCORE_URLS=http://0.0.0.0:3010
EXPOSE 3010
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 CMD curl -fsS http://localhost:3010/api/status || exit 1
ENTRYPOINT ["dotnet", "Rnv.McpBrain.dll"]

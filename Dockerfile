# Build from the repository root: docker compose build api web workers
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

COPY ChatCraft.slnx Directory.Build.props Directory.Packages.props NuGet.config ./
COPY src/ChatCraft.Application/ChatCraft.Application.csproj src/ChatCraft.Application/
COPY src/ChatCraft.Domain/ChatCraft.Domain.csproj src/ChatCraft.Domain/
COPY src/ChatCraft.Infrastructure/ChatCraft.Infrastructure.csproj src/ChatCraft.Infrastructure/
COPY src/ChatCraft.Repository/ChatCraft.Repository.csproj src/ChatCraft.Repository/
COPY src/ChatCraft.Service/ChatCraft.Service.csproj src/ChatCraft.Service/
COPY src/ChatCraft.Web/ChatCraft.Web.csproj src/ChatCraft.Web/
COPY src/ChatCraft.Contracts/ChatCraft.Contracts.csproj src/ChatCraft.Contracts/
COPY src/ChatCraft.Workers/ChatCraft.Workers.csproj src/ChatCraft.Workers/
ARG PROJECT
RUN dotnet restore src/ChatCraft.${PROJECT}/ChatCraft.${PROJECT}.csproj

COPY src/ src/
RUN dotnet publish src/ChatCraft.${PROJECT}/ChatCraft.${PROJECT}.csproj \
    --configuration Release --no-restore --output /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS runtime
USER root
RUN apt-get update \
    && apt-get install --no-install-recommends --yes curl \
    && rm -rf /var/lib/apt/lists/* \
    && groupadd --gid 10001 chatcraft \
    && useradd --uid 10001 --gid chatcraft --no-create-home --home-dir /nonexistent --shell /usr/sbin/nologin chatcraft \
    && install -d -m 0700 /var/chatcraft/keys \
    && chown -R chatcraft:chatcraft /var/chatcraft

WORKDIR /app
COPY --from=build --chown=chatcraft:chatcraft /out/ ./
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_EnableDiagnostics=0 \
    DataProtection__KeyPath=/var/chatcraft/keys
USER 10001:10001
FROM runtime AS workers
ENTRYPOINT ["dotnet", "ChatCraft.Workers.dll"]

FROM runtime AS web
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=3s --start-period=10s --retries=3 CMD curl -fsS http://127.0.0.1:8080/health/live || exit 1
ENTRYPOINT ["dotnet", "ChatCraft.Web.dll"]

FROM runtime AS api
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=3s --start-period=30s --retries=3 \
    CMD status=$(curl --silent --output /dev/null --write-out '%{http_code}' --max-time 2 http://127.0.0.1:8080/health/ready) && [ "$status" = "200" ]
ENTRYPOINT ["dotnet", "ChatCraft.Application.dll"]

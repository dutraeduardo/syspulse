# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY SysPulse.sln ./
COPY src/SysPulse.Domain/SysPulse.Domain.csproj src/SysPulse.Domain/
COPY src/SysPulse.Application/SysPulse.Application.csproj src/SysPulse.Application/
COPY src/SysPulse.Infrastructure/SysPulse.Infrastructure.csproj src/SysPulse.Infrastructure/
COPY src/SysPulse.Api/SysPulse.Api.csproj src/SysPulse.Api/
COPY tests/SysPulse.Tests/SysPulse.Tests.csproj tests/SysPulse.Tests/
RUN dotnet restore src/SysPulse.Api/SysPulse.Api.csproj

COPY src/ src/
RUN dotnet publish src/SysPulse.Api/SysPulse.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS runtime
RUN groupadd --system syspulse && useradd --system --gid syspulse --create-home syspulse \
    && mkdir -p /data && chown -R syspulse:syspulse /data
WORKDIR /app
COPY --from=build --chown=syspulse:syspulse /app/publish ./
ENV ASPNETCORE_URLS=http://0.0.0.0:5190 \
    SYSPULSE_DB_PATH=/data/syspulse.db \
    SYSPULSE_RETENTION_HOURS=24
VOLUME ["/data"]
EXPOSE 5190
USER syspulse
ENTRYPOINT ["dotnet", "SysPulse.Api.dll"]

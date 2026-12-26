# syntax=docker/dockerfile:1

# ---- Stage 1: build (SDK image; does not end up in the final image) ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Only the project files are copied first and the packages are restored. Even when the source code changes, this
# layer comes from the cache; "dotnet restore" runs again only when a .csproj or a package version changes.
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/TripWise.Domain/TripWise.Domain.csproj src/TripWise.Domain/
COPY src/TripWise.Application/TripWise.Application.csproj src/TripWise.Application/
COPY src/TripWise.Infrastructure/TripWise.Infrastructure.csproj src/TripWise.Infrastructure/
COPY src/TripWise.AI/TripWise.AI.csproj src/TripWise.AI/
COPY src/TripWise.Api/TripWise.Api.csproj src/TripWise.Api/
RUN dotnet restore src/TripWise.Api/TripWise.Api.csproj

COPY src/ src/
RUN dotnet publish src/TripWise.Api/TripWise.Api.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish \
    /p:UseAppHost=false

# ---- Stage 2: runtime (only the ASP.NET Core runtime and the published files) ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

# curl is installed only for the container health check (HEALTHCHECK).
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app/publish .
# RAG ingestion reads the policy documents from the working directory (docs/policies).
COPY docs/policies/ docs/policies/

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

# Run as the unprivileged user that ships with the image instead of root.
USER $APP_UID

HEALTHCHECK --interval=10s --timeout=5s --start-period=60s --retries=6 \
    CMD curl --fail --silent --show-error http://localhost:8080/health/ready || exit 1

ENTRYPOINT ["dotnet", "TripWise.Api.dll"]

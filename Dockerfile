# syntax=docker/dockerfile:1

# ---- 1. aşama: derleme (SDK imajı; son imaja girmez) ----
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Önce yalnızca proje dosyaları kopyalanır ve paketler indirilir. Kaynak kod değişse bile bu katman
# önbellekten gelir; "dotnet restore" yalnızca bir .csproj ya da paket sürümü değişince yeniden çalışır.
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

# ---- 2. aşama: çalışma zamanı (yalnızca ASP.NET Core çalışma zamanı ve yayımlanan dosyalar) ----
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

# curl yalnızca konteyner sağlık denetimi (HEALTHCHECK) için kurulur.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /app
COPY --from=build /app/publish .
# RAG içe aktarması politika belgelerini çalışma klasöründen (docs/policies) okur.
COPY docs/policies/ docs/policies/

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

# Kök yerine imajla gelen yetkisiz kullanıcıyla çalış.
USER $APP_UID

HEALTHCHECK --interval=10s --timeout=5s --start-period=60s --retries=6 \
    CMD curl --fail --silent --show-error http://localhost:8080/health/ready || exit 1

ENTRYPOINT ["dotnet", "TripWise.Api.dll"]

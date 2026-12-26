<#
  API'yi konteyner dışında, host üzerinde çalıştırır (hata ayıklama için).
  Bağımlılıklar (SQL Server, Redis, Mailpit) compose ile çalışıyor olmalı ve 5080 portu boş olmalıdır:

      docker compose up -d sqlserver redis mailpit
      docker compose stop api
      .\scripts\run-local.ps1

  Gizli değerler .env dosyasından okunur; hiçbir şey koda ya da appsettings'e yazılmaz.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$envFile = Join-Path $root '.env'

if (-not (Test-Path $envFile)) {
    throw ".env bulunamadi. Once .env.example dosyasini .env olarak kopyalayin."
}

# .env satirlarini (ANAHTAR=deger) bir sozluge oku; yorum ve bos satirlari atla.
$vars = @{}
foreach ($line in Get-Content $envFile) {
    if ($line -match '^\s*([A-Za-z_][A-Za-z0-9_]*)=(.*)$') {
        $vars[$Matches[1]] = $Matches[2].Trim()
    }
}

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__SqlServer = "Server=localhost,14333;Database=TripWise;User Id=sa;Password=$($vars['MSSQL_SA_PASSWORD']);TrustServerCertificate=True"
$env:ConnectionStrings__Redis = 'localhost:6380'
$env:Jwt__SigningKey = $vars['JWT_SIGNING_KEY']
$env:Seed__AdminPassword = $vars['SEED_ADMIN_PASSWORD']
$env:Seed__CompanyAdminPassword = $vars['SEED_COMPANY_ADMIN_PASSWORD']
$env:Seed__PassengerPassword = $vars['SEED_PASSENGER_PASSWORD']
$env:Smtp__Host = 'localhost'
$env:Smtp__Port = '1026'
$env:OLLAMA_BASE_URL = 'http://localhost:11434'

dotnet run --project (Join-Path $root 'src\TripWise.Api') --launch-profile http

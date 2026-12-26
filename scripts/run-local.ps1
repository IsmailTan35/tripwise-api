<#
  Runs the API outside the container, on the host (for debugging).
  The dependencies (SQL Server, Redis, Mailpit) must be running through compose and port 5080 must be free:

      docker compose up -d sqlserver redis mailpit
      docker compose stop api
      .\scripts\run-local.ps1

  Secrets are read from the .env file; nothing is written into the code or appsettings.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$envFile = Join-Path $root '.env'

if (-not (Test-Path $envFile)) {
    throw ".env not found. Copy .env.example to .env first."
}

# Read the .env lines (KEY=value) into a dictionary; skip comments and empty lines.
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

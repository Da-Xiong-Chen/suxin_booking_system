# Development: PostgreSQL in Docker, the site from source with the .NET SDK.
param([ValidateRange(1024, 65535)][int]$Port = 5198)

$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$previousConnection = $env:ConnectionStrings__Default
Push-Location -LiteralPath $projectRoot
try {
    docker compose up -d --wait db
    if ($LASTEXITCODE -ne 0) { throw 'PostgreSQL did not start. Is Docker Desktop running?' }
    if ([string]::IsNullOrWhiteSpace($env:ConnectionStrings__Default)) {
        $env:ConnectionStrings__Default = 'Host=127.0.0.1;Port=5433;Database=booking;Username=booking;Password=booking-local;Maximum Pool Size=30'
    }
    Write-Host ('Booking: http://127.0.0.1:' + $Port)
    Write-Host ('Admin:   http://127.0.0.1:' + $Port + '/admin.html')
    Write-Host 'First-run admin password: data/admin-access.txt'
    dotnet run --project CounselingBooking.csproj --no-launch-profile -- --urls ('http://127.0.0.1:' + $Port)
    if ($LASTEXITCODE -ne 0) { throw ('Application exited with code ' + $LASTEXITCODE) }
} finally {
    $env:ConnectionStrings__Default = $previousConnection
    Pop-Location
}

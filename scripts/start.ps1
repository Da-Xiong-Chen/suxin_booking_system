param(
    [ValidateRange(1024, 65535)][int]$Port = 5198,
    [switch]$Source
)

$ErrorActionPreference = 'Stop'
$taskProjectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$taskWorkspaceRoot = [IO.Path]::GetFullPath((Join-Path $taskProjectRoot '..\..'))
$taskExecutable = Join-Path $taskProjectRoot 'dist\win-x64\CounselingBooking.exe'
$taskLocalSdk = Join-Path $taskWorkspaceRoot '.tooling\dotnet\dotnet.exe'
$taskPreviousEnvironment = @{}
foreach ($taskVariable in @('COUNSELING_DATA_DIR','DOTNET_ROOT','NUGET_PACKAGES','DOTNET_CLI_HOME','DOTNET_CLI_TELEMETRY_OPTOUT','DOTNET_GENERATE_ASPNET_CERTIFICATE')) {
    $taskPreviousEnvironment[$taskVariable] = [Environment]::GetEnvironmentVariable($taskVariable, 'Process')
}
$taskPreviousLocation = Get-Location

try {
    Set-Location -LiteralPath $taskProjectRoot
    $env:COUNSELING_DATA_DIR = Join-Path $taskProjectRoot 'data'
    Write-Host ('Booking: http://127.0.0.1:' + $Port)
    Write-Host ('Admin:   http://127.0.0.1:' + $Port + '/admin.html')
    Write-Host 'First-run admin password: data/admin-access.txt'
    Write-Host 'Keep this terminal open. Press Ctrl+C to stop.'
    if ((Test-Path -LiteralPath $taskExecutable) -and -not $Source) {
        & $taskExecutable --urls ('http://127.0.0.1:' + $Port)
    } else {
        $taskDotnet = 'dotnet'
        if (Test-Path -LiteralPath $taskLocalSdk) {
            $taskDotnet = $taskLocalSdk
            $env:DOTNET_ROOT = Split-Path $taskLocalSdk
            $env:NUGET_PACKAGES = Join-Path $taskWorkspaceRoot '.tooling\nuget-packages'
        }
        $env:DOTNET_CLI_HOME = Join-Path $taskProjectRoot '.local\dotnet-cli'
        $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
        $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
        & $taskDotnet run --project (Join-Path $taskProjectRoot 'CounselingBooking.csproj') `
            --no-launch-profile -- --urls ('http://127.0.0.1:' + $Port)
    }
    if ($LASTEXITCODE -ne 0) { throw ('Application exited with code ' + $LASTEXITCODE) }
} finally {
    Set-Location -LiteralPath $taskPreviousLocation.Path
    foreach ($taskVariable in $taskPreviousEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($taskVariable, $taskPreviousEnvironment[$taskVariable], 'Process')
    }
}

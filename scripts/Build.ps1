param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    dotnet restore VolumeDeck.slnx --locked-mode --packages .nuget/packages
    if ($LASTEXITCODE -ne 0) { throw 'Package restore failed.' }

    dotnet build VolumeDeck.slnx -c $Configuration --no-restore
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

    dotnet run --project tests/VolumeDeck.Tests -c $Configuration --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Automated tests failed.' }
}
finally {
    Pop-Location
}

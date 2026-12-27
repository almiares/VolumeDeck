[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$stage = $null
Push-Location (Join-Path $PSScriptRoot '..')
try {
    $project = 'src/VolumeDeck.App/VolumeDeck.App.csproj'
    $packages = '.nuget/packages'
    $runtime = 'win-x64'
    $commonProperties = @(
        '-p:VolumeDeckStandalone=true'
        '-p:SelfContained=true'
        '-p:PublishSingleFile=true'
    )

    dotnet restore $project -r $runtime --locked-mode --packages $packages @commonProperties
    if ($LASTEXITCODE -ne 0) { throw 'Standalone package restore failed.' }

    $version = dotnet msbuild $project -nologo -getProperty:Version
    if ($LASTEXITCODE -ne 0 -or $version -notmatch '^\d+\.\d+\.\d+(?:[-+][\w.-]+)?$') {
        throw 'Could not read the application version.'
    }

    $name = "VolumeDeck-$version-$runtime"
    $artifacts = (New-Item -ItemType Directory -Path 'artifacts' -Force).FullName
    $stage = Join-Path $artifacts ('.publish-' + [Guid]::NewGuid().ToString('N'))
    $destination = Join-Path $artifacts $name
    dotnet publish $project -c Release -r $runtime --no-restore -o $stage @commonProperties `
        -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        -p:PublishTrimmed=false -p:DebugType=embedded
    if ($LASTEXITCODE -ne 0) { throw 'Standalone publish failed.' }

    $files = @(Get-ChildItem -LiteralPath $stage -Force)
    if ($files.Count -ne 1 -or $files[0].Name -ne 'VolumeDeck.App.exe' -or $files[0].PSIsContainer) {
        throw "The publish output at $stage must contain only VolumeDeck.App.exe."
    }

    $assets = Get-Content src/VolumeDeck.App/obj/project.assets.json -Raw | ConvertFrom-Json
    $framework = $assets.project.frameworks.PSObject.Properties.Value
    $runtimePackage = $framework.downloadDependencies | Where-Object name -eq 'Microsoft.NETCore.App.Runtime.win-x64'
    if ($runtimePackage.version -notmatch '^\[([^,]+), \1\]$') { throw 'Could not read the resolved .NET runtime version.' }
    $runtimeVersion = $Matches[1]
    $tensors = $assets.libraries.PSObject.Properties.Name | Where-Object { $_ -like 'System.Numerics.Tensors/*' }
    $tensorVersion = ($tensors -split '/')[1]

    $notices = Join-Path $stage 'licenses'
    New-Item -ItemType Directory -Path $notices | Out-Null
    Copy-Item -LiteralPath 'docs/licenses/NAudio.txt' -Destination $notices
    Copy-Item -LiteralPath "docs/licenses/WPF-$runtimeVersion.txt","docs/licenses/WinForms-$runtimeVersion.txt" -Destination $notices
    Copy-Item -LiteralPath "$packages/microsoft.netcore.app.runtime.win-x64/$runtimeVersion/LICENSE.TXT" -Destination (Join-Path $notices 'dotnet-runtime-LICENSE.txt')
    Copy-Item -LiteralPath "$packages/microsoft.netcore.app.runtime.win-x64/$runtimeVersion/THIRD-PARTY-NOTICES.TXT" -Destination (Join-Path $notices 'dotnet-runtime-NOTICES.txt')
    Copy-Item -LiteralPath "$packages/microsoft.windowsdesktop.app.runtime.win-x64/$runtimeVersion/LICENSE" -Destination (Join-Path $notices 'dotnet-desktop-LICENSE.txt')
    Copy-Item -LiteralPath "$packages/system.numerics.tensors/$tensorVersion/LICENSE.TXT" -Destination (Join-Path $notices 'System.Numerics.Tensors-LICENSE.txt')
    Copy-Item -LiteralPath "$packages/system.numerics.tensors/$tensorVersion/THIRD-PARTY-NOTICES.TXT" -Destination (Join-Path $notices 'System.Numerics.Tensors-NOTICES.txt')
    Copy-Item -LiteralPath LICENSE,'docs/THIRD-PARTY-NOTICES.md' -Destination $stage

    $executable = Join-Path $stage 'VolumeDeck.exe'
    Rename-Item -LiteralPath $files[0].FullName -NewName 'VolumeDeck.exe'
    $hash = (Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash.ToLowerInvariant()
    Set-Content -LiteralPath (Join-Path $stage 'SHA256SUMS.txt') -Value "$hash  VolumeDeck.exe" -Encoding ascii

    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Get-ChildItem -LiteralPath $stage | Copy-Item -Destination $destination -Recurse -Force
    $zip = "$destination.zip"
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -Force

    Write-Output (Join-Path $destination 'VolumeDeck.exe')
    Write-Output $zip
}
finally {
    if ($stage -and (Test-Path -LiteralPath $stage -PathType Container)) {
        $resolvedStage = Get-Item -LiteralPath $stage
        if ($resolvedStage.Parent.FullName -eq $artifacts -and $resolvedStage.Name -match '^\.publish-[0-9a-f]{32}$' -and
            -not ($resolvedStage.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $resolvedStage.FullName -Recurse -Force
        }
    }
    Pop-Location
}

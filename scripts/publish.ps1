<#
.SYNOPSIS
Publishes the layout that the installer and the portable ZIP ship.

.DESCRIPTION
Used by CI, the release workflow and local runs, so all three produce the same layout:

  Manager\TaskbarFolders.Manager.exe         single file
  Launcher\TaskbarFolders.Launcher.exe       small native activator, started by every tile
  Launcher\Host\TaskbarFolders.Launcher.exe  WPF launcher, published as a folder

The script fails if that layout is incomplete or the activator has grown too large.

.PARAMETER OutputDirectory
Target folder. Its Manager and Launcher subfolders are replaced.

.PARAMETER SkipManager
Publishes only the launcher. CI uses this to check the layout quickly.
#>
[CmdletBinding()]
param(
    [string] $OutputDirectory = (Join-Path $PSScriptRoot '..\publish'),
    [switch] $SkipManager
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# Process creation costs about 3.2 ms per MB of executable, on every click. As a 248 MB
# single file the launcher lost about 740 ms that way.
$maximumActivatorBytes = 5MB

$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$launcherDirectory = Join-Path $output 'Launcher'
$hostDirectory = Join-Path $launcherDirectory 'Host'
$managerDirectory = Join-Path $output 'Manager'

# The Native AOT linker step finds the C++ build tools through vswhere, which Visual Studio
# installs here without adding it to PATH.
$visualStudioInstaller = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
if (Test-Path (Join-Path $visualStudioInstaller 'vswhere.exe')) {
    $env:PATH = "$visualStudioInstaller;$env:PATH"
}

function Invoke-Publish {
    param([string] $Project, [string] $Destination, [string[]] $Options = @())

    $arguments = @(
        'publish', (Join-Path $root "src\$Project\$Project.csproj"),
        '--configuration', 'Release',
        '--runtime', 'win-x64',
        '--output', $Destination
    ) + $Options

    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Publishing $Project failed with exit code $LASTEXITCODE."
    }
}

foreach ($directory in @($launcherDirectory) + $(if ($SkipManager) { @() } else { @($managerDirectory) })) {
    if (Test-Path $directory) {
        Remove-Item $directory -Recurse -Force
    }
}

if (-not $SkipManager) {
    Invoke-Publish 'TaskbarFolders.Manager' $managerDirectory @(
        '--self-contained', 'true',
        '-p:PublishSingleFile=true',
        '-p:IncludeNativeLibrariesForSelfExtract=true')
}

Invoke-Publish 'TaskbarFolders.Launcher' $hostDirectory @('--self-contained', 'true')

# Published to a staging folder because only the executable ships, under another name.
$staging = Join-Path ([System.IO.Path]::GetTempPath()) "TaskbarFolders.Activator.$([guid]::NewGuid().ToString('N'))"
try {
    Invoke-Publish 'TaskbarFolders.Activator' $staging
    Copy-Item (Join-Path $staging 'TaskbarFolders.Activator.exe') `
        (Join-Path $launcherDirectory 'TaskbarFolders.Launcher.exe')
}
finally {
    if (Test-Path $staging) {
        Remove-Item $staging -Recurse -Force
    }
}

$activator = Join-Path $launcherDirectory 'TaskbarFolders.Launcher.exe'
$required = @(
    $activator,
    (Join-Path $hostDirectory 'TaskbarFolders.Launcher.exe'),
    (Join-Path $hostDirectory 'TaskbarFolders.Launcher.dll'),
    (Join-Path $hostDirectory 'coreclr.dll'))
foreach ($file in $required) {
    if (-not (Test-Path $file)) {
        throw "The published layout is incomplete: $file is missing."
    }
}

$activatorBytes = (Get-Item $activator).Length
if ($activatorBytes -gt $maximumActivatorBytes) {
    throw "The activator is $activatorBytes bytes; the limit is $maximumActivatorBytes. Every extra MB delays each click by about 3 ms."
}

Write-Host "Published to $output. Activator: $([math]::Round($activatorBytes / 1MB, 2)) MB."

# Build and install Starbase on the local Jellyfin server.
[CmdletBinding()]
param(
    [ValidatePattern('^[a-z]+\.[0-9]+(?:\.[0-9]+)*$')]
    [string]$ReleaseLabel = 'beta.0.1'
)

$ErrorActionPreference = 'Stop'
$serverRoot = 'C:\ProgramData\Jellyfin\Server'
$pluginRoot = Join-Path $serverRoot 'plugins'
$destination = Join-Path $pluginRoot 'Starbase'
$serverExe = 'C:\Program Files\Jellyfin\Server\jellyfin.exe'
$serverArgs = '--datadir "C:\ProgramData\Jellyfin\Server"'
$repository = Split-Path $PSScriptRoot -Parent
$archive = Join-Path $repository "artifacts\Starbase.Plugin-win-x64.$ReleaseLabel.zip"

function Assert-PlainDirectory([string]$Path) {
    $item = Get-Item -LiteralPath $Path -Force
    if ((Resolve-Path -LiteralPath $Path).ProviderPath -ne [IO.Path]::GetFullPath($Path) -or
        !$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Expected a directory without a junction or symbolic link: $Path"
    }
}

function Remove-DeploymentDirectory([string]$Path, [string]$ExpectedPath) {
    $resolved = (Resolve-Path -LiteralPath $Path).ProviderPath
    if ($resolved -ne $ExpectedPath) { throw "Unexpected cleanup path: $resolved" }
    Assert-PlainDirectory $resolved
    Remove-Item -LiteralPath $resolved -Recurse -Force
}

function Get-LocalServer {
    $servers = @(Get-CimInstance Win32_Process -Filter "Name='jellyfin.exe'")
    if (!$servers.Count) { return }
    if ($servers.Count -ne 1 -or $servers[0].ExecutablePath -ne $serverExe -or
        $servers[0].CommandLine -notmatch '(?i)\s--datadir\s+"?C:\\ProgramData\\Jellyfin\\Server"?(?:\s|$)') {
        throw "Cannot identify a single Jellyfin server using $serverRoot. Check the running server before deploying."
    }
    $servers[0]
}

function Start-LocalServer {
    if ($service) {
        Start-Service -InputObject $service
        $service.WaitForStatus('Running', [TimeSpan]::FromSeconds(60))
        return
    }
    $process = Start-Process -FilePath $serverExe -ArgumentList $serverArgs -WorkingDirectory (Split-Path $serverExe) -WindowStyle Hidden -PassThru
    try {
        if ($process.WaitForExit(3000)) { throw "Jellyfin exited during startup (exit code $($process.ExitCode))." }
    } finally { $process.Dispose() }
}

Assert-PlainDirectory $serverRoot
Assert-PlainDirectory $pluginRoot
if (Test-Path -LiteralPath $destination) { Assert-PlainDirectory $destination }

& (Join-Path $PSScriptRoot 'Package-Plugin.ps1') -Runtime win-x64 -ReleaseLabel $ReleaseLabel
if (!(Test-Path -LiteralPath $archive -PathType Leaf)) { throw "Package missing: $archive" }

# Extract on the installation volume before stopping playback. The directory move
# below installs the complete package without exposing a partly extracted plugin.
$work = Join-Path $serverRoot ('Starbase-deploy-' + [Guid]::NewGuid().ToString('N'))
$staged = Join-Path $work 'new'
$previous = Join-Path $work 'previous'
$service = Get-Service -Name 'JellyfinServer' -ErrorAction SilentlyContinue
$restartRequired = $false
$installed = $false
New-Item -ItemType Directory -Path $work | Out-Null
try {
    Expand-Archive -LiteralPath $archive -DestinationPath $staged
    if (!(Test-Path -LiteralPath (Join-Path $staged 'Starbase.Plugin.dll') -PathType Leaf)) {
        throw 'The extracted package is missing Starbase.Plugin.dll at its root.'
    }
    if ($service) {
        Stop-Service -InputObject $service
        $restartRequired = $true
        $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
    } else {
        if (!(Test-Path -LiteralPath $serverExe -PathType Leaf)) { throw "Server executable missing: $serverExe" }
        $server = Get-LocalServer
        if ($server) {
            # Preserve the tray-launched instance's arguments and leave the tray running.
            $serverArgs = $server.CommandLine -replace '^\s*(?:"[^"]+"|\S+)\s*', ''
            $process = Get-Process -Id $server.ProcessId
            try {
                if (!$process.CloseMainWindow() -or !$process.WaitForExit(30000)) {
                    Stop-Process -InputObject $process -Force
                }
                if (!$process.WaitForExit(30000)) { throw 'Jellyfin did not stop.' }
            } finally { $process.Dispose() }
        }
        $restartRequired = $true
    }
    if (Test-Path -LiteralPath $destination) {
        Assert-PlainDirectory $destination
        Move-Item -LiteralPath $destination -Destination $previous
    }
    Assert-PlainDirectory $staged
    Move-Item -LiteralPath $staged -Destination $destination
    $installed = $true
    Start-LocalServer
    $restartRequired = $false
} catch {
    $deployError = $_
    if ($restartRequired) {
        if ($installed) { Remove-DeploymentDirectory $destination (Join-Path $pluginRoot 'Starbase') }
        if (Test-Path -LiteralPath $previous) { Move-Item -LiteralPath $previous -Destination $destination }
        Start-LocalServer
    }
    throw $deployError
}
if (Test-Path -LiteralPath $previous) { Remove-DeploymentDirectory $previous (Join-Path $work 'previous') }
Remove-Item -LiteralPath $work
Write-Host "Installed $archive in $destination and started Jellyfin."

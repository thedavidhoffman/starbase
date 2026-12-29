# Exercise the actual install and rollback flow with an isolated server tree and a fake service.
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('starbase-deploy-check-' + [guid]::NewGuid().ToString('N'))
$original = Get-Content -LiteralPath (Join-Path $repo 'scripts/Deploy-WindowsPlugin.ps1') -Raw
function Get-Service { param($Name, $ErrorAction) return $fakeService }
function Stop-Service { param($InputObject) $calls.stops++ }
function Start-Service {
    param($InputObject)
    $calls.starts++
    if ($calls.starts -ne 1) { return }
    Set-Content (Join-Path $data 'starbase.db') 'new database'
    Set-Content (Join-Path $data 'starbase.db-shm') 'new sidecar'
    $stamp = [DateTimeOffset]::Now
    if ($scenario -eq 'stale-log') { $stamp = $stamp.AddDays(-1) }
    $line = '[{0:yyyy-MM-dd HH:mm:ss.fff zzz}] [INF] PluginManager: Loaded plugin: "Starbase" "0.1.0.0"' -f $stamp
    Set-Content (Join-Path $serverRoot 'log/log_fixture.log') $line
}
function Invoke-WebRequest {
    param($Uri, [switch]$UseBasicParsing, $TimeoutSec)
    if ($Uri -ne 'http://127.0.0.1:9999/jellyfin/health') { throw "Unexpected fixture health URL: $Uri" }
    @{ Content = if ($scenario -eq 'unhealthy') { 'Degraded' } else { 'Healthy' } }
}
try {
    foreach ($scenario in 'healthy','stale-log','unhealthy') {
        $case = Join-Path $fixture $scenario
        $fixtureServer = Join-Path $case 'server'
        $data = Join-Path $fixtureServer 'data/starbase'
        $plugin = Join-Path $fixtureServer 'plugins/Starbase'
        $scripts = Join-Path $case 'scripts'
        foreach ($dir in $data,$plugin,$scripts,(Join-Path $case 'artifacts'),(Join-Path $fixtureServer 'log'),(Join-Path $fixtureServer 'config')) {
            New-Item -ItemType Directory -Force -Path $dir | Out-Null
        }
        Set-Content (Join-Path $fixtureServer 'config/network.xml') '<NetworkConfiguration><BaseUrl>/jellyfin</BaseUrl><InternalHttpPort>9999</InternalHttpPort></NetworkConfiguration>'
        Set-Content (Join-Path $plugin 'Starbase.Plugin.dll') 'old plugin'
        Set-Content (Join-Path $data 'starbase.db') 'old database'
        Set-Content (Join-Path $data 'starbase.db-wal') 'old sidecar'
        Set-Content (Join-Path $scripts 'Package-Plugin.ps1') 'param($Runtime,$ReleaseLabel)'
        $dll = Join-Path $case 'Starbase.Plugin.dll'
        Set-Content $dll 'new plugin'
        Compress-Archive -LiteralPath $dll -DestinationPath (Join-Path $case 'artifacts/Starbase.Plugin-win-x64.beta.0.1.zip')
        $runner = Join-Path $scripts 'Deploy-WindowsPlugin.ps1'
        $original.Replace("'C:\ProgramData\Jellyfin\Server'", "'$($fixtureServer.Replace("'","''"))'").Replace('[int]$TimeoutSeconds = 120','[int]$TimeoutSeconds = 1') | Set-Content $runner
        $fakeService = New-Object PSObject
        $fakeService | Add-Member ScriptMethod WaitForStatus { param($status,$timeout) }
        $calls = @{ starts = 0; stops = 0 }
        $failed = $false
        try { & $runner -ResetStarbaseDatabase } catch {
            if ($_.Exception.Message -notlike 'Jellyfin did not confirm*') { throw }
            $failed = $true
        }
        if ($scenario -eq 'healthy') {
            if ($failed -or (Get-Content (Join-Path $plugin 'Starbase.Plugin.dll')) -ne 'new plugin' -or
                (Get-Content (Join-Path $data 'starbase.db')) -ne 'new database') { throw 'Healthy deployment failed.' }
        } elseif (!$failed -or $calls.stops -ne 2 -or $calls.starts -ne 2 -or
            (Get-Content (Join-Path $plugin 'Starbase.Plugin.dll')) -ne 'old plugin' -or
            (Get-Content (Join-Path $data 'starbase.db')) -ne 'old database' -or
            (Get-Content (Join-Path $data 'starbase.db-wal')) -ne 'old sidecar' -or
            (Test-Path (Join-Path $data 'starbase.db-shm'))) { throw "Incomplete rollback for $scenario." }
    }
    Write-Output 'PASS healthy deployment and reset rollback on stale plugin log or unhealthy server'
} finally {
    if ((Test-Path $fixture) -and (Resolve-Path -LiteralPath $fixture).ProviderPath -eq [IO.Path]::GetFullPath($fixture) -and
        (Split-Path $fixture -Parent) -eq [IO.Path]::GetTempPath().TrimEnd('\')) { Remove-Item -LiteralPath $fixture -Recurse -Force }
}

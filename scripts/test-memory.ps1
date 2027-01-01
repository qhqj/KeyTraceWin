#Requires -Version 7.2
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $stage = Join-Path $PWD ('artifacts\memory-' + [Guid]::NewGuid().ToString('N'))
    dotnet publish KeyTrace.Win -c Release -r win-x64 --self-contained true -p:KeyTraceProbe=true --artifacts-path "$stage\build" `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=false `
        -p:DebugType=None -p:DebugSymbols=false -o $stage
    if ($LASTEXITCODE) { throw 'Probe build failed' }
    $probe = Start-Process -FilePath (Join-Path $stage 'KeyTrace.exe') -ArgumentList '--memory-probe' -WindowStyle Hidden -Wait -PassThru
    $log = Get-Content -LiteralPath (Join-Path $stage 'probe.log')
    $log
    if ($probe.ExitCode -ne 0 -or !($log -match '^PASS') -or ($log -match '^FAIL')) {
        throw "Probe failed ($($probe.ExitCode))"
    }
} finally {
    Pop-Location
}

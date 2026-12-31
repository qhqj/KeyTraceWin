#Requires -Version 7.2
$ErrorActionPreference = 'Stop'
$folder = Join-Path $PSScriptRoot ('..\artifacts\update-test-' + [Guid]::NewGuid().ToString('N'))
$project = Join-Path $PSScriptRoot 'UpdateProbe\UpdateProbe.csproj'
foreach ($version in '7.1.0','7.2.0') {
    dotnet publish $project -c Release "-p:Version=$version" -p:DebugType=None -o (Join-Path $folder $version)
    if ($LASTEXITCODE) { throw 'Probe build failed' }
}
foreach ($mode in 'upgrade','rollback') {
    $homeDir = (New-Item -ItemType Directory -Path (Join-Path $folder "KeyTrace 更新 $mode")).FullName
    $candidate = (New-Item -ItemType Directory -Path (Join-Path $homeDir 'candidate')).FullName
    $exe = Join-Path $homeDir 'KeyTrace.exe'
    Copy-Item -LiteralPath (Join-Path $folder '7.1.0\KeyTrace.exe') -Destination $exe
    Copy-Item -LiteralPath (Join-Path $folder '7.2.0\KeyTrace.exe') -Destination $candidate
    Set-Content -LiteralPath (Join-Path $homeDir 'probe.marker') -Value 'only test files'
    if ($mode -eq 'rollback') {
        New-Item -ItemType File -Path (Join-Path $homeDir 'reject.marker') | Out-Null
        $result = 'recovered.marker'
        $expected = '7.1.0'
    } else {
        $result = 'restarted.marker'
        $expected = '7.2.0'
    }
    $run = Start-Process -FilePath $exe -ArgumentList '--begin' -WorkingDirectory $homeDir -WindowStyle Hidden -PassThru
    if (!$run.WaitForExit(30000) -or $run.ExitCode -ne 0) { throw "Failed handoff in $homeDir" }
    $marker = Join-Path $homeDir $result
    $limit = [DateTime]::UtcNow.AddSeconds(40)
    while (!(Test-Path -LiteralPath $marker) -and [DateTime]::UtcNow -lt $limit) { Start-Sleep -Milliseconds 200 }
    if ((Get-Content -LiteralPath $marker -Raw) -ne $expected -or
        (Get-Content -LiteralPath (Join-Path $homeDir 'saved.marker') -Raw) -ne '7.1.0' -or
        (Get-FileHash -LiteralPath $exe).Hash -ne (Get-FileHash -LiteralPath (Join-Path $folder "$expected\KeyTrace.exe")).Hash) {
        throw "Failed $mode in $homeDir"
    }
    if ($mode -eq 'upgrade' -and (Get-ChildItem -LiteralPath $homeDir -Directory -Filter '.KeyTrace-update-*')) {
        throw 'Staging folder not cleaned'
    }
    Write-Output "PASS $mode at original path, restarted version $expected"
}

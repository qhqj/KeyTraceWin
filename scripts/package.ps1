#Requires -Version 7.2
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $version = ([xml](Get-Content -Raw -LiteralPath Directory.Build.props)).Project.PropertyGroup.Version
    $base = "KeyTrace-$version-win-x64"
    $folder = Join-Path $PWD "dist\$base"
    $archive = Join-Path $PWD "dist\$base.zip"
    $stage = Join-Path $PWD ('artifacts\publish-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $stage,$folder | Out-Null

    dotnet run --project KeyTrace.Tests -c Release
    if ($LASTEXITCODE) { throw 'Checks failed' }

    $options = @('publish', 'KeyTrace.Win', '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
        '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
        # Keep runtime assemblies file-backed. The outer ZIP handles download compression.
        '-p:EnableCompressionInSingleFile=false', '-p:DebugType=None', '-p:DebugSymbols=false', '-o', $stage)
    dotnet @options
    if ($LASTEXITCODE) { throw 'Publish failed' }
    $output = @(Get-ChildItem -LiteralPath $stage -File -Recurse)
    if ($output.Length -ne 1 -or $output[0].Name -ne 'KeyTrace.exe') {
        $output | Select-Object FullName,Length
        throw 'Unexpected single file publish output'
    }
    $check = Start-Process -FilePath $output[0].FullName -ArgumentList '--check' -WindowStyle Hidden -Wait -PassThru
    if ($check.ExitCode -ne 0) { throw "Published app check failed ($($check.ExitCode))" }
    Write-Output 'Bundled resources, keyboard presets and SQLite OK'
    $assets = Get-Content -Raw -LiteralPath KeyTrace.Win\obj\project.assets.json | ConvertFrom-Json -AsHashtable
    function Find-RuntimeNotice([string]$package, [string]$name) {
        $entry = $assets.libraries.Keys | Where-Object { $_ -like "$package/*" } | Select-Object -First 1
        if (-not $entry) {
            $entry = ($assets.project.frameworks.Values.downloadDependencies | Where-Object name -eq $package |
                Select-Object -First 1).version
            if ($entry -match '\d+\.\d+\.\d+') { $entry = "$package/$($Matches[0])" }
        }
        foreach ($root in $assets.packageFolders.Keys) {
            $path = Join-Path $root "$entry/$name"
            if (Test-Path -LiteralPath $path) { return $path }
        }
        throw "Missing $name for $package"
    }
    $core = 'Microsoft.NETCore.App.Runtime.win-x64'
    $desktop = 'Microsoft.WindowsDesktop.App.Runtime.win-x64'
    $files = [ordered]@{
        'KeyTrace.exe' = $output[0].FullName
        'LICENSE' = 'LICENSE'
        'NOTICE.md' = 'NOTICE.md'
        'PRIVACY.md' = 'PRIVACY.md'
        'Start here.txt' = 'docs\START.txt'
        'Apache-2.0.txt' = 'licenses\Apache-2.0.txt'
        'DotNet-LICENSE.txt' = Find-RuntimeNotice $core 'LICENSE.TXT'
        'Desktop-LICENSE.txt' = Find-RuntimeNotice $desktop 'LICENSE'
        'DotNet-NOTICES.txt' = Find-RuntimeNotice $core 'THIRD-PARTY-NOTICES.TXT'
    }
    $include = foreach ($entry in $files.GetEnumerator()) {
        $target = Join-Path $folder $entry.Key
        Copy-Item -LiteralPath $entry.Value -Destination $target -Force
        $target
    }
    Compress-Archive -LiteralPath $include -DestinationPath $archive -CompressionLevel Optimal -Force
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        if ($zip.Entries.Count -ne $files.Count) { throw 'Unverified ZIP entries' }
        foreach ($entry in $zip.Entries) {
            if (-not $files.Contains($entry.FullName)) { throw "Unexpected entry $($entry.FullName)" }
            $inputStream = $entry.Open()
            try { $actual = (Get-FileHash -InputStream $inputStream -Algorithm SHA256).Hash }
            finally { $inputStream.Dispose() }
            $expected = (Get-FileHash -LiteralPath (Join-Path $folder $entry.FullName) -Algorithm SHA256).Hash
            if ($expected -ne $actual) { throw "Checksum mismatch for $($entry.FullName)" }
        }
    } finally { $zip.Dispose() }
    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $base.zip" | Set-Content -LiteralPath dist\SHA256SUMS -Encoding ascii
    Get-Content -LiteralPath dist\SHA256SUMS
} finally { Pop-Location }

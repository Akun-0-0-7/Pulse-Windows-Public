param([string]$Version = '0.1.10')
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '\A(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-preview\.(?:0|[1-9][0-9]*))?\z') { throw '版本号应为三个整数，可附加 -preview.N，例如 0.1.6-preview.6' }
$taskRoot = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$taskArtifacts = [IO.Path]::GetFullPath((Join-Path $taskRoot 'artifacts'))
$taskOutput = [IO.Path]::GetFullPath((Join-Path $taskArtifacts "Pulse-Windows-Public-$Version-win-x64"))
if (-not $taskOutput.StartsWith($taskArtifacts + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw '输出目录超出构建结果目录' }
if ((Test-Path -LiteralPath $taskArtifacts) -and ((Get-Item -LiteralPath $taskArtifacts -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw '构建结果根目录是目录链接，已停止' }
$taskDotnet = Join-Path $taskRoot '.tools\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $taskDotnet)) { $taskDotnet = (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if (Test-Path -LiteralPath $taskOutput) {
    if ((Get-Item -LiteralPath $taskOutput -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw '发布输出目录是目录链接，已停止' }
    Remove-Item -LiteralPath $taskOutput -Recurse -Force
}
New-Item -ItemType Directory -Path $taskOutput -Force | Out-Null
Push-Location $taskRoot
try {
    $taskPathMap = '-p:PathMap=' + $taskRoot + '=/_/Pulse-Windows'
    & $taskDotnet publish src\Pulse.Desktop -c Release -r win-x64 --self-contained true -o $taskOutput --nologo -p:DebugType=None -p:DebugSymbols=false "-p:Version=$Version" $taskPathMap
    if ($LASTEXITCODE -ne 0) { throw '桌面程序发布失败' }
    & $taskDotnet publish src\Pulse.Cli -c Release -r win-x64 --self-contained true -o $taskOutput --nologo -p:DebugType=None -p:DebugSymbols=false "-p:Version=$Version" $taskPathMap
    if ($LASTEXITCODE -ne 0) { throw '命令行程序发布失败' }
    foreach ($taskName in @('LICENSE','THIRD_PARTY_NOTICES.md','README.md','README.zh-CN.md','Docs')) { Copy-Item -LiteralPath (Join-Path $taskRoot $taskName) -Destination $taskOutput -Recurse -Force }
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'install.ps1') -Destination $taskOutput
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'uninstall.ps1') -Destination $taskOutput
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '安装到当前用户.cmd') -Destination $taskOutput
    $taskThirdParty = Join-Path $taskOutput 'Licenses'
    New-Item -ItemType Directory -Path $taskThirdParty -Force | Out-Null
    $taskWebView = Join-Path $env:USERPROFILE '.nuget\packages\microsoft.web.webview2\1.0.4258.31'
    Copy-Item -LiteralPath (Join-Path $taskWebView 'LICENSE.txt') -Destination (Join-Path $taskThirdParty 'WebView2-LICENSE.txt')
    Copy-Item -LiteralPath (Join-Path $taskWebView 'NOTICE.txt') -Destination (Join-Path $taskThirdParty 'WebView2-NOTICE.txt')
    Copy-Item -LiteralPath (Join-Path $taskRoot 'Licenses\ZstdSharp-MIT.txt') -Destination $taskThirdParty
    Copy-Item -LiteralPath (Join-Path $taskRoot 'Licenses\Lobe-Icons-MIT.txt') -Destination $taskThirdParty
    $taskAssets = Get-Content -LiteralPath (Join-Path $taskRoot 'src\Pulse.Desktop\obj\project.assets.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $taskRuntimeConfig = Get-Content -LiteralPath (Join-Path $taskOutput 'Pulse.runtimeconfig.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $taskFrameworks = @($taskRuntimeConfig.runtimeOptions.includedFrameworks)
    if ($taskFrameworks.Count -ne 2) { throw '未取得公开包实际使用的两个 .NET 运行组件' }
    foreach ($taskFramework in $taskFrameworks) {
        $taskPackId = ($taskFramework.name + '.Runtime.win-x64').ToLowerInvariant()
        $taskPackRelative = Join-Path $taskPackId $taskFramework.version
        $taskPackRoot = $taskAssets.packageFolders.PSObject.Properties.Name | ForEach-Object { Join-Path $_ $taskPackRelative } | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
        if (-not $taskPackRoot) { throw ('找不到实际运行组件：' + $taskFramework.name + ' ' + $taskFramework.version) }
        $taskLicense = Get-ChildItem -LiteralPath $taskPackRoot -File | Where-Object { $_.Name -in @('LICENSE','LICENSE.TXT') } | Select-Object -First 1
        if (-not $taskLicense) { throw ('运行组件缺少原始许可证：' + $taskFramework.name) }
        $taskLicensePrefix = $taskFramework.name + '-' + $taskFramework.version
        Copy-Item -LiteralPath $taskLicense.FullName -Destination (Join-Path $taskThirdParty ($taskLicensePrefix + '-LICENSE.txt'))
        $taskNotices = Get-ChildItem -LiteralPath $taskPackRoot -File | Where-Object { $_.Name -match '^THIRD[-_]?PARTY[-_]?NOTICES\.TXT$' } | Select-Object -First 1
        if ($taskNotices) { Copy-Item -LiteralPath $taskNotices.FullName -Destination (Join-Path $taskThirdParty ($taskLicensePrefix + '-THIRD-PARTY-NOTICES.txt')) }
    }
    $taskCommit = & git -C $taskRoot rev-parse --verify HEAD 2>$null
    if ($LASTEXITCODE -ne 0) { $taskCommit = $null }
    [ordered]@{version=$Version;edition='public';builtAt=[DateTimeOffset]::UtcNow.ToString('o');architecture='win-x64';sourceCommit=$taskCommit;sourceRepository='https://github.com/Akun-0-0-7/Pulse-Windows-Public';upstreamVersion='1.12.2';upstreamCommit='b035a7acf1aad9c1b6f9f895197ad1a5f58ea64e'} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskOutput 'build-info.json') -Encoding UTF8
    $taskZip = Join-Path $taskArtifacts "Pulse-Windows-Public-$Version-win-x64.zip"
    if ((Test-Path -LiteralPath $taskZip) -and ((Get-Item -LiteralPath $taskZip -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw '更新 ZIP 是文件链接，已停止' }
    $taskZipRoot = $taskOutput.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $taskZipPrefix = [IO.Path]::GetFileName($taskOutput) + '/'
    $taskZipFiles = New-Object 'System.Collections.Generic.List[string]'
    $taskZipDirectories = New-Object 'System.Collections.Generic.Queue[string]'
    $taskZipDirectories.Enqueue($taskOutput)
    while ($taskZipDirectories.Count) {
        $taskZipDirectory = $taskZipDirectories.Dequeue()
        foreach ($taskZipItem in Get-ChildItem -LiteralPath $taskZipDirectory -Force) {
            $taskZipFullName = [IO.Path]::GetFullPath($taskZipItem.FullName)
            if (-not $taskZipFullName.StartsWith($taskZipRoot, [StringComparison]::OrdinalIgnoreCase) -or ($taskZipItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw '发布目录包含链接或越界路径，已停止' }
            $taskZipRelative = $taskZipFullName.Substring($taskZipRoot.Length).Replace('\', '/')
            if ($taskZipPrefix.Length + $taskZipRelative.Length -gt 1024 -or $taskZipRelative -match '(^/|[<>:"|?*\x00-\x1f])') { throw '发布目录包含无效 ZIP 路径' }
            foreach ($taskZipPart in $taskZipRelative.Split('/')) {
                if ($taskZipPart -in @('', '.', '..') -or $taskZipPart.Length -gt 255 -or $taskZipPart.EndsWith('.') -or $taskZipPart.EndsWith(' ') -or $taskZipPart -match '\A(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|\z)') { throw '发布目录包含不安全的 Windows 文件名' }
            }
            if ($taskZipItem.PSIsContainer) { $taskZipDirectories.Enqueue($taskZipFullName) } else { $taskZipFiles.Add($taskZipFullName) }
        }
    }
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $taskZipStream = [IO.File]::Open($taskZip, [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $taskZipArchive = New-Object IO.Compression.ZipArchive($taskZipStream, [IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            foreach ($taskZipFile in $taskZipFiles | Sort-Object) {
                $taskZipEntry = $taskZipPrefix + $taskZipFile.Substring($taskZipRoot.Length).Replace('\', '/')
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($taskZipArchive, $taskZipFile, $taskZipEntry, [IO.Compression.CompressionLevel]::Optimal)
            }
        } finally { $taskZipArchive.Dispose() }
    } finally { $taskZipStream.Dispose() }
    Get-FileHash -LiteralPath $taskZip -Algorithm SHA256 | ForEach-Object { "$($_.Hash)  $([IO.Path]::GetFileName($_.Path))" } | Set-Content -LiteralPath ($taskZip + '.sha256')
    Write-Output $taskZip
} finally { Pop-Location }

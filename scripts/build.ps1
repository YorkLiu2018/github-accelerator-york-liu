$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"

$dotnet = "dotnet"
$sdks = & $dotnet --list-sdks 2>$null
if (-not $sdks) {
    $localDotnet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
    if (Test-Path $localDotnet) {
        $dotnet = $localDotnet
    }
    else {
        throw ".NET 8 SDK 未安装。请运行 winget install Microsoft.DotNet.SDK.8，或使用 dotnet-install.ps1 安装到用户目录。"
    }
}

if (-not ((& $dotnet --list-sdks) -match '^8\.')) {
    throw "需要 .NET 8 SDK（当前未找到）。"
}

Push-Location $root
try {
    Write-Host "==> restore"
    & $dotnet restore GitHubAccelerator.sln
    if ($LASTEXITCODE -ne 0) { throw "restore failed" }

    Write-Host "==> build"
    & $dotnet build GitHubAccelerator.sln -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { throw "build failed" }

    Write-Host "==> test"
    & $dotnet test GitHubAccelerator.sln -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw "tests failed" }

    Write-Host "==> publish"
    $dist = Join-Path $root "dist"
    if (Test-Path $dist) {
        Get-ChildItem -LiteralPath $dist -Force | ForEach-Object {
            try {
                Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction Stop
            }
            catch {
                Write-Warning "无法删除 $($_.Name)（可能正在运行），已跳过。"
            }
        }
    }

    & $dotnet publish src/GitHubAccelerator.App/GitHubAccelerator.App.csproj `
        -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o $dist
    if ($LASTEXITCODE -ne 0) { throw "publish failed" }

    $exe = Join-Path $dist "GitHubAccelerator.exe"
    if (-not (Test-Path $exe)) { throw "publish output not found: $exe" }

    Write-Host ""
    Write-Host "发布完成: $exe" -ForegroundColor Green
    Write-Host "大小: $([Math]::Round((Get-Item $exe).Length / 1MB, 2)) MB"
}
finally {
    Pop-Location
}

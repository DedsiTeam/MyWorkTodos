$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$distRoot = Join-Path $PSScriptRoot 'dist'
$outDir   = Join-Path $distRoot 'MyWorkTodos'
$zipPath  = Join-Path $distRoot 'MyWorkTodos-win-x64.zip'

function Step($msg) { Write-Host "`n==> $msg" -ForegroundColor Cyan }

# ---------- 1. 环境检查 ----------
Step '检查打包环境'
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw '未找到 dotnet，请先安装 .NET SDK（https://dotnet.microsoft.com/download）'
}
$sdks = & dotnet --list-sdks
if (-not ($sdks | Where-Object { $_ -match '^11\.' })) {
    throw '需要 .NET SDK 11.0 或更高版本'
}
Write-Host ('dotnet SDK: ' + (($sdks | ForEach-Object { ($_ -split ' ')[0] }) -join ', '))

# ---------- 2. 关闭从 dist 目录运行的旧实例（避免文件被占用） ----------
Get-Process MyWorkTodos -ErrorAction SilentlyContinue | Where-Object {
    $_.Path -and $_.Path.StartsWith($distRoot, [StringComparison]::OrdinalIgnoreCase)
} | ForEach-Object {
    Write-Host "关闭正在运行的打包版本 (PID $($_.Id))"
    $_ | Stop-Process
    $_.WaitForExit(5000) | Out-Null
}

# ---------- 3. 发布 ----------
Step '清理旧的打包输出'
if (Test-Path $outDir)  { Remove-Item $outDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Get-ChildItem $distRoot -Filter 'MyWorkTodos-Setup-*.exe' -File -ErrorAction SilentlyContinue | Remove-Item -Force
New-Item -ItemType Directory -Force $distRoot | Out-Null

Step '编译并发布（Release / win-x64 / NativeAOT 原生编译 / 自包含，目标机器无需安装 .NET 或 Windows App SDK）'
& dotnet publish src\MyWorkTodos.App\MyWorkTodos.App.csproj -c Release -r win-x64 --self-contained true -p:PublishAot=true -nologo -o $outDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish 失败（退出码 $LASTEXITCODE）" }

# 只保留中文 / 英文的界面资源，删除其余语言文件夹以减小体积
$keepLangs = @('zh-CN', 'zh-Hans', 'en-US', 'en')
Get-ChildItem $outDir -Directory |
    Where-Object { $_.Name -match '^[a-z]{2,3}-[A-Za-z0-9]+(-[A-Za-z0-9]+)?$' -and $keepLangs -notcontains $_.Name } |
    ForEach-Object { Remove-Item $_.FullName -Recurse -Force }

# 调试符号对使用者没有用，删掉以减小体积
Get-ChildItem $outDir -Filter *.pdb -File | Remove-Item -Force

$exe = Join-Path $outDir 'MyWorkTodos.exe'
if (-not (Test-Path $exe)) { throw '发布失败：未生成 MyWorkTodos.exe' }

# ---------- 4. 压缩 ----------
Step '生成压缩包'
Compress-Archive -Path (Join-Path $outDir '*') -DestinationPath $zipPath -CompressionLevel Optimal

# ---------- 5. 安装包（Inno Setup） ----------
function Find-Iscc {
    # 优先使用当前用户安装的 Inno Setup 7，避免 PATH 中的旧版本抢先命中。
    foreach ($root in @("$env:LOCALAPPDATA\Programs", $env:ProgramFiles, ${env:ProgramFiles(x86)})) {
        if (-not $root) { continue }
        $compiler = Join-Path $root 'Inno Setup 7\ISCC.exe'
        if (Test-Path -LiteralPath $compiler -PathType Leaf) { return $compiler }
    }
    $cmd = Get-Command ISCC.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cmd) { return $cmd.Source }
    $candidates = @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    )
    return $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}

Step '生成安装包'
$iscc = Find-Iscc
if (-not $iscc) {
    Write-Host '未找到 Inno Setup，尝试通过 winget 安装…'
    if (Get-Command winget -ErrorAction SilentlyContinue) {
        & winget install --id JRSoftware.InnoSetup --source winget --accept-package-agreements --accept-source-agreements --silent
        $iscc = Find-Iscc
    }
}
$setupPath = $null
if ($iscc) {
    Write-Host "安装包编译器: $iscc"
    $version = ([xml](Get-Content (Join-Path $PSScriptRoot 'src\MyWorkTodos.App\MyWorkTodos.App.csproj') -Raw -Encoding UTF8)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1   # 版本号统一在 csproj 的 <Version> 中维护
    & $iscc "/DAppVersion=$version" (Join-Path $PSScriptRoot 'installer\setup.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup 编译失败（退出码 $LASTEXITCODE）" }
    $setupPath = Join-Path $distRoot "MyWorkTodos-Setup-$version.exe"
} else {
    Write-Host '未找到安装包编译器，已跳过安装包。请从 https://jrsoftware.org/isdl.php 手动安装 Inno Setup 7 后重试。' -ForegroundColor Yellow
}

$size = (Get-ChildItem $outDir -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
$zipSize = (Get-Item $zipPath).Length / 1MB

Write-Host "`n打包完成" -ForegroundColor Green
Write-Host ("  程序目录: {0}  ({1:N0} MB)" -f $outDir, $size)
Write-Host ("  压缩包  : {0}  ({1:N0} MB)" -f $zipPath, $zipSize)
if ($setupPath -and (Test-Path $setupPath)) {
    Write-Host ("  安装包  : {0}  ({1:N0} MB)" -f $setupPath, ((Get-Item $setupPath).Length / 1MB))
}
Write-Host '  运行方式: 双击目录中的 MyWorkTodos.exe（需保留整个文件夹，不能只拷贝 exe）'

# 打开输出目录
Start-Process explorer.exe $distRoot

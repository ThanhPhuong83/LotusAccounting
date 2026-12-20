# Đóng gói Scarlet Sails ERP để cài lên máy chủ Linux: API (dotnet publish linux-x64, cần ASP.NET Core Runtime 10 trên máy chủ),
# web (vite build), các tệp triển khai. Chạy ở thư mục gốc repo:
#   powershell -ExecutionPolicy Bypass -File deploy/build.ps1            # chạy test rồi đóng gói
#   powershell -ExecutionPolicy Bypass -File deploy/build.ps1 -SkipTests
#   thêm -RequireEss để báo lỗi khi máy không có Flutter (Web ESS ở web/ess)
# Kết quả: out/scarletsails-erp-<ngày giờ>.tar.gz → chép lên máy chủ, giải nén, chạy deploy/install.sh (xem deploy/README.md).
# Lưu ý: gói lấy từ cây làm việc hiện tại — kiểm `git status` trước để không đóng gói phần đang sửa dở.
param([switch]$SkipTests, [switch]$RequireEss, [string]$Out = "out")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not $SkipTests) {
    dotnet test tests/ScarletSails.Erp.Tests --nologo
    if ($LASTEXITCODE -ne 0) { throw "Test lỗi — không đóng gói." }
}

$pkg = Join-Path $Out "pkg"
if (Test-Path $pkg) { Remove-Item -Recurse -Force $pkg }
New-Item -ItemType Directory -Force -Path $pkg | Out-Null

dotnet publish src/ScarletSails.Erp.Api -c Release -r linux-x64 --self-contained false -o (Join-Path $pkg "api") --nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish lỗi." }
# Cấu hình dev không đi theo gói (máy chủ dùng /etc/scarletsails-erp/erp.env).
Remove-Item -Force -ErrorAction SilentlyContinue (Join-Path $pkg "api/appsettings.Development.json")

Push-Location web
if (-not (Test-Path node_modules)) {
    npm ci --no-audit --no-fund
    if ($LASTEXITCODE -ne 0) { Pop-Location; throw "npm ci lỗi." }
}
npm run build
if ($LASTEXITCODE -ne 0) { Pop-Location; throw "Build web lỗi." }
Pop-Location
Copy-Item -Recurse web/dist (Join-Path $pkg "web")

# Web ESS (app điện thoại bản web, mobile/) → web/ess. Máy không có Flutter thì bỏ qua (gói vẫn dùng được, chỉ thiếu /ess/) trừ khi -RequireEss.
$flutter = Get-Command flutter -ErrorAction SilentlyContinue
if (-not $flutter -and (Test-Path "C:/src/flutter/bin/flutter.bat")) { $flutter = Get-Command "C:/src/flutter/bin/flutter.bat" }
if ($flutter) {
    Push-Location mobile
    & $flutter.Source pub get
    if ($LASTEXITCODE -ne 0) { Pop-Location; throw "flutter pub get lỗi." }
    # Không tải phông / CanvasKit từ máy chủ ngoài: mọi thứ đi kèm gói.
    & $flutter.Source build web --release --base-href /ess/ --no-web-resources-cdn --no-wasm-dry-run
    if ($LASTEXITCODE -ne 0) { Pop-Location; throw "Build Web ESS lỗi." }
    Pop-Location
    Copy-Item -Recurse mobile/build/web (Join-Path $pkg "web/ess")
} elseif ($RequireEss) {
    throw "Không thấy Flutter — cần để dựng Web ESS (mobile/)."
} else {
    Write-Warning "Không thấy Flutter: gói không có Web ESS (/ess/)."
}

New-Item -ItemType Directory -Force -Path (Join-Path $pkg "deploy") | Out-Null
foreach ($f in "install.sh", "backup-db.sh", "restore-db.sh", "restore-drill.sh", "scarletsails-erp.service", "nginx-erp.conf", "erp.env.example", "README.md") {
    # Tệp chạy trên Linux: đổi xuống dòng về LF.
    $text = [IO.File]::ReadAllText((Join-Path $PSScriptRoot $f)) -replace "`r`n", "`n"
    [IO.File]::WriteAllText((Join-Path $pkg "deploy/$f"), $text, (New-Object Text.UTF8Encoding $false))
}

$stamp = Get-Date -Format "yyyyMMdd-HHmm"
$tar = Join-Path $Out "scarletsails-erp-$stamp.tar.gz"
tar -czf $tar -C $pkg .
if ($LASTEXITCODE -ne 0) { throw "Nén gói lỗi." }
Write-Host "Đã đóng gói: $tar"

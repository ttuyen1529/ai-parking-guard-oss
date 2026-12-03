# Build bộ cài MSI (docs/tech/09: web → dotnet publish self-contained R2R → MSI). Chạy trên Windows, cần .NET 10 SDK và Node 22.
# Ký số Authenticode chưa làm: cần chứng chỉ của Minh Đăng Tech (đặt SIGN_PFX + SIGN_PASSWORD rồi bổ sung bước signtool).
# MVP-1 (TUY-115): kèm apg-vision + phụ thuộc AI lấy từ GitHub Release "models-0.1.0" của repo (không có trong git):
#   models-0.1.0.zip (IR + ảnh cho autoconfig), openvino-2026.4.1-win64-min.zip, ffmpeg-lgpl-8.1-win64.zip.
# -DepsDir: thư mục đã có 3 file zip (bỏ qua tải). Không có thì tải bằng `gh release download` (cần GH_TOKEN trên CI).
# -NoVision: bộ cài chỉ MVP-0 như trước.
param(
  [string]$Version = "0.1.0",
  [string]$Out = "$PSScriptRoot\..\..\artifacts",
  [string]$DepsDir,
  [string]$DepsRelease = "models-0.1.0",
  [string]$Repo = "ttuyen1529/ai-parking-guard",
  [switch]$NoVision
)
$ErrorActionPreference = "Stop"
$root = Resolve-Path "$PSScriptRoot\..\.."
$stage = Join-Path $Out "stage"
Remove-Item -Recurse -Force $stage -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $stage | Out-Null

Push-Location "$root\web"
npm ci
npm run build
Pop-Location

$common = @("-c", "Release", "-r", "win-x64", "--self-contained", "true", "-p:PublishReadyToRun=true", "-p:Version=$Version")
dotnet publish "$root\src\Apg.Edge\Apg.Edge.csproj" @common -o "$stage\edge"
dotnet publish "$root\src\Apg.Tray\Apg.Tray.csproj" @common -o "$stage\tray"
Copy-Item -Recurse -Force "$root\web\dist" "$stage\edge\wwwroot"

if (-not $NoVision) {
  # apg-vision cạnh apg-edge (VisionSupervisor tìm apg-vision.exe ở thư mục của mình), cùng runtime self-contained.
  dotnet publish "$root\src\Apg.Vision\Apg.Vision.csproj" @common -o "$stage\edge"
  if (-not $DepsDir) {
    $DepsDir = Join-Path $Out "deps"
    New-Item -ItemType Directory -Force -Path $DepsDir | Out-Null
    gh release download $DepsRelease -R $Repo -D $DepsDir --clobber
    if ($LASTEXITCODE -ne 0) { throw "Không tải được phụ thuộc AI từ release $DepsRelease (đặt -DepsDir hoặc -NoVision)" }
  }
  $deps = @{ models = "models-*.zip"; openvino = "openvino-*-win64-min.zip"; ffmpeg = "ffmpeg-lgpl-*-win64.zip" }
  $tmp = Join-Path $Out "deps-x"
  Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
  foreach ($k in $deps.Keys) {
    $zip = Get-ChildItem $DepsDir -Filter $deps[$k] | Select-Object -First 1
    if (-not $zip) { throw "Thiếu $($deps[$k]) trong $DepsDir" }
    Expand-Archive $zip.FullName -DestinationPath (Join-Path $tmp $k) -Force
  }
  Copy-Item -Recurse -Force "$tmp\models\models" "$stage\edge\models"
  Copy-Item -Recurse -Force "$tmp\ffmpeg\ffmpeg" "$stage\edge\ffmpeg"
  # OpenVINO phẳng cạnh apg-vision.exe để Windows tìm DLL phụ thuộc (openvino.dll, plugin, TBB) trong thư mục ứng dụng.
  Copy-Item -Force "$tmp\openvino\openvino\*" "$stage\edge\"
}

dotnet tool update --global wix --version 5.0.2
wix extension add -g WixToolset.Firewall.wixext/5.0.2
wix extension add -g WixToolset.Util.wixext/5.0.2
wix build "$PSScriptRoot\Product.wxs" -arch x64 -ext WixToolset.Firewall.wixext -ext WixToolset.Util.wixext `
  -d Version=$Version -d EdgeDir="$stage\edge" -d TrayDir="$stage\tray" `
  -o (Join-Path $Out "AIParkingGuard-$Version-x64.msi")
if ($LASTEXITCODE -ne 0) { throw "wix build lỗi (mã $LASTEXITCODE)" }
Write-Host "Xong: $(Join-Path $Out "AIParkingGuard-$Version-x64.msi")"

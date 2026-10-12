# Renders the Microsoft Store screenshots (store\screenshots\*.png, 1920x1080).
# Uses a made-up demo project so no personal files appear. Needs a current dist\FuzzyExplore.exe (run build.ps1 first).
# Run with Windows PowerShell:  powershell -ExecutionPolicy Bypass -File tools\make-screenshots.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$exe = Join-Path $root 'dist\FuzzyExplore.exe'
if (-not (Test-Path $exe)) { throw "Build first: $exe is missing (run build.ps1)" }

# ---- demo project ----------------------------------------------------------------------------------
$demo = Join-Path $env:TEMP 'FuzzyExploreDemo\Contoso.Shop'
if (Test-Path $demo) { Remove-Item (Split-Path $demo) -Recurse -Force }
$files = @'
README.md
Contoso.Shop.sln
.editorconfig
.github\workflows\build.yml
.github\workflows\release.yml
docs\architecture.md
docs\deployment.md
docs\api\orders.md
docs\api\customers.md
docs\api\products.md
docs\images\checkout-flow.png
docs\images\order-states.svg
src\Contoso.Shop.Api\Contoso.Shop.Api.csproj
src\Contoso.Shop.Api\Program.cs
src\Contoso.Shop.Api\appsettings.json
src\Contoso.Shop.Api\appsettings.Development.json
src\Contoso.Shop.Api\Controllers\OrdersController.cs
src\Contoso.Shop.Api\Controllers\CustomersController.cs
src\Contoso.Shop.Api\Controllers\ProductsController.cs
src\Contoso.Shop.Api\Controllers\CartController.cs
src\Contoso.Shop.Api\Controllers\CheckoutController.cs
src\Contoso.Shop.Api\Controllers\HealthController.cs
src\Contoso.Shop.Api\Models\Order.cs
src\Contoso.Shop.Api\Models\OrderLine.cs
src\Contoso.Shop.Api\Models\OrderStatus.cs
src\Contoso.Shop.Api\Models\Customer.cs
src\Contoso.Shop.Api\Models\Product.cs
src\Contoso.Shop.Api\Models\Cart.cs
src\Contoso.Shop.Api\Services\OrderService.cs
src\Contoso.Shop.Api\Services\PaymentService.cs
src\Contoso.Shop.Api\Services\InventoryService.cs
src\Contoso.Shop.Api\Services\EmailService.cs
src\Contoso.Shop.Api\Services\ShippingRateCalculator.cs
src\Contoso.Shop.Api\Data\ShopDbContext.cs
src\Contoso.Shop.Api\Data\Migrations\20260301_Initial.cs
src\Contoso.Shop.Api\Data\Migrations\20260415_AddOrderStatus.cs
src\Contoso.Shop.Api\Data\Migrations\20260602_AddShipments.cs
src\Contoso.Shop.Web\package.json
src\Contoso.Shop.Web\tsconfig.json
src\Contoso.Shop.Web\vite.config.ts
src\Contoso.Shop.Web\index.html
src\Contoso.Shop.Web\public\favicon.ico
src\Contoso.Shop.Web\public\logo.svg
src\Contoso.Shop.Web\src\App.tsx
src\Contoso.Shop.Web\src\main.tsx
src\Contoso.Shop.Web\src\routes.tsx
src\Contoso.Shop.Web\src\components\OrderList.tsx
src\Contoso.Shop.Web\src\components\OrderDetails.tsx
src\Contoso.Shop.Web\src\components\OrderStatusBadge.tsx
src\Contoso.Shop.Web\src\components\OrderTimeline.tsx
src\Contoso.Shop.Web\src\components\ProductCard.tsx
src\Contoso.Shop.Web\src\components\ProductGrid.tsx
src\Contoso.Shop.Web\src\components\CartDrawer.tsx
src\Contoso.Shop.Web\src\components\CheckoutForm.tsx
src\Contoso.Shop.Web\src\components\Header.tsx
src\Contoso.Shop.Web\src\components\Footer.tsx
src\Contoso.Shop.Web\src\pages\OrdersPage.tsx
src\Contoso.Shop.Web\src\pages\ProductsPage.tsx
src\Contoso.Shop.Web\src\pages\CheckoutPage.tsx
src\Contoso.Shop.Web\src\pages\AccountPage.tsx
src\Contoso.Shop.Web\src\api\ordersClient.ts
src\Contoso.Shop.Web\src\api\productsClient.ts
src\Contoso.Shop.Web\src\api\customersClient.ts
src\Contoso.Shop.Web\src\hooks\useOrders.ts
src\Contoso.Shop.Web\src\hooks\useCart.ts
src\Contoso.Shop.Web\src\styles\theme.css
src\Contoso.Shop.Web\src\styles\orders.css
src\Contoso.Shop.Web\src\styles\checkout.css
tests\Contoso.Shop.Api.Tests\Contoso.Shop.Api.Tests.csproj
tests\Contoso.Shop.Api.Tests\OrdersControllerTests.cs
tests\Contoso.Shop.Api.Tests\OrderServiceTests.cs
tests\Contoso.Shop.Api.Tests\PaymentServiceTests.cs
tests\Contoso.Shop.Api.Tests\ShippingRateCalculatorTests.cs
tests\e2e\checkout.spec.ts
tests\e2e\orders.spec.ts
tests\e2e\playwright.config.ts
scripts\deploy.ps1
scripts\seed-database.sql
scripts\export-orders.ps1
'@ -split "`r?`n" | Where-Object { $_ }
foreach ($f in $files) {
    $p = Join-Path $demo $f
    New-Item -ItemType Directory -Force (Split-Path $p) | Out-Null
    Set-Content -Path $p -Value '' -NoNewline
}

# ---- raw renders (off-screen, 2x) --------------------------------------------------------------------
Get-Process FuzzyExplore -ErrorAction SilentlyContinue | Stop-Process -Force   # single-instance app
$raw = Join-Path $root 'obj\screens'
New-Item -ItemType Directory -Force $raw | Out-Null
function Render([string]$out, [string[]]$arguments) {
    $p = Start-Process $exe -ArgumentList ($arguments + @('--render', "`"$out`"", '--scale', '2', '--no-acrylic', '--accent', 'default')) -PassThru
    if (-not $p.WaitForExit(30000)) { $p.Kill(); throw "render timed out: $out" }
    if (-not (Test-Path $out)) { throw "render failed: $out" }
}
$shown = 'C:\Projects\Contoso.Shop'
Render "$raw\search-dark.png" @('--preview', "`"$demo`"", '--query', 'ordctl', '--display-root', "`"$shown`"", '--theme', 'dark')
Render "$raw\search-light.png" @('--preview', "`"$demo`"", '--query', '"cmp ord"', '--display-root', "`"$shown`"", '--theme', 'light')
Render "$raw\folders-dark.png" @('--preview', "`"$demo`"", '--query', 'api', '--filter', 'Folders', '--display-root', "`"$shown`"", '--theme', 'dark')
Render "$raw\welcome-dark.png" @('--welcome', '--theme', 'dark')

# ---- compose 1920x1080 ------------------------------------------------------------------------------
function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); return $p
}

function Compose([string]$shot, [string]$out, [string]$title, [string]$subtitle, [bool]$dark) {
    $canvasW = 1920; $canvasH = 1080   # (PowerShell names are case-insensitive: keep these distinct from $w/$h)
    $bmp = New-Object System.Drawing.Bitmap $canvasW, $canvasH
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $full = New-Object System.Drawing.Rectangle 0, 0, $canvasW, $canvasH
    if ($dark) { $c1 = [System.Drawing.Color]::FromArgb(255, 0x17, 0x1E, 0x4A); $c2 = [System.Drawing.Color]::FromArgb(255, 0x35, 0x22, 0x7A) }
    else { $c1 = [System.Drawing.Color]::FromArgb(255, 0xDD, 0xE7, 0xFF); $c2 = [System.Drawing.Color]::FromArgb(255, 0xEE, 0xE6, 0xFF) }
    $g.FillRectangle((New-Object System.Drawing.Drawing2D.LinearGradientBrush $full, $c1, $c2, 35.0), $full)

    $fg = if ($dark) { [System.Drawing.Color]::White } else { [System.Drawing.Color]::FromArgb(255, 0x16, 0x1A, 0x33) }
    $fg2 = if ($dark) { [System.Drawing.Color]::FromArgb(200, 255, 255, 255) } else { [System.Drawing.Color]::FromArgb(190, 0x16, 0x1A, 0x33) }
    $fmt = New-Object System.Drawing.StringFormat; $fmt.Alignment = 'Center'
    $titleFont = New-Object System.Drawing.Font 'Segoe UI Semibold', 54, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $subFont = New-Object System.Drawing.Font 'Segoe UI', 27, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $g.DrawString($title, $titleFont, (New-Object System.Drawing.SolidBrush $fg), (New-Object System.Drawing.RectangleF 0, 92, $canvasW, 80), $fmt)
    $g.DrawString($subtitle, $subFont, (New-Object System.Drawing.SolidBrush $fg2), (New-Object System.Drawing.RectangleF 0, 172, $canvasW, 50), $fmt)

    $img = [System.Drawing.Image]::FromFile($shot)
    $maxW = 1280.0; $maxH = 760.0
    $s = [Math]::Min($maxW / $img.Width, $maxH / $img.Height)
    $w = [int]($img.Width * $s); $h = [int]($img.Height * $s)
    $x = [int](($canvasW - $w) / 2); $y = 262 + [int](($maxH - $h) / 2)
    $radius = 9 * ($s * 2)   # window corner radius (9 px) at this zoom

    for ($i = 28; $i -ge 1; $i--) {   # soft shadow
        $a = [int](5 * (1 - $i / 29.0) + 1)
        $sp = New-RoundedPath ($x - $i) ($y - $i + 14) ($w + 2 * $i) ($h + 2 * $i) ($radius + $i)
        $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb($a, 0, 0, 0))), $sp)
    }
    $clip = New-RoundedPath $x $y $w $h $radius
    $g.SetClip($clip)
    $g.DrawImage($img, (New-Object System.Drawing.Rectangle $x, $y, $w, $h))
    $g.ResetClip()
    $edge = if ($dark) { [System.Drawing.Color]::FromArgb(40, 255, 255, 255) } else { [System.Drawing.Color]::FromArgb(30, 0, 0, 0) }
    $g.DrawPath((New-Object System.Drawing.Pen $edge, 1.5), $clip)
    $img.Dispose()

    New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
}

$shots = Join-Path $root 'store\screenshots'
Compose "$raw\search-dark.png" "$shots\1-search.png" 'Press Ctrl+P in File Explorer' 'Search the folder you are in and jump to any file, as you type.' $true
Compose "$raw\search-light.png" "$shots\2-fuzzy.png" 'Fuzzy matching, like fzf' 'A few letters are enough: "cmp ord" finds components\OrderList.tsx.' $false
Compose "$raw\folders-dark.png" "$shots\3-folders.png" 'Jump to folders in the same tab' 'Press Tab for folders only, Enter to go there. Ctrl+Enter selects a file in its folder.' $true
Compose "$raw\welcome-dark.png" "$shots\4-welcome.png" 'Lives in the tray, starts with Windows' 'Always one keystroke away. No account, no internet, nothing leaves your PC.' $true

Remove-Item (Split-Path $demo) -Recurse -Force
"Screenshots written to $shots"

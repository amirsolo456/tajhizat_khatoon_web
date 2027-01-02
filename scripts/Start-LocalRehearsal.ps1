# Isolated Windows LocalDB checkout/login preview. No secrets/settings are
# written to the original database, user-secrets, repository or browser profile.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$Database,
    [ValidateRange(1024,65535)][int]$Port=22227,
    [switch]$NoBrowser,
    [switch]$VerifyOnly
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ($env:OS -ne 'Windows_NT') { throw 'This launcher is for Windows LocalDB only.' }
if ($Database -cnotmatch '^KhatoonEquipmentDb_(Rehearsal|Upgrade_[0-9]{8}_[0-9]{6}_[a-f0-9]{8})$') {
    throw 'Only an explicitly named rehearsal database is allowed. Original database is forbidden.'
}
$repo=Split-Path -Parent $PSScriptRoot
$project=Join-Path $repo 'Store'
$localRoot=Join-Path $env:LOCALAPPDATA 'KhatoonEquipment'
$sourceMedia=Join-Path $localRoot 'CatalogMedia'
$testRoot=Join-Path (Join-Path $localRoot 'Rehearsals') $Database
$testMedia=Join-Path $testRoot 'CatalogMedia'
$otpFile=Join-Path ([IO.Path]::GetTempPath()) ('KhatoonCustomerOtp_'+[Guid]::NewGuid().ToString('N')+'.log')
$baseUrl="http://127.0.0.1:$Port"
$connectionString="Server=(localdb)\MSSQLLocalDB;Database=$Database;Integrated Security=True;TrustServerCertificate=True;Encrypt=True;Connect Timeout=10"
$readConnection=$connectionString -replace 'Encrypt=True','Encrypt=False'
function Read-Rows([string]$Query) {
    $connection=New-Object System.Data.SqlClient.SqlConnection -ArgumentList $readConnection
    try {
        $connection.Open();$command=$connection.CreateCommand();$command.CommandText=$Query;$command.CommandTimeout=30
        $reader=$command.ExecuteReader()
        try { while($reader.Read()){ $reader.GetString(0) } }
        finally { $reader.Dispose() }
    } finally { $connection.Dispose() }
}
$expected=@(
    '202603010001_InitialCatalog','202603240001_AddAdminIdentity','20261230124917_ReconcileCatalogSchema',
    '20261230181300_AddProductVideos','20261230190500_AddCustomerPhoneAuth','20261230203500_AddShoppingCart',
    '20261231113000_AddCustomerAddresses','20261231120000_AddOrderReservations','20261231123500_AddOrderStatusHistory','20261231132000_AddStoreBranding','20261231174500_AddStoreSocialLinks','20270101010000_AddCustomerDisplayName','20270101020000_AddProductReviews','20270101030000_AddPaymentAttempts','20270101040000_AddPaymentApplicationEvidence','20270101050000_AddDeliveryMethods','20270101060000_AddOrderDeliverySnapshots','20270101070000_AddLivePaymentReviewEvidence','20270101100000_AddPublicInformationPages','20270101110000_AddPaymentInquiryEvidence','20270101120000_AddOrderFulfillmentEvents','20270101130000_AddZibalPaymentMode','20270101140000_AddPaymentReceiptIntegrity','20270101150000_AddMinimumOrderQuantity','20270101160000_AddStockPurchaseReceipts'
)
$actual=@(Read-Rows 'SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;')
if (($actual -join '|') -ne ($expected -join '|')) { throw 'Rehearsal database history differs. Use the reviewed upgrade helper to create a current restored copy first.' }
# The application must never share a mutable media directory with the original.
# Copy only validated references actually used by this rehearsal DB, never
# overwrite test uploads and never modify the original media.
New-Item -ItemType Directory -Path $testMedia -Force | Out-Null
if ((Get-Item -LiteralPath $testRoot).Attributes -band [IO.FileAttributes]::ReparsePoint -or
    (Get-Item -LiteralPath $testMedia).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected media directory link.' }
$refs=@(Read-Rows @'
SELECT FileReference FROM dbo.ProductImages WHERE IsActive=1 AND IsArchived=0 AND FileReference IS NOT NULL
UNION SELECT DerivativeReference FROM dbo.ProductImages WHERE IsActive=1 AND IsArchived=0 AND DerivativeReference IS NOT NULL
UNION SELECT ImageReference FROM dbo.Categories WHERE IsActive=1 AND IsArchived=0 AND ImageReference IS NOT NULL
UNION SELECT LogoReference FROM dbo.Brands WHERE IsActive=1 AND IsArchived=0 AND LogoReference IS NOT NULL
UNION SELECT LogoReference FROM dbo.StoreBranding WHERE Id=1;
'@ | Where-Object { $_ -cmatch '^[a-f0-9]{32}(-thumb)?\.webp$' })
$refs+=@(Read-Rows 'SELECT ImageReference FROM dbo.Categories WHERE IsActive=1 AND IsArchived=0 AND ImageReference IS NOT NULL UNION SELECT LogoReference FROM dbo.Brands WHERE IsActive=1 AND IsArchived=0 AND LogoReference IS NOT NULL UNION SELECT LogoReference FROM dbo.StoreBranding WHERE Id=1;' |
    Where-Object { $_ -cmatch '^[a-f0-9]{32}\.webp$' } | ForEach-Object { $_ -replace '\.webp$','-thumb.webp' })
$refs+=@(Read-Rows 'SELECT FileReference FROM dbo.ProductVideos WHERE IsActive=1 AND IsArchived=0 AND FileReference IS NOT NULL UNION SELECT PosterReference FROM dbo.ProductVideos WHERE IsActive=1 AND IsArchived=0 AND PosterReference IS NOT NULL;' |
    Where-Object { $_ -cmatch '^[a-f0-9]{32}(\.mp4|-poster\.png)$' } | ForEach-Object { Join-Path 'videos' $_ })
foreach ($reference in ($refs | Sort-Object -Unique)) {
    $destination=Join-Path $testMedia $reference
    if (Test-Path -LiteralPath $destination -PathType Leaf) {
        if ((Get-Item -LiteralPath $destination).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected test media link.' }
        continue
    }
    $source=Join-Path $sourceMedia $reference
    if (!(Test-Path -LiteralPath $source -PathType Leaf)) { Write-Warning "Media source not found: $reference";continue }
    if ((Get-Item -LiteralPath $source).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected source media link.' }
    $parent=Split-Path -Parent $destination
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
    if ((Get-Item -LiteralPath $parent).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected test media directory link.' }
    [IO.File]::Copy($source,$destination,$false)
}
# Refuse to open an existing server/port, even if it happens to show the storefront.
$listener=New-Object System.Net.Sockets.TcpListener -ArgumentList ([Net.IPAddress]::Loopback),$Port
try { $listener.Start() } catch { throw "Preview port $Port is already in use. Stop that preview or choose another -Port." } finally { $listener.Stop() }
$key=New-Object byte[] 32
$rng=[Security.Cryptography.RandomNumberGenerator]::Create()
try{$rng.GetBytes($key)}finally{$rng.Dispose()}
$previewEnv=@{
    'ASPNETCORE_ENVIRONMENT'='Development'; 'DOTNET_ENVIRONMENT'='Development'
    'ConnectionStrings__KhatoonEquipmentDb'=$connectionString; 'Media__StoragePath'=$testMedia
    'Catalog__SeedDemoData'='false'; 'Database__ApplyPendingMigrations'='false'
    'CustomerAuth__Provider'='Development'; 'CustomerAuth__OtpSecret'=[Convert]::ToBase64String($key)
    'CustomerAuth__DevelopmentOtpFile'=$otpFile; 'Orders__EnableRehearsal'='true'
    # Keep a development rehearsal independent of any inherited live flags.
    'Payments__Provider'='Zibal'; 'Payments__EnableNewCheckout'='false'; 'Payments__EnableReconciliation'='false'
    'Payments__ActivationConfirmed'='false'; 'Payments__CallbackLoggingReviewed'='false'
    'Payments__PublicCheckoutApproved'='false'; 'Payments__Zibal__Mode'='Disabled'; 'Payments__Zarinpal__Mode'='Disabled'
}
$previous=@{}
$appProcess=$null
try {
    foreach ($name in $previewEnv.Keys) {
        $previous[$name]=[Environment]::GetEnvironmentVariable($name,'Process')
        [Environment]::SetEnvironmentVariable($name,[string]$previewEnv[$name],'Process')
    }
    & dotnet.exe build $project --configuration Debug
    if($LASTEXITCODE -ne 0){throw 'Store build failed.'}
    $appProcess=Start-Process -FilePath dotnet.exe -WorkingDirectory $project -ArgumentList @('bin\Debug\net10.0\Store.dll','--urls',$baseUrl) -PassThru -NoNewWindow
    $ready=$false
    for($i=0;$i -lt 60;$i++){
        if($appProcess.HasExited){throw "Preview exited (code $($appProcess.ExitCode))."}
        try {
            $r=Invoke-WebRequest -UseBasicParsing -Uri "$baseUrl/customer/login" -TimeoutSec 3
            if($r.StatusCode -eq 200 -and $r.Content -match 'data-auth-step="login"' -and $r.Content -notmatch 'customer-auth-submit[^>]*disabled'){ $ready=$true;break }
        } catch { }
        Start-Sleep -Seconds 1
    }
    if(!$ready){throw 'Preview or development login did not become ready.'}
    Write-Host "REHEARSAL READY: $baseUrl/customer/login"
    Write-Host "Database: $Database (original remains untouched)"
    Write-Host 'Use a synthetic number only: 09120000004. Request OTP in the browser; it appears below.'
    Write-Host "Temporary OTP log: $otpFile"
    if($VerifyOnly){return}
    if(!$NoBrowser){
        $chromeCommand=Get-Command chrome.exe -ErrorAction SilentlyContinue
        $chrome=if($chromeCommand){$chromeCommand.Source}else{@((Join-Path $env:ProgramFiles 'Google\Chrome\Application\chrome.exe'),(Join-Path ${env:ProgramFiles(x86)} 'Google\Chrome\Application\chrome.exe'),(Join-Path $env:LOCALAPPDATA 'Google\Chrome\Application\chrome.exe'))|Where-Object{Test-Path -LiteralPath $_ -PathType Leaf}|Select-Object -First 1}
        if($chrome){
            $profile=Join-Path $testRoot ('Chrome_'+[Guid]::NewGuid().ToString('N'))
            Start-Process -FilePath $chrome -ArgumentList @("--user-data-dir=`"$profile`"",'--no-first-run',"$baseUrl/customer/login")
        }else{Start-Process "$baseUrl/customer/login"}
    }
    Write-Host 'Press Ctrl+C here to stop this rehearsal server. Close the preview browser when finished.'
    $lastLine=''
    while(!$appProcess.HasExited){
        if(Test-Path -LiteralPath $otpFile -PathType Leaf){
            $line=Get-Content -LiteralPath $otpFile -Tail 1 -ErrorAction SilentlyContinue
            if($line -and $line -ne $lastLine){Write-Host "REHEARSAL OTP: $line";$lastLine=$line}
        }
        Start-Sleep -Seconds 1
    }
} finally {
    if($null -ne $appProcess -and !$appProcess.HasExited){Stop-Process -Id $appProcess.Id -ErrorAction SilentlyContinue}
    foreach($name in $previous.Keys){[Environment]::SetEnvironmentVariable($name,$previous[$name],'Process')}
    if(Test-Path -LiteralPath $otpFile -PathType Leaf){Remove-Item -LiteralPath $otpFile -ErrorAction SilentlyContinue}
    [Array]::Clear($key,0,$key.Length)
}

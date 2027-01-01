# Windows PowerShell; run from the checked-out repository after stopping Store/VS debugging.
# Default is rehearsal only. -ApplyToMain applies the explicitly selected approved
# phase to original LOCALDB after backup and fresh-copy verification. The 007 entry point defaults to 007.
[CmdletBinding()]
param([switch]$ApplyToMain, [ValidateSet('007','008','008C','008D','008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')][string]$TargetPhase = '007')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($env:OS -ne 'Windows_NT') { throw 'This script is for Windows LocalDB only.' }
$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'Store'
$main = 'KhatoonEquipmentDb'
$stamp = (Get-Date -Format 'yyyyMMdd_HHmmss') + '_' + [Guid]::NewGuid().ToString('N').Substring(0,8)
$copy = "${main}_Upgrade_$stamp"
$backupRoot = Join-Path $env:LOCALAPPDATA "KhatoonEquipment\UpgradeBackups\$stamp"
$backup = Join-Path $backupRoot 'Main.bak'
$mediaRoot = Join-Path $env:LOCALAPPDATA 'KhatoonEquipment\CatalogMedia'
$knownMediaRoots = @($mediaRoot, 'D:\KhatoonMedia', 'D:\KhatoonMedia_Rehearsal', $env:Media__StoragePath) | Where-Object { $_ -and [IO.Path]::IsPathRooted($_) } | Select-Object -Unique
$expected = @('202603010001_InitialCatalog','202603240001_AddAdminIdentity','20261230124917_ReconcileCatalogSchema','20261230181300_AddProductVideos','20261230190500_AddCustomerPhoneAuth')
if ($TargetPhase -in @('008','008C','008D','008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20261230203500_AddShoppingCart' }
if ($TargetPhase -in @('008C','008D','008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20261231113000_AddCustomerAddresses' }
if ($TargetPhase -in @('008D','008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20261231120000_AddOrderReservations' }
if ($TargetPhase -in @('008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20261231123500_AddOrderStatusHistory' }
if ($TargetPhase -in @('008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20261231132000_AddStoreBranding' }
if ($TargetPhase -in @('009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20261231174500_AddStoreSocialLinks' }
if ($TargetPhase -in @('010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20270101010000_AddCustomerDisplayName' }
if ($TargetPhase -in @('010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20270101020000_AddProductReviews' }
if ($TargetPhase -in @('011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += @('20270101030000_AddPaymentAttempts','20270101040000_AddPaymentApplicationEvidence') }
if ($TargetPhase -in @('012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20270101050000_AddDeliveryMethods' }
if ($TargetPhase -in @('011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20270101060000_AddOrderDeliverySnapshots' }
if ($TargetPhase -in @('011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20270101070000_AddLivePaymentReviewEvidence' }
if ($TargetPhase -in @('013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20270101100000_AddPublicInformationPages' }
if ($TargetPhase -in @('011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20270101110000_AddPaymentInquiryEvidence' }
if ($TargetPhase -in @('012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20270101120000_AddOrderFulfillmentEvents' }
if ($TargetPhase -in @('016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20270101130000_AddZibalPaymentMode' }
if ($TargetPhase -in @('017Integrity','022MinimumOrder','032StockReceipts')) { $expected += '20270101140000_AddPaymentReceiptIntegrity' }
if ($TargetPhase -in @('022MinimumOrder','032StockReceipts')) { $expected += '20270101150000_AddMinimumOrderQuantity' }
if ($TargetPhase -eq '032StockReceipts') { $expected += '20270101160000_AddStockPurchaseReceipts' }
$targetMigration = $expected[-1]
function ConnectionString([string]$Database) {
    "Server=(localdb)\MSSQLLocalDB;Database=$Database;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;Connect Timeout=10"
}
function Sql([string]$Database,[string]$Query) {
    # Windows PowerShell uses the legacy System.Data client; LocalDB named pipes
    # do not support its encryption mode. EF/app keep their encrypted config.
    $localPipeConnection = (ConnectionString $Database) -replace 'Encrypt=True','Encrypt=False'
    $connection = New-Object System.Data.SqlClient.SqlConnection -ArgumentList $localPipeConnection
    try {
        $connection.Open()
        $command = $connection.CreateCommand()
        $command.CommandTimeout = 600
        $command.CommandText = $Query
        $adapter = New-Object System.Data.SqlClient.SqlDataAdapter -ArgumentList $command
        $table = New-Object System.Data.DataTable
        [void]$adapter.Fill($table)
        $table.Rows | ForEach-Object { $_ }
    } finally { $connection.Dispose() }
}
function Literal([string]$Value) { "N'" + $Value.Replace("'", "''") + "'" }
function Ident([string]$Value) { '[' + $Value.Replace(']',']]') + ']' }
function Invoke-Dotnet([string[]]$Arguments) {
    & dotnet.exe @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed: $($Arguments[0]) (exit $LASTEXITCODE)" }
}
function Get-KhatoonMigrationHistory([string]$Database) {
    @(Sql $Database 'SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;' | ForEach-Object { [string]$_.MigrationId })
}
# Hash only for comparison inside this script; never print names, numbers, hashes, or decisions.
function CustomerFingerprint([string]$Database,[bool]$IncludeDecision) {
    $columns='Id,Phone,Name,CreatedUtc,ModifiedUtc,IsActive'
    if ($IncludeDecision) { $columns += ',DisplayName,DisplayNameConsentUtc,DisplayNameDecisionUtc' }
    $result=Sql $Database ("SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT "+$columns+" FROM dbo.Customers ORDER BY Id FOR JSON PATH,INCLUDE_NULL_VALUES)),2) AS Fingerprint;")
    return [string]$result.Fingerprint
}
function AssertCustomerDisplayUpgrade([string]$Database,[bool]$AlreadyApplied,[string]$ExpectedFingerprint,[bool]$CheckNewColumns) {
    if ((CustomerFingerprint $Database $AlreadyApplied) -cne $ExpectedFingerprint) { throw 'Existing customer identity/profile data changed unexpectedly.' }
    if ($CheckNewColumns -and !$AlreadyApplied) {
        Sql $Database "IF EXISTS (SELECT 1 FROM dbo.Customers WHERE DisplayName IS NOT NULL OR DisplayNameConsentUtc IS NOT NULL OR DisplayNameDecisionUtc IS NOT NULL) THROW 51000, 'Existing customer display names/consent must not be backfilled.', 1;" | Out-Null
    }
}
# Review fingerprints are compared internally only; no review text, owner ID, or moderation detail is printed.
function ReviewFingerprint([string]$Database) {
    $result=Sql $Database "SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT Id,ProductId,CustomerId,Rating,[Text],[Status],PublicConsent,CreatedUtc,SubmittedUtc,ModifiedUtc,ModeratedUtc,FeaturedUtc,ModeratedByAdminId,ModerationReason,RowVersion FROM dbo.ProductReviews ORDER BY Id FOR JSON PATH,INCLUDE_NULL_VALUES)),2) AS Fingerprint;"
    return [string]$result.Fingerprint
}
function AssertReviewUpgrade([string]$Database,[bool]$AlreadyApplied,[string]$ExpectedFingerprint) {
    Sql $Database @'
IF OBJECT_ID('dbo.ProductReviews','U') IS NULL THROW 51000, 'ProductReviews table missing.', 1;
IF (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.ProductReviews') AND name IN ('CK_ProductReviews_Rating','CK_ProductReviews_Status','CK_ProductReviews_Text') AND is_disabled=0 AND is_not_trusted=0)<>3 THROW 51000, 'Review check constraints missing or untrusted.', 1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.ProductReviews') AND name IN ('FK_ProductReviews_Customers','FK_ProductReviews_Products','FK_ProductReviews_AdminUsers') AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0)<>3 THROW 51000, 'Review foreign keys missing or unsafe.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.ProductReviews') AND name='IX_ProductReviews_CustomerId_ProductId' AND is_unique=1 AND is_disabled=0) THROW 51000, 'Review owner/product uniqueness missing.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('dbo.ProductReviews') AND name='RowVersion' AND system_type_id=189 AND is_nullable=0) THROW 51000, 'Review rowversion missing.', 1;
'@ | Out-Null
    if ($AlreadyApplied) {
        if ((ReviewFingerprint $Database) -cne $ExpectedFingerprint) { throw 'Existing review or moderation data changed unexpectedly.' }
    } else {
        Sql $Database "IF EXISTS (SELECT 1 FROM dbo.ProductReviews) THROW 51000, 'Review migration must not backfill or create synthetic reviews.', 1;" | Out-Null
    }
}
# This phase introduces no real payment path: the new table must remain empty.
function AssertPaymentFoundation([string]$Database) {
    Sql $Database @'
IF OBJECT_ID('dbo.PaymentAttempts','U') IS NULL THROW 51000, 'PaymentAttempts table missing.', 1;
IF EXISTS (SELECT 1 FROM dbo.PaymentAttempts) THROW 51000, 'Unexpected payment evidence: do not use this foundation-only upgrade on an active gateway database.', 1;
IF (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.PaymentAttempts') AND name IN ('CK_PaymentAttempts_ModeAmount','CK_PaymentAttempts_State','CK_PaymentAttempts_Authority','CK_PaymentAttempts_Lease','CK_PaymentAttempts_Receipt','CK_PaymentAttempts_Dates','CK_PaymentAttempts_MerchantVersion','CK_PaymentAttempts_Application') AND is_disabled=0 AND is_not_trusted=0)<>8 THROW 51000, 'Payment constraints missing or untrusted.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.PaymentAttempts') AND name='FK_PaymentAttempts_Orders' AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0) THROW 51000, 'Payment foreign key missing or unsafe.', 1;
IF (SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.PaymentAttempts') AND name IN ('IX_PaymentAttempts_OrderId','IX_PaymentAttempts_Mode_Authority','IX_PaymentAttempts_Mode_Reference') AND is_unique=1 AND is_disabled=0)<>3 THROW 51000, 'Payment uniqueness missing.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('dbo.PaymentAttempts') AND name='RowVersion' AND system_type_id=189 AND is_nullable=0) THROW 51000, 'Payment rowversion missing.', 1;
'@ | Out-Null
}
# Delivery configuration is checked and fingerprinted internally, never printed.
function DeliveryFingerprint([string]$Database) {
    $result=Sql $Database "SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT Id,[Name],Kind,FeeIrr,ZeroFeeConfirmed,Nationwide,IsEnabled,SortOrder,Instructions,CreatedUtc,ModifiedUtc,ModifiedByAdminId,RowVersion FROM dbo.DeliveryMethods ORDER BY Id FOR JSON PATH,INCLUDE_NULL_VALUES)),2) AS MethodsFingerprint, CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT DeliveryMethodId,ProvinceKey,CityKey,ProvinceName,CityName FROM dbo.DeliveryCoverages ORDER BY DeliveryMethodId,ProvinceKey,CityKey FOR JSON PATH,INCLUDE_NULL_VALUES)),2) AS CoverageFingerprint;"
    return ([string]$result.MethodsFingerprint + ':' + [string]$result.CoverageFingerprint)
}
function AssertDeliveryUpgrade([string]$Database,[bool]$AlreadyApplied,[string]$ExpectedFingerprint) {
    Sql $Database @'
IF OBJECT_ID('dbo.DeliveryMethods','U') IS NULL OR OBJECT_ID('dbo.DeliveryCoverages','U') IS NULL THROW 51000, 'Delivery tables missing.', 1;
IF (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.DeliveryMethods') AND name IN ('CK_DeliveryMethods_Name','CK_DeliveryMethods_KindFee','CK_DeliveryMethods_Sort','CK_DeliveryMethods_Pickup') AND is_disabled=0 AND is_not_trusted=0)<>4 OR NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.DeliveryCoverages') AND name='CK_DeliveryCoverages_Names' AND is_disabled=0 AND is_not_trusted=0) THROW 51000, 'Delivery constraints missing or untrusted.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.DeliveryMethods') AND name='FK_DeliveryMethods_AdminUsers' AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0) OR NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.DeliveryCoverages') AND name='FK_DeliveryCoverages_DeliveryMethods' AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=1) THROW 51000, 'Delivery foreign keys missing or unsafe.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.DeliveryMethods') AND name='IX_DeliveryMethods_Name' AND is_unique=1 AND is_disabled=0) OR NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.DeliveryMethods') AND name='IX_DeliveryMethods_IsEnabled_SortOrder' AND is_disabled=0) OR NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.DeliveryCoverages') AND name='PK_DeliveryCoverages' AND is_primary_key=1 AND is_disabled=0) THROW 51000, 'Delivery unique name, coverage key or lookup index missing.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('dbo.DeliveryMethods') AND name='RowVersion' AND system_type_id=189 AND is_nullable=0) THROW 51000, 'Delivery rowversion missing.', 1;
'@ | Out-Null
    if ($AlreadyApplied) {
        if ((DeliveryFingerprint $Database) -cne $ExpectedFingerprint) { throw 'Existing delivery configuration changed unexpectedly.' }
    } else {
        Sql $Database "IF EXISTS (SELECT 1 FROM dbo.DeliveryMethods) OR EXISTS (SELECT 1 FROM dbo.DeliveryCoverages) THROW 51000, 'Delivery migration must not backfill or create synthetic delivery settings.', 1;" | Out-Null
    }
}
# No public checkout is enabled at this stage; any snapshot rows need separate review.
function AssertPayableFoundation([string]$Database) {
    Sql $Database @'
IF OBJECT_ID('dbo.OrderDeliverySnapshots','U') IS NULL THROW 51000, 'Frozen payable table missing.', 1;
IF EXISTS (SELECT 1 FROM dbo.OrderDeliverySnapshots) THROW 51000, 'Unexpected frozen payable rows: stop and inspect before foundation upgrade.', 1;
IF (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.OrderDeliverySnapshots') AND name IN ('CK_OrderDeliverySnapshots_Amount','CK_OrderDeliverySnapshots_Kind','CK_OrderDeliverySnapshots_Identity','CK_OrderDeliverySnapshots_Dates') AND is_disabled=0 AND is_not_trusted=0)<>4 THROW 51000, 'Frozen payable constraints missing or untrusted.', 1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.OrderDeliverySnapshots') AND name IN ('FK_OrderDeliverySnapshots_Orders','FK_OrderDeliverySnapshots_DeliveryMethods') AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0)<>2 THROW 51000, 'Frozen payable foreign keys missing or unsafe.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.OrderDeliverySnapshots') AND name='PK_OrderDeliverySnapshots' AND is_primary_key=1 AND is_disabled=0) THROW 51000, 'Frozen payable uniqueness missing.', 1;
'@ | Out-Null
}
# Public draft/published content is compared internally; never print page text or admin details.
# Only an empty, dormant review foundation is supported by this local wrapper.
function AssertLiveReviewFoundation([string]$Database) {
    Sql $Database @'
IF OBJECT_ID('dbo.PaymentReviewEvents','U') IS NULL OR EXISTS (SELECT 1 FROM dbo.PaymentReviewEvents) THROW 51000, 'Review audit table missing or contains payment evidence.', 1;
IF COL_LENGTH('dbo.PaymentAttempts','VerificationClaims') IS NULL OR COL_LENGTH('dbo.PaymentAttempts','NextVerifyUtc') IS NULL THROW 51000, 'Bounded verification columns missing.', 1;
IF (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.PaymentAttempts') AND name IN ('CK_PaymentAttempts_LiveBinding','CK_PaymentAttempts_LiveRetry') AND is_disabled=0 AND is_not_trusted=0)<>2 THROW 51000, 'Live payment guard constraints missing.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.PaymentReviewEvents') AND name='CK_PaymentReviewEvents_Action' AND is_disabled=0 AND is_not_trusted=0) THROW 51000, 'Review audit constraint missing.', 1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.PaymentReviewEvents') AND name IN ('FK_PaymentReviewEvents_PaymentAttempts','FK_PaymentReviewEvents_AdminUsers') AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0)<>2 THROW 51000, 'Review audit foreign keys missing or unsafe.', 1;
'@ | Out-Null
}
function PublicInformationFingerprint([string]$Database) {
    $result=Sql $Database "SELECT CONVERT(varchar(64),HASHBYTES('SHA2_256',(SELECT Kind,Title,Summary,Body,IsPublished,PublishedUtc,ModifiedUtc,ModifiedByAdminId,RowVersion FROM dbo.PublicInformationPages ORDER BY Kind FOR JSON PATH,INCLUDE_NULL_VALUES)),2) AS Fingerprint;"
    return [string]$result.Fingerprint
}
function AssertPublicInformationUpgrade([string]$Database,[bool]$AlreadyApplied,[string]$ExpectedFingerprint) {
    Sql $Database @'
IF OBJECT_ID('dbo.PublicInformationPages','U') IS NULL THROW 51000, 'Public information table missing.', 1;
IF (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.PublicInformationPages') AND name IN ('CK_PublicInformationPages_Kind','CK_PublicInformationPages_Publication','CK_PublicInformationPages_PublishedContent','CK_PublicInformationPages_BodyLength') AND is_disabled=0 AND is_not_trusted=0)<>4 THROW 51000, 'Public information constraints missing or untrusted.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.PublicInformationPages') AND name='FK_PublicInformationPages_AdminUsers' AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0) THROW 51000, 'Public information admin foreign key missing or unsafe.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.PublicInformationPages') AND name='PK_PublicInformationPages' AND is_primary_key=1 AND is_disabled=0) THROW 51000, 'Public page kind primary key missing.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.columns WHERE object_id=OBJECT_ID('dbo.PublicInformationPages') AND name='RowVersion' AND system_type_id=189 AND is_nullable=0) THROW 51000, 'Public information rowversion missing.', 1;
'@ | Out-Null
    if ($AlreadyApplied) {
        if ((PublicInformationFingerprint $Database) -cne $ExpectedFingerprint) { throw 'Existing public page configuration changed unexpectedly.' }
    } else {
        Sql $Database "IF EXISTS (SELECT 1 FROM dbo.PublicInformationPages) THROW 51000, 'Public information migration must not publish or seed synthetic policies.', 1;" | Out-Null
    }
}
# This foundation wrapper must never rewrite actual payment inquiry or resolution evidence.
function AssertInquiryFoundation([string]$Database) {
    Sql $Database @'
IF OBJECT_ID('dbo.PaymentInquiryEvidence','U') IS NULL OR OBJECT_ID('dbo.PaymentReviewResolutions','U') IS NULL THROW 51000, 'Inquiry evidence tables missing.', 1;
IF EXISTS (SELECT 1 FROM dbo.PaymentInquiryEvidence) OR EXISTS (SELECT 1 FROM dbo.PaymentReviewResolutions) THROW 51000, 'Existing inquiry or release evidence requires a separate reviewed migration.', 1;
IF (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.PaymentInquiryEvidence') AND name IN ('CK_PaymentInquiryEvidence_State','CK_PaymentInquiryEvidence_Dates','CK_PaymentInquiryEvidence_Identity') AND is_disabled=0 AND is_not_trusted=0)<>3 OR NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.PaymentReviewResolutions') AND name='CK_PaymentReviewResolutions_Amount' AND is_disabled=0 AND is_not_trusted=0) THROW 51000, 'Inquiry/release constraints missing.', 1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.PaymentInquiryEvidence') AND name IN ('FK_PaymentInquiryEvidence_PaymentAttempts','FK_PaymentInquiryEvidence_AdminUsers') AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0)<>2 OR (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.PaymentReviewResolutions') AND name IN ('FK_PaymentReviewResolutions_Inquiry','FK_PaymentReviewResolutions_AdminUsers') AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0)<>2 THROW 51000, 'Inquiry/release foreign keys missing or unsafe.', 1;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.PaymentInquiryEvidence') AND name='IX_PaymentInquiryEvidence_PaymentAttemptId' AND is_unique=1 AND has_filter=1 AND is_disabled=0) OR NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.PaymentReviewResolutions') AND name='IX_PaymentReviewResolutions_PaymentAttemptId' AND is_unique=1 AND is_disabled=0) THROW 51000, 'Inquiry/release uniqueness missing.', 1;
'@ | Out-Null
}
function AssertFulfillmentFoundation([string]$Database) {
    Sql $Database @"
IF OBJECT_ID('dbo.OrderFulfillmentEvents','U') IS NULL THROW 51000, 'Fulfillment history table missing.', 1;
IF EXISTS (SELECT 1 FROM dbo.OrderFulfillmentEvents) THROW 51000, 'Existing fulfillment history requires separate reviewed upgrade.', 1;
IF (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.OrderFulfillmentEvents') AND name IN ('CK_OrderFulfillmentEvents_Chain','CK_OrderFulfillmentEvents_Details','CK_OrderFulfillmentEvents_Identity') AND is_disabled=0 AND is_not_trusted=0)<>3 THROW 51000, 'Fulfillment constraints missing.', 1;
IF (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id=OBJECT_ID('dbo.OrderFulfillmentEvents') AND name IN ('FK_OrderFulfillmentEvents_Orders','FK_OrderFulfillmentEvents_AdminUsers','FK_OrderFulfillmentEvents_Previous') AND is_disabled=0 AND is_not_trusted=0 AND delete_referential_action=0)<>3 THROW 51000, 'Fulfillment foreign keys missing.', 1;
IF (SELECT COUNT(*) FROM sys.indexes WHERE object_id=OBJECT_ID('dbo.OrderFulfillmentEvents') AND name IN ('IX_OrderFulfillmentEvents_OrderId_Sequence','IX_OrderFulfillmentEvents_OrderId_State') AND is_unique=1 AND is_disabled=0)<>2 THROW 51000, 'Fulfillment unique indices missing.', 1;
"@ | Out-Null
}

function RowCounts([string]$Database) {
    $counts = @{}
    foreach ($row in @(Sql $Database "SELECT s.name AS SchemaName,t.name AS TableName FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id WHERE t.name <> '__EFMigrationsHistory';")) {
        $table = (Ident $row.SchemaName) + '.' + (Ident $row.TableName)
        $counts[$table] = [long](Sql $Database "SELECT COUNT_BIG(*) AS N FROM $table;").N
    }
    $counts
}
function AssertCounts($Before,$After) {
    foreach ($key in $Before.Keys) { if (!$After.ContainsKey($key) -or $Before[$key] -ne $After[$key]) { throw "Row count changed in $key; stop and inspect." } }
}
function AssertHistory([string]$Database) {
    $actual = @(Get-KhatoonMigrationHistory $Database)
    if (($actual -join '|') -ne ($expected -join '|')) { throw "Unexpected migration history in $Database." }
}
function MediaReferences([string]$Database) {
    $rows = @(Sql $Database @'
SELECT FileReference AS Ref FROM dbo.ProductImages WHERE IsActive=1 AND IsArchived=0
UNION SELECT DerivativeReference FROM dbo.ProductImages WHERE IsActive=1 AND IsArchived=0
UNION SELECT ImageReference FROM dbo.Categories WHERE IsActive=1 AND IsArchived=0
UNION SELECT LogoReference FROM dbo.Brands WHERE IsActive=1 AND IsArchived=0;
'@)
    $refs = @($rows | Where-Object { $_.Ref -is [string] -and $_.Ref -cmatch '^[a-f0-9]{32}(-thumb)?\.webp$' } | ForEach-Object { [string]$_.Ref })
    # Category and brand thumbnail paths are derived, not stored separately.
    $meta = @(Sql $Database 'SELECT ImageReference AS Ref FROM dbo.Categories WHERE IsActive=1 AND IsArchived=0 UNION SELECT LogoReference FROM dbo.Brands WHERE IsActive=1 AND IsArchived=0;')
    $refs += @($meta | Where-Object { $_.Ref -is [string] -and $_.Ref -cmatch '^[a-f0-9]{32}\.webp$' } | ForEach-Object { $_.Ref -replace '\.webp$','-thumb.webp' })
    $videos = @(Sql $Database 'SELECT FileReference AS Ref FROM dbo.ProductVideos WHERE IsActive=1 AND IsArchived=0 UNION SELECT PosterReference FROM dbo.ProductVideos WHERE IsActive=1 AND IsArchived=0;')
    $refs += @($videos | Where-Object { $_.Ref -is [string] -and $_.Ref -cmatch '^[a-f0-9]{32}(\.mp4|-poster\.png)$' } | ForEach-Object { Join-Path 'videos' $_.Ref })
    if ($TargetPhase -in @('008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) {
        $logo = @(Sql $Database 'SELECT LogoReference AS Ref FROM dbo.StoreBranding WHERE Id=1;' | Where-Object { $_.Ref -is [string] -and $_.Ref -cmatch '^[a-f0-9]{32}\.webp$' })
        $refs += @($logo | ForEach-Object { [string]$_.Ref; $_.Ref -replace '\.webp$','-thumb.webp' })
    }
    $refs | Sort-Object -Unique
}
# Do not operate on a running Store. This does not terminate any processes.
if (Get-Process -Name Store -ErrorAction SilentlyContinue) { throw 'Stop Store/Visual Studio debugging first.' }
Push-Location $repo
try {
    $env:ASPNETCORE_ENVIRONMENT = 'Production'
    $env:DOTNET_ENVIRONMENT = 'Production'
    $env:Catalog__SeedDemoData = 'false'
    $env:Database__ApplyPendingMigrations = 'false'
    $env:CustomerAuth__Provider = 'Disabled'
    $env:ConnectionStrings__KhatoonEquipmentDb = ConnectionString $main
    if (!(Test-Path (Join-Path $project "Migrations\$targetMigration.cs"))) { throw "Pull the approved phase $TargetPhase branch first." }
    $beforeHistory = @(Get-KhatoonMigrationHistory $main)
    if ($beforeHistory.Count -lt 2 -or $beforeHistory.Count -gt $expected.Count -or ($beforeHistory -join '|') -ne ($expected[0..($beforeHistory.Count-1)] -join '|')) { throw 'Unexpected original database migration history; no changes made.' }
    if ($TargetPhase -in @('008','008C','008D','008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -lt 5) { throw 'Complete phase 007 before promoting phase 008.' }
    Invoke-Dotnet @('restore',$project)
    Invoke-Dotnet @('ef','migrations','has-pending-model-changes','--project',$project,'--startup-project',$project)
    if ($TargetPhase -eq '010DisplayName' -and $beforeHistory.Count -lt 11) { throw 'Complete reviewed 009Social migration before adding customer display names.' }
    if ($TargetPhase -in @('010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -lt 11) { throw 'Complete reviewed 009Social migration before adding customer display names and reviews.' }
    if ($TargetPhase -in @('011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and ($beforeHistory.Count -lt 11 -or $beforeHistory.Count -eq 14)) { throw 'Complete reviewed 009Social migration, or inspect a partially applied payment migration before proceeding.' }
    $minimumPolicyBefore = $null
    if ($TargetPhase -in @('022MinimumOrder','032StockReceipts')) {
        if ($beforeHistory.Count -ge 24) {
            $minimumPolicyBefore = @(Sql $main 'SELECT Id,MinimumOrderQuantity FROM dbo.Products ORDER BY Id;' | ForEach-Object {"$($_.Id):$($_.MinimumOrderQuantity)"}) -join '|'
        } else {
            Sql $main "IF COL_LENGTH('dbo.Products','MinimumOrderQuantity') IS NOT NULL THROW 51000, 'Unexpected minimum-order policy before migration.',1;" | Out-Null
            $minimumPolicyBefore = @(Sql $main 'SELECT Id,1 AS MinimumOrderQuantity FROM dbo.Products ORDER BY Id;' | ForEach-Object {"$($_.Id):$($_.MinimumOrderQuantity)"}) -join '|'
        }
    }
    $before = RowCounts $main
    if ($TargetPhase -in @('012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) {
        if ($beforeHistory.Count -ge 21) { AssertFulfillmentFoundation $main }
        elseif ($before.ContainsKey('[dbo].[OrderFulfillmentEvents]')) { throw 'Unexpected fulfillment history before migration.' }
    }
    if ($TargetPhase -in @('011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) {
        if ($beforeHistory.Count -ge 20) { AssertInquiryFoundation $main }
        elseif ($before.ContainsKey('[dbo].[PaymentInquiryEvidence]') -or $before.ContainsKey('[dbo].[PaymentReviewResolutions]')) { throw 'Unexpected inquiry evidence tables before migration.' }
    }
    if ($TargetPhase -in @('011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) {
        if ($beforeHistory.Count -ge 18) { AssertLiveReviewFoundation $main }
        elseif ($before.ContainsKey('[dbo].[PaymentReviewEvents]')) { throw 'Unexpected review audit table before migration.' }
    }
    if ($TargetPhase -in @('011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) {
        if ($beforeHistory.Count -ge 17) { AssertPayableFoundation $main }
        elseif ($before.ContainsKey('[dbo].[OrderDeliverySnapshots]')) { throw 'Unexpected frozen payable table before the migration.' }
    }
    if ($TargetPhase -in @('011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) {
        if ($beforeHistory.Count -ge 15) { AssertPaymentFoundation $main }
        elseif ($before.ContainsKey('[dbo].[PaymentAttempts]')) { throw 'Unexpected payment table before payment migration; inspect and stop.' }
    }
    $customerFingerprint = $null
    if ($TargetPhase -in @('010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { $customerFingerprint = CustomerFingerprint $main ($beforeHistory.Count -ge 12) }
    $reviewsAlreadyApplied = $beforeHistory.Count -ge 13
    $reviewFingerprint = ''
    if ($TargetPhase -in @('010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) {
        if ($reviewsAlreadyApplied) { $reviewFingerprint = ReviewFingerprint $main; AssertReviewUpgrade $main $true $reviewFingerprint }
        elseif ($before.ContainsKey('[dbo].[ProductReviews]')) { throw 'Unexpected review table before the review migration. Stop and inspect schema.' }
    }
    $deliveryAlreadyApplied = $beforeHistory.Count -ge 16
    $deliveryFingerprint = ''
    if ($TargetPhase -in @('012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) {
        if ($deliveryAlreadyApplied) { $deliveryFingerprint = DeliveryFingerprint $main; AssertDeliveryUpgrade $main $true $deliveryFingerprint }
        elseif ($before.ContainsKey('[dbo].[DeliveryMethods]') -or $before.ContainsKey('[dbo].[DeliveryCoverages]')) { throw 'Unexpected delivery tables before the delivery migration. Stop and inspect schema.' }
    }
    $publicInformationAlreadyApplied = $beforeHistory.Count -ge 19
    $publicInformationFingerprint = ''
    if ($TargetPhase -in @('013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) {
        if ($publicInformationAlreadyApplied) { $publicInformationFingerprint = PublicInformationFingerprint $main; AssertPublicInformationUpgrade $main $true $publicInformationFingerprint }
        elseif ($before.ContainsKey('[dbo].[PublicInformationPages]')) { throw 'Unexpected public information table before migration. Stop and inspect schema.' }
    }
    New-Item -ItemType Directory -Path $backupRoot | Out-Null
    Write-Host "Creating original backup: $backup"
    Sql 'master' ("BACKUP DATABASE " + (Ident $main) + " TO DISK=" + (Literal $backup) + " WITH COPY_ONLY,CHECKSUM;") | Out-Null
    Sql 'master' ("RESTORE VERIFYONLY FROM DISK=" + (Literal $backup) + " WITH CHECKSUM;") | Out-Null
    $files = @(Sql 'master' ("RESTORE FILELISTONLY FROM DISK=" + (Literal $backup) + ';'))
    if ($files.Count -lt 2 -or @($files | Where-Object { $_.Type -notin @('D','L') }).Count -gt 0) { throw 'Unexpected database file layout; use SSMS manual restore.' }
    $moves = @(); $index = 0
    foreach ($file in $files) {
        $index++
        $extension = if ($file.Type -eq 'L') { '.ldf' } elseif ($index -eq 1) { '.mdf' } else { '.ndf' }
        $destination = Join-Path $backupRoot ("Rehearsal_$index" + $extension)
        $moves += 'MOVE ' + (Literal ([string]$file.LogicalName)) + ' TO ' + (Literal $destination)
    }
    # Unique name and files; deliberately no WITH REPLACE.
    Sql 'master' ("RESTORE DATABASE " + (Ident $copy) + " FROM DISK=" + (Literal $backup) + " WITH CHECKSUM,RECOVERY," + ($moves -join ',') + ';') | Out-Null
    AssertCounts $before (RowCounts $copy)
    if ($TargetPhase -in @('010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertCustomerDisplayUpgrade $copy ($beforeHistory.Count -ge 12) $customerFingerprint $false }
    if ($TargetPhase -in @('010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $reviewsAlreadyApplied) { AssertReviewUpgrade $copy $true $reviewFingerprint }
    if ($TargetPhase -in @('012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $deliveryAlreadyApplied) { AssertDeliveryUpgrade $copy $true $deliveryFingerprint }
    if ($TargetPhase -in @('013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $publicInformationAlreadyApplied) { AssertPublicInformationUpgrade $copy $true $publicInformationFingerprint }
    Write-Host "Migrating fresh restored copy: $copy"
    $env:ConnectionStrings__KhatoonEquipmentDb = ConnectionString $copy
    Invoke-Dotnet @('ef','database','update',$targetMigration,'--project',$project,'--startup-project',$project,'--connection',(ConnectionString $copy))
    AssertHistory $copy
    AssertCounts $before (RowCounts $copy)
    if ($TargetPhase -in @('010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertCustomerDisplayUpgrade $copy ($beforeHistory.Count -ge 12) $customerFingerprint $true }
    if ($TargetPhase -in @('008','008C','008D','008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -eq 5) {
        $newCounts = RowCounts $copy
        if (!$newCounts.ContainsKey('[dbo].[Carts]') -or !$newCounts.ContainsKey('[dbo].[CartItems]') -or $newCounts['[dbo].[Carts]'] -ne 0 -or $newCounts['[dbo].[CartItems]'] -ne 0) { throw 'Unexpected new cart rows; stop before original migration.' }
    }
    if ($TargetPhase -in @('008C','008D','008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -lt 7) {
        $addressCounts = RowCounts $copy
        if (!$addressCounts.ContainsKey('[dbo].[CustomerAddresses]') -or $addressCounts['[dbo].[CustomerAddresses]'] -ne 0) { throw 'Unexpected new address rows; inspect original backup.' }
    }
    if ($TargetPhase -in @('008D','008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -lt 8) {
        $orderCounts = RowCounts $copy
        foreach ($orderTable in @('[dbo].[Orders]','[dbo].[OrderItems]','[dbo].[OrderReservations]','[dbo].[OrderSettings]')) {
            if (!$orderCounts.ContainsKey($orderTable) -or $orderCounts[$orderTable] -ne 0) { throw 'Unexpected new order/settings rows; inspect original backup.' }
        }
    }
    if ($TargetPhase -in @('008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -lt 9) {
        $existingOrderCount = if ($before.ContainsKey('[dbo].[Orders]')) { [long]$before['[dbo].[Orders]'] } else { 0L }
        $historyCounts = RowCounts $copy
        if (!$historyCounts.ContainsKey('[dbo].[OrderStatusHistory]') -or $historyCounts['[dbo].[OrderStatusHistory]'] -ne $existingOrderCount) { throw 'Unexpected status history baseline; inspect original backup.' }
        Sql $copy "IF EXISTS (SELECT 1 FROM dbo.OrderStatusHistory h JOIN dbo.Orders o ON h.OrderId=o.Id WHERE h.Actor<>5 OR h.FromStatus IS NOT NULL OR h.ToStatus<>o.Status) OR EXISTS (SELECT 1 FROM dbo.Orders o WHERE (SELECT COUNT(*) FROM dbo.OrderStatusHistory h WHERE h.OrderId=o.Id)<>1) THROW 51000, 'Invalid order history baseline', 1;" | Out-Null
    }
    if ($TargetPhase -in @('008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -lt 10) {
        Sql $copy "IF (SELECT COUNT(*) FROM dbo.StoreBranding)<>1 OR NOT EXISTS (SELECT 1 FROM dbo.StoreBranding WHERE Id=1 AND LogoReference=N'/images/branding/khatoon-logo.webp' AND ModifiedBy IS NULL) THROW 51000, 'Invalid branding baseline', 1;" | Out-Null
    }
    if ($TargetPhase -in @('009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -lt 11) {
        Sql $copy "IF EXISTS (SELECT 1 FROM dbo.StoreBranding WHERE InstagramUrl IS NOT NULL OR WhatsAppUrl IS NOT NULL OR YouTubeUrl IS NOT NULL OR RubikaUrl IS NOT NULL) THROW 51000, 'Invalid social links baseline', 1;" | Out-Null
    }
    if ($TargetPhase -in @('010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertReviewUpgrade $copy $reviewsAlreadyApplied $reviewFingerprint }
    if ($TargetPhase -in @('011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertPaymentFoundation $copy }
    if ($TargetPhase -in @('012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertDeliveryUpgrade $copy $deliveryAlreadyApplied $deliveryFingerprint }
    if ($TargetPhase -in @('011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertPayableFoundation $copy }
    if ($TargetPhase -in @('011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertLiveReviewFoundation $copy }
    if ($TargetPhase -in @('013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertPublicInformationUpgrade $copy $publicInformationAlreadyApplied $publicInformationFingerprint }
    if ($TargetPhase -in @('011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertInquiryFoundation $copy }
    if ($TargetPhase -in @('012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertFulfillmentFoundation $copy }
    if ($TargetPhase -in @('022MinimumOrder','032StockReceipts')) {
        Sql $copy "IF NOT EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.Products') AND name='CK_Products_MinimumOrderQuantity' AND is_disabled=0 AND is_not_trusted=0) OR EXISTS(SELECT 1 FROM dbo.Products WHERE MinimumOrderQuantity<1) THROW 51000, 'Minimum order constraint missing or invalid.',1;" | Out-Null
        $afterMinimum = @(Sql $copy 'SELECT Id,MinimumOrderQuantity FROM dbo.Products ORDER BY Id;' | ForEach-Object {"$($_.Id):$($_.MinimumOrderQuantity)"}) -join '|'
        if ($afterMinimum -cne $minimumPolicyBefore) { throw 'Existing product minimum-order data changed unexpectedly.' }
    }
    if ($TargetPhase -eq '032StockReceipts') {
        Sql $copy "IF OBJECT_ID('dbo.StockPurchaseReceipts','U') IS NULL OR OBJECT_ID('dbo.StockPurchaseReceiptLines','U') IS NULL OR OBJECT_ID('dbo.PostStockPurchaseReceipt','P') IS NULL OR TYPE_ID('dbo.StockPurchaseReceiptInput') IS NULL THROW 51100,'Stock receipt schema missing.',1;" | Out-Null
        if($beforeHistory.Count -lt 25) {
            Sql $copy "IF EXISTS(SELECT 1 FROM dbo.StockPurchaseReceipts) OR EXISTS(SELECT 1 FROM dbo.StockPurchaseReceiptLines) THROW 51100,'Unexpected stock receipt backfill.',1;" | Out-Null
        }
    }
    Sql 'master' ("DBCC CHECKDB (" + (Literal $copy) + ") WITH NO_INFOMSGS, ALL_ERRORMSGS;") | Out-Null
    Write-Host 'Fresh restored copy: migration history, row counts, and CHECKDB passed.'
    # Audit only references actually present in the upgraded original copy, never
    # import arbitrary rehearsal DB records or files that do not belong to main.
    $plan = @(); $missing = @()
    foreach ($ref in @(MediaReferences $copy)) {
        $sources = @($knownMediaRoots | ForEach-Object { Join-Path $_ $ref } | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf })
        if (!$sources.Count) { $missing += $ref; continue }
        $valid = @($sources | Where-Object { (Get-Item -LiteralPath $_).Length -gt 0 -and -not ((Get-Item -LiteralPath $_).Attributes -band [IO.FileAttributes]::ReparsePoint) })
        if (!$valid.Count) { $missing += $ref; continue }
        if (@($valid | ForEach-Object { (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash } | Sort-Object -Unique).Count -ne 1) { throw "Conflicting media copies: $ref" }
        $plan += [PSCustomObject]@{Reference=$ref;Source=$valid[0];Destination=(Join-Path $mediaRoot $ref)}
    }
    Write-Host "Original database referenced media: $($plan.Count) found, $($missing.Count) missing."
    if ($missing.Count) { $missing | ForEach-Object { Write-Warning "Missing media file: $_" } }
    Write-Host "Rehearsal DB: $copy ; Backup: $backup"
    if (!$ApplyToMain) { Write-Host 'Rehearsal only; original database and local application settings unchanged.'; return }
    if ($missing.Count) { throw 'Original database has missing referenced media. Recover these files before applying to main.' }
    if ((@(Get-KhatoonMigrationHistory $main) -join '|') -ne ($beforeHistory -join '|')) { throw 'Original migration history changed during rehearsal.' }
    AssertCounts $before (RowCounts $main)
    if ($TargetPhase -in @('010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertCustomerDisplayUpgrade $main ($beforeHistory.Count -ge 12) $customerFingerprint $false }
    if ($TargetPhase -in @('010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $reviewsAlreadyApplied) { AssertReviewUpgrade $main $true $reviewFingerprint }
    if ($TargetPhase -in @('011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -ge 15) { AssertPaymentFoundation $main }
    if ($TargetPhase -in @('012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $deliveryAlreadyApplied) { AssertDeliveryUpgrade $main $true $deliveryFingerprint }
    if ($TargetPhase -in @('011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -ge 17) { AssertPayableFoundation $main }
    if ($TargetPhase -in @('013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $publicInformationAlreadyApplied) { AssertPublicInformationUpgrade $main $true $publicInformationFingerprint }
    if ($TargetPhase -in @('011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -ge 18) { AssertLiveReviewFoundation $main }
    if ($TargetPhase -in @('011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -ge 20) { AssertInquiryFoundation $main }
    if ($TargetPhase -in @('012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -ge 21) { AssertFulfillmentFoundation $main }
    # Preserve each referenced asset in a separate backup before copying. Never overwrite assets.
    foreach ($entry in $plan) {
        $mediaBackup = Join-Path (Join-Path $backupRoot 'media') $entry.Reference
        New-Item -ItemType Directory -Path (Split-Path -Parent $mediaBackup) -Force | Out-Null
        Copy-Item -LiteralPath $entry.Source -Destination $mediaBackup
        if (!(Test-Path -LiteralPath $entry.Destination)) {
            New-Item -ItemType Directory -Path (Split-Path -Parent $entry.Destination) -Force | Out-Null
            [IO.File]::Copy($mediaBackup,$entry.Destination,$false)
        }
        if ((Get-Item -LiteralPath $entry.Destination).Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected media link: $($entry.Reference)" }
        if ((Get-FileHash -LiteralPath $entry.Destination).Hash -ne (Get-FileHash -LiteralPath $mediaBackup).Hash) { throw "Media copy validation failed: $($entry.Reference)" }
    }
    New-Item -ItemType Directory -Path $mediaRoot -Force | Out-Null
    $env:ConnectionStrings__KhatoonEquipmentDb = ConnectionString $main
    Write-Host 'Applying verified migrations to ORIGINAL LOCAL database (not restoring rehearsal over it).'
    Invoke-Dotnet @('ef','database','update',$targetMigration,'--project',$project,'--startup-project',$project,'--connection',(ConnectionString $main))
    AssertHistory $main
    AssertCounts $before (RowCounts $main)
    if ($TargetPhase -in @('010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertCustomerDisplayUpgrade $main ($beforeHistory.Count -ge 12) $customerFingerprint $true }
    if ($TargetPhase -in @('008','008C','008D','008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -eq 5) {
        $newCounts = RowCounts $main
        if (!$newCounts.ContainsKey('[dbo].[Carts]') -or !$newCounts.ContainsKey('[dbo].[CartItems]') -or $newCounts['[dbo].[Carts]'] -ne 0 -or $newCounts['[dbo].[CartItems]'] -ne 0) { throw 'Unexpected cart table state; inspect the original backup.' }
    }
    if ($TargetPhase -in @('008C','008D','008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -lt 7) {
        $addressCounts = RowCounts $main
        if (!$addressCounts.ContainsKey('[dbo].[CustomerAddresses]') -or $addressCounts['[dbo].[CustomerAddresses]'] -ne 0) { throw 'Unexpected new address rows; inspect original backup.' }
    }
    if ($TargetPhase -in @('008D','008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -lt 8) {
        $orderCounts = RowCounts $main
        foreach ($orderTable in @('[dbo].[Orders]','[dbo].[OrderItems]','[dbo].[OrderReservations]','[dbo].[OrderSettings]')) {
            if (!$orderCounts.ContainsKey($orderTable) -or $orderCounts[$orderTable] -ne 0) { throw 'Unexpected new order/settings rows; inspect original backup.' }
        }
    }
    if ($TargetPhase -in @('008E','008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -lt 9) {
        $existingOrderCount = if ($before.ContainsKey('[dbo].[Orders]')) { [long]$before['[dbo].[Orders]'] } else { 0L }
        $historyCounts = RowCounts $main
        if (!$historyCounts.ContainsKey('[dbo].[OrderStatusHistory]') -or $historyCounts['[dbo].[OrderStatusHistory]'] -ne $existingOrderCount) { throw 'Unexpected status history baseline; inspect original backup.' }
        Sql $main "IF EXISTS (SELECT 1 FROM dbo.OrderStatusHistory h JOIN dbo.Orders o ON h.OrderId=o.Id WHERE h.Actor<>5 OR h.FromStatus IS NOT NULL OR h.ToStatus<>o.Status) OR EXISTS (SELECT 1 FROM dbo.Orders o WHERE (SELECT COUNT(*) FROM dbo.OrderStatusHistory h WHERE h.OrderId=o.Id)<>1) THROW 51000, 'Invalid order history baseline', 1;" | Out-Null
    }
    if ($TargetPhase -in @('008Branding','009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -lt 10) {
        Sql $main "IF (SELECT COUNT(*) FROM dbo.StoreBranding)<>1 OR NOT EXISTS (SELECT 1 FROM dbo.StoreBranding WHERE Id=1 AND LogoReference=N'/images/branding/khatoon-logo.webp' AND ModifiedBy IS NULL) THROW 51000, 'Invalid branding baseline', 1;" | Out-Null
    }
    if ($TargetPhase -in @('009Social','010DisplayName','010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts') -and $beforeHistory.Count -lt 11) {
        Sql $main "IF EXISTS (SELECT 1 FROM dbo.StoreBranding WHERE InstagramUrl IS NOT NULL OR WhatsAppUrl IS NOT NULL OR YouTubeUrl IS NOT NULL OR RubikaUrl IS NOT NULL) THROW 51000, 'Invalid social links baseline', 1;" | Out-Null
    }
    if ($TargetPhase -in @('010Reviews','011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertReviewUpgrade $main $reviewsAlreadyApplied $reviewFingerprint }
    if ($TargetPhase -in @('011PaymentFoundation','012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertPaymentFoundation $main }
    if ($TargetPhase -in @('012Delivery','011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertDeliveryUpgrade $main $deliveryAlreadyApplied $deliveryFingerprint }
    if ($TargetPhase -in @('011Payable','011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertPayableFoundation $main }
    if ($TargetPhase -in @('011ReviewEvidence','013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertLiveReviewFoundation $main }
    if ($TargetPhase -in @('013PublicInformation','011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertPublicInformationUpgrade $main $publicInformationAlreadyApplied $publicInformationFingerprint }
    if ($TargetPhase -in @('011InquiryEvidence','012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertInquiryFoundation $main }
    if ($TargetPhase -in @('012Fulfillment','016Zibal','017Integrity','022MinimumOrder','032StockReceipts')) { AssertFulfillmentFoundation $main }
    if ($TargetPhase -in @('022MinimumOrder','032StockReceipts')) {
        Sql $main "IF NOT EXISTS(SELECT 1 FROM sys.check_constraints WHERE parent_object_id=OBJECT_ID('dbo.Products') AND name='CK_Products_MinimumOrderQuantity' AND is_disabled=0 AND is_not_trusted=0) OR EXISTS(SELECT 1 FROM dbo.Products WHERE MinimumOrderQuantity<1) THROW 51000, 'Minimum order constraint missing or invalid.',1;" | Out-Null
        $afterMinimum = @(Sql $main 'SELECT Id,MinimumOrderQuantity FROM dbo.Products ORDER BY Id;' | ForEach-Object {"$($_.Id):$($_.MinimumOrderQuantity)"}) -join '|'
        if ($afterMinimum -cne $minimumPolicyBefore) { throw 'Existing product minimum-order data changed unexpectedly.' }
    }
    if ($TargetPhase -eq '032StockReceipts') {
        Sql $main "IF OBJECT_ID('dbo.StockPurchaseReceipts','U') IS NULL OR OBJECT_ID('dbo.StockPurchaseReceiptLines','U') IS NULL OR OBJECT_ID('dbo.PostStockPurchaseReceipt','P') IS NULL OR TYPE_ID('dbo.StockPurchaseReceiptInput') IS NULL THROW 51100,'Stock receipt schema missing.',1;" | Out-Null
        if($beforeHistory.Count -lt 25) {
            Sql $main "IF EXISTS(SELECT 1 FROM dbo.StockPurchaseReceipts) OR EXISTS(SELECT 1 FROM dbo.StockPurchaseReceiptLines) THROW 51100,'Unexpected stock receipt backfill.',1;" | Out-Null
        }
    }
    Sql 'master' ("DBCC CHECKDB (" + (Literal $main) + ") WITH NO_INFOMSGS, ALL_ERRORMSGS;") | Out-Null
    # Machine-specific settings belong to local user secrets, never the tracked repo.
    Invoke-Dotnet @('user-secrets','set','ConnectionStrings:KhatoonEquipmentDb',(ConnectionString $main),'--project',$project)
    Invoke-Dotnet @('user-secrets','set','Media:StoragePath',$mediaRoot,'--project',$project)
    Invoke-Dotnet @('user-secrets','set','Catalog:SeedDemoData','false','--project',$project)
    Invoke-Dotnet @('user-secrets','set','Database:ApplyPendingMigrations','false','--project',$project)
    Invoke-Dotnet @('user-secrets','set','CustomerAuth:Provider','Disabled','--project',$project)
    Write-Host "SUCCESS: $main upgraded; persistent media: $mediaRoot"
    Write-Host 'Close Visual Studio and reopen normally (not from a terminal with rehearsal environment variables). OTP SMS remains disabled until real provider setup.'
} finally { Pop-Location }

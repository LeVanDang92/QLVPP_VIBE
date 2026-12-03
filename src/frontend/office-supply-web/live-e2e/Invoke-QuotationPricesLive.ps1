$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
Push-Location $root
$server = $null
$db = $null
try {
    $env:Path = "$root\.local\dotnet;$root\.local\node-v24.22.3-win-x64;$env:Path"
    $env:DOTNET_CLI_HOME = Join-Path $root '.local/dotnet-home'
    if (Test-Path '.local/playwright') { $env:PLAYWRIGHT_BROWSERS_PATH = Join-Path $root '.local/playwright' }
    $publish = Join-Path $root '.local/s54-http'
    $assets = Join-Path $root 'src/frontend/office-supply-web/dist/office-supply-web/browser'
    if (!(Test-Path "$assets/index.html")) { throw 'Build Angular before running the live suite.' }
    dotnet publish src/backend/OfficeSupply.Api -c Release --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false -o $publish
    if ($LASTEXITCODE) { throw 'API publish failed.' }
    New-Item -ItemType Directory -Path "$publish/wwwroot" -Force | Out-Null
    Copy-Item -Path "$assets/*" -Destination "$publish/wwwroot" -Recurse -Force
    $instance = 'QLVPP_S54_' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $catalog = 'QLVPP_S54_' + [Guid]::NewGuid().ToString('N').Substring(0, 10) + '_Browser'
    $target = "(localdb)\$instance"
    $migration = '.local/s54-clean.sql'
    dotnet tool run dotnet-ef migrations script 0 20261202014004_AddPurchaseAllocations --idempotent --project src/backend/OfficeSupply.Persistence --startup-project src/backend/OfficeSupply.Api --no-build --configuration Release --output $migration
    if ($LASTEXITCODE) { throw 'Unable to generate the isolated migration script.' }
    sqllocaldb create $instance 13.0
    if ($LASTEXITCODE) { throw 'Unable to create SQL Server 2016 LocalDB.' }
    sqllocaldb start $instance
    if ($LASTEXITCODE) { throw 'Unable to start SQL Server 2016 LocalDB.' }
    sqlcmd -S $target -d master -E -I -b -Q "CREATE DATABASE [$catalog]; ALTER DATABASE [$catalog] SET COMPATIBILITY_LEVEL=130;"
    if ($LASTEXITCODE) { throw 'Unable to create browser fixture catalog.' }
    sqlcmd -S $target -d $catalog -E -I -b -f 65001 -i $migration *> .local/s54-fixture-schema.log
    if ($LASTEXITCODE) { throw 'Unable to migrate browser fixture catalog.' }

    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_URLS = 'https://localhost:17549'
    $env:QLVPP_S54_LIVE_URL = $env:ASPNETCORE_URLS
    $env:ConnectionStrings__DefaultConnection = "Server=$target;Database=$catalog;Integrated Security=True;Encrypt=False;Connect Timeout=15;"
    $env:EmailConfiguration__EnableDelivery = 'false'
    $env:QLVPP_S54_SERVER = $target
    $env:QLVPP_S54_CATALOG = $catalog

    $accounts = @{ BUYER='PURCHASINGSTAFF'; READER='ACCOUNTANT'; ADMIN='SYSTEMADMIN' }
    $db = [Data.SqlClient.SqlConnection]::new($env:ConnectionStrings__DefaultConnection)
    $db.Open()
    if ($db.Database -cne $catalog -or $catalog -notmatch '^QLVPP_S54_[a-f0-9]{10}_Browser$') { throw 'Unexpected fixture target.' }
    $sql = $db.CreateCommand()
    foreach ($account in @('BUYER','READER','ADMIN')) {
        $user = 's54-' + $account.ToLowerInvariant()
        $password = 'Aa1!' + [Guid]::NewGuid().ToString('N')
        $env:QLVPP_BOOTSTRAP_ADMIN_PASSWORD = $password
        [Environment]::SetEnvironmentVariable("QLVPP_S54_$account", $user)
        [Environment]::SetEnvironmentVariable("QLVPP_S54_${account}_FIRST", $password)
        [Environment]::SetEnvironmentVariable("QLVPP_S54_${account}_NEXT", ('Aa1!' + [Guid]::NewGuid().ToString('N')))
        Push-Location $publish
        try {
            dotnet OfficeSupply.Api.dll provision-admin $catalog $user "$user@example.test"
            if ($LASTEXITCODE) { throw 'Unable to provision test login.' }
        } finally { Pop-Location }
        if ($account -eq 'ADMIN') { continue }
        $sql.Parameters.Clear()
        [void]$sql.Parameters.Add('@user',[Data.SqlDbType]::NVarChar,256)
        [void]$sql.Parameters.Add('@role',[Data.SqlDbType]::NVarChar,256)
        $sql.Parameters['@user'].Value = $user.ToUpperInvariant()
        $sql.Parameters['@role'].Value = $accounts[$account]
        $sql.CommandText = @'
DECLARE @id uniqueidentifier=(SELECT Id FROM [identity].Users WHERE NormalizedUserName=@user);
DECLARE @roleId uniqueidentifier=(SELECT Id FROM [identity].Roles WHERE NormalizedName=@role);
DELETE [identity].UserRoles WHERE UserId=@id;
INSERT [identity].UserRoles(UserId,RoleId) VALUES(@id,@roleId);
'@
        [void]$sql.ExecuteNonQuery()
    }
    $env:QLVPP_BOOTSTRAP_ADMIN_PASSWORD = $null
    $sql.CommandText = @'
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @now datetimeoffset=SYSUTCDATETIME(), @supplier uniqueidentifier=NEWID(), @category uniqueidentifier=NEWID(), @product uniqueidentifier=NEWID();
DECLARE @unit uniqueidentifier=(SELECT Id FROM catalog.UnitsOfMeasure WHERE Code=N'PCS');
DECLARE @today date=CONVERT(date,SWITCHOFFSET(SYSDATETIMEOFFSET(),'+07:00'));
INSERT supplier.Suppliers(Id,Code,Name,IsActive,CreatedAt) VALUES(@supplier,N'S54-SUP',N'S54 Fixture Supplier',1,@now);
INSERT catalog.Categories(Id,Code,Name,IsActive,CreatedAt) VALUES(@category,N'S54-CAT',N'S54 Fixture Category',1,@now);
INSERT catalog.Products(Id,Code,Name,CategoryId,UnitOfMeasureId,MinimumStockLevel,IsActive,CreatedAt)
 VALUES(@product,N'S54-PROD',N'S54 Fixture Product',@category,@unit,0,1,@now);
INSERT supplier.Quotations(Id,Number,SupplierId,Status,Currency,ValidUntil,CreatedAt)
SELECT NEWID(),N'QTN-FIXTURE-'+CONVERT(nvarchar(10),n),@supplier,N'Draft','VND',DATEADD(day,20,@today),@now
FROM (SELECT TOP (25) ROW_NUMBER() OVER(ORDER BY object_id) AS n FROM sys.all_objects) seed;
COMMIT;
'@
    [void]$sql.ExecuteNonQuery()
    $server = Start-Process -FilePath dotnet -ArgumentList 'OfficeSupply.Api.dll' -WorkingDirectory $publish -WindowStyle Hidden -PassThru -RedirectStandardOutput "$publish/s54-live.log" -RedirectStandardError "$publish/s54-live.err"
    $ready = $false
    foreach ($attempt in 1..30) {
        curl.exe -k -f -s 'https://localhost:17549/health/ready' -o NUL
        if ($LASTEXITCODE -eq 0) { $ready = $true; break }
        if ($server.HasExited) { break }
        Start-Sleep -Milliseconds 250
    }
    if (!$ready) { throw 'Local API did not become ready.' }
    $document = curl.exe -k -f -s 'https://localhost:17549/openapi/v1.json' | ConvertFrom-Json
    if ($LASTEXITCODE -or !$document.paths) { throw 'Unable to read actual OpenAPI.' }
    foreach ($route in @('/api/v1/quotations','/api/v1/quotations/{id}','/api/v1/supplier-prices')) {
        if (!$document.paths.$route.get) { throw "OpenAPI GET missing: $route" }
    }
    $specs = @{ '/api/v1/quotations'=@('Idempotency-Key','X-XSRF-TOKEN'); '/api/v1/supplier-prices'=@('Idempotency-Key','X-XSRF-TOKEN') }
    foreach ($action in @('submit','accept','reject','cancel')) { $specs["/api/v1/quotations/{id}/$action"]=@('If-Match','Idempotency-Key','X-XSRF-TOKEN') }
    foreach ($path in $specs.Keys) {
        $headers = @($document.paths.$path.post.parameters | Where-Object { $_.in -eq 'header' -and $_.required } | ForEach-Object name)
        foreach ($name in $specs[$path]) { if ($headers -notcontains $name) { throw "OpenAPI missing $name on $path" } }
    }
    'Actual quotation and price OpenAPI routes and write headers verified.'
    Push-Location (Join-Path $root 'src/frontend/office-supply-web')
    try {
        npm exec -- playwright test --config=playwright.quotation-prices.config.ts
        if ($LASTEXITCODE) { throw 'Browser-to-API suite failed.' }
    } finally { Pop-Location }
    $sql.CommandText = @'
DECLARE @today date=CONVERT(date,SWITCHOFFSET(SYSDATETIMEOFFSET(),'+07:00'));
SELECT CASE WHEN
 (SELECT COUNT(*) FROM supplier.Quotations WHERE Status=N'Accepted')=1
 AND (SELECT COUNT(*) FROM supplier.Quotations WHERE Status=N'Rejected')=1
 AND (SELECT COUNT(*) FROM supplier.Quotations WHERE Status=N'Cancelled')=1
 AND (SELECT COUNT(*) FROM supplier.QuotationItems i JOIN supplier.Quotations q ON i.QuotationId=q.Id
     WHERE q.Status=N'Accepted' AND i.Quantity=2.345 AND i.UnitPrice=100.0001)=1
 AND (SELECT COUNT(*) FROM supplier.SupplierProductPrices)=2
 AND EXISTS(SELECT 1 FROM supplier.SupplierProductPrices WHERE UnitPrice=88.1234 AND EffectiveFrom=@today AND EffectiveTo=DATEADD(day,2,@today))
 AND EXISTS(SELECT 1 FROM supplier.SupplierProductPrices p JOIN supplier.QuotationItems i ON p.QuotationItemId=i.Id
     WHERE p.UnitPrice=100.0001 AND p.EffectiveFrom=DATEADD(day,2,@today) AND p.EffectiveTo IS NULL)
 AND (SELECT COUNT(*) FROM [system].AuditLogs WHERE Action=N'supplier-price.create')=2
 AND (SELECT COUNT(*) FROM [system].IdempotencyRecords WHERE Operation=N'supplier-price.create')=2
 AND (SELECT COUNT(*) FROM notification.OutboxMessages WHERE Type=N'supplier-price.changed')=1
 AND NOT EXISTS(SELECT 1 FROM inventory.StockMovements)
 AND NOT EXISTS(SELECT 1 FROM inventory.StockBalances)
 AND NOT EXISTS(SELECT 1 FROM procurement.PurchaseOrders)
 AND NOT EXISTS(SELECT 1 FROM procurement.PurchaseOrderItems)
 AND NOT EXISTS(SELECT 1 FROM procurement.PurchaseAllocations)
 THEN 1 ELSE 0 END;
'@
    if ($sql.ExecuteScalar() -ne 1) { throw 'Persisted SQL results differ from the browser workflow.' }
    'SQL verified accepted quotation, exact quantities and prices, two intervals, no duplicate effects, one price-change outbox event and no stock or PO effects.'
} finally {
    if ($server -and !$server.HasExited) { Stop-Process -Id $server.Id }
    if ($db) { $db.Dispose() }
    Pop-Location
}

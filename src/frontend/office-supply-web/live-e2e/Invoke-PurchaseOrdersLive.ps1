$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
Push-Location $root
$server = $null
$db = $null
try {
    $env:Path = "$root\.local\dotnet;$root\.local\node-v24.22.3-win-x64;$env:Path"
    $env:DOTNET_CLI_HOME = Join-Path $root '.local/dotnet-home'
    if (Test-Path '.local/playwright') { $env:PLAYWRIGHT_BROWSERS_PATH = Join-Path $root '.local/playwright' }
    $publish = Join-Path $root '.local/s59-http'
    $assets = Join-Path $root 'src/frontend/office-supply-web/dist/office-supply-web/browser'
    if (!(Test-Path "$assets/index.html")) { throw 'Build Angular before running this suite.' }
    dotnet publish src/backend/OfficeSupply.Api -c Release --no-restore -o $publish
    if ($LASTEXITCODE) { throw 'API publish failed.' }
    New-Item -ItemType Directory -Path "$publish/wwwroot" -Force | Out-Null
    Copy-Item -Path "$assets/*" -Destination "$publish/wwwroot" -Recurse -Force
    $instance = 'QLVPP_S59_' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $catalog = 'QLVPP_S59_' + [Guid]::NewGuid().ToString('N').Substring(0, 10) + '_Browser'
    $target = "(localdb)\$instance"
    $migration = '.local/s59-clean.sql'
    dotnet tool run dotnet-ef migrations script 0 20261202014004_AddPurchaseAllocations --idempotent --project src/backend/OfficeSupply.Persistence --startup-project src/backend/OfficeSupply.Api --no-build --configuration Release --output $migration
    if ($LASTEXITCODE) { throw 'Migration script generation failed.' }
    sqllocaldb create $instance 13.0
    if ($LASTEXITCODE) { throw 'SQL Server 2016 LocalDB creation failed.' }
    sqllocaldb start $instance
    if ($LASTEXITCODE) { throw 'SQL Server 2016 LocalDB start failed.' }
    sqlcmd -S $target -d master -E -I -b -Q "CREATE DATABASE [$catalog]; ALTER DATABASE [$catalog] SET COMPATIBILITY_LEVEL=130;"
    if ($LASTEXITCODE) { throw 'Test catalog creation failed.' }
    sqlcmd -S $target -d $catalog -E -I -b -f 65001 -i $migration *> .local/s59-fixture-schema.log
    if ($LASTEXITCODE) { throw 'Test catalog migration failed.' }
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_URLS = 'https://localhost:17559'
    $env:QLVPP_S59_LIVE_URL = $env:ASPNETCORE_URLS
    $env:QLVPP_S59_SERVER = $target
    $env:QLVPP_S59_CATALOG = $catalog
    $env:ConnectionStrings__DefaultConnection = "Server=$target;Database=$catalog;Integrated Security=True;Encrypt=False;Connect Timeout=15;"
    $env:EmailConfiguration__EnableDelivery = 'false'
    $db = [Data.SqlClient.SqlConnection]::new($env:ConnectionStrings__DefaultConnection)
    $db.Open()
    if ($db.Database -cne $catalog -or $catalog -notmatch '^QLVPP_S59_[a-f0-9]{10}_Browser$') { throw 'Unexpected test target.' }
    $sql = $db.CreateCommand()
    $accounts = [ordered]@{ BUYER='PURCHASINGSTAFF'; BUYER2='PURCHASINGSTAFF'; READER='ACCOUNTANT'; WAREHOUSE='WAREHOUSESTAFF'; ADMIN='SYSTEMADMIN' }
    foreach ($account in $accounts.Keys) {
        $user = 's59-' + $account.ToLowerInvariant()
        $password = 'Aa1!' + [Guid]::NewGuid().ToString('N')
        $env:QLVPP_BOOTSTRAP_ADMIN_PASSWORD = $password
        [Environment]::SetEnvironmentVariable("QLVPP_S59_$account",$user)
        [Environment]::SetEnvironmentVariable("QLVPP_S59_${account}_FIRST",$password)
        [Environment]::SetEnvironmentVariable("QLVPP_S59_${account}_NEXT",('Aa1!'+[Guid]::NewGuid().ToString('N')))
        Push-Location $publish
        try {
            dotnet OfficeSupply.Api.dll provision-admin $catalog $user "$user@example.test"
            if ($LASTEXITCODE) { throw 'Test account provisioning failed.' }
        } finally { Pop-Location }
        if ($account -eq 'ADMIN') { continue }
        $sql.Parameters.Clear()
        [void]$sql.Parameters.AddWithValue('@user',$user.ToUpperInvariant())
        [void]$sql.Parameters.AddWithValue('@role',$accounts[$account])
        $sql.CommandText = @'
DECLARE @id uniqueidentifier=(SELECT Id FROM [identity].Users WHERE NormalizedUserName=@user);
DELETE [identity].UserRoles WHERE UserId=@id;
INSERT [identity].UserRoles(UserId,RoleId) SELECT @id,Id FROM [identity].Roles WHERE NormalizedName=@role;
'@
        [void]$sql.ExecuteNonQuery()
    }
    $env:QLVPP_BOOTSTRAP_ADMIN_PASSWORD = $null
    $sql.CommandText = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'purchase-orders-fixture.sql') -Raw
    [void]$sql.ExecuteNonQuery()
    $server = Start-Process -FilePath dotnet -ArgumentList 'OfficeSupply.Api.dll' -WorkingDirectory $publish -WindowStyle Hidden -PassThru -RedirectStandardOutput "$publish/s59-live.log" -RedirectStandardError "$publish/s59-live.err"
    $ready = $false
    foreach ($attempt in 1..40) {
        curl.exe -k -f -s 'https://localhost:17559/health/ready' -o NUL
        if ($LASTEXITCODE -eq 0) { $ready = $true; break }
        if ($server.HasExited) { break }
        Start-Sleep -Milliseconds 300
    }
    if (!$ready) { throw 'Local HTTPS API did not become ready.' }
    $document = curl.exe -k -f -s 'https://localhost:17559/openapi/v1.json' | ConvertFrom-Json
    $expect = @{
        '/api/v1/purchase-orders'=@('post','X-XSRF-TOKEN','Idempotency-Key')
        '/api/v1/purchase-orders/{id}'=@('put','X-XSRF-TOKEN','If-Match')
        '/api/v1/purchase-orders/{id}/confirm'=@('post','X-XSRF-TOKEN','Idempotency-Key','If-Match')
        '/api/v1/purchase-orders/{id}/cancel'=@('post','X-XSRF-TOKEN','Idempotency-Key','If-Match')
    }
    foreach ($route in $expect.Keys) {
        $method=$expect[$route][0]
        $headers=@($document.paths.$route.$method.parameters | Where-Object { $_.in -eq 'header' -and $_.required } | ForEach-Object name)
        foreach ($name in ($expect[$route] | Select-Object -Skip 1)) {
            if ($headers -notcontains $name) { throw "OpenAPI is missing $name for $route" }
        }
    }
    if ($document.paths.'/api/v1/purchase-orders/{id}/vendor-list'.get.responses.'200'.content.'text/csv'.schema.format -ne 'binary') {
        throw 'OpenAPI vendor export is missing the binary CSV response.'
    }
    'Actual OpenAPI confirms PO write headers and vendor CSV.'
    Push-Location (Join-Path $root 'src/frontend/office-supply-web')
    try {
        npm exec -- playwright test --config=playwright.purchase-orders.config.ts
        if ($LASTEXITCODE) { throw 'Purchase-order live suite failed.' }
    } finally { Pop-Location }
    $sql.CommandText = @'
SELECT CASE WHEN
  EXISTS(SELECT 1 FROM procurement.PurchaseOrders WHERE Status=N'Cancelled' AND OrderedAt IS NOT NULL)
  AND NOT EXISTS (SELECT 1 FROM procurement.PurchaseAllocations a
    JOIN procurement.PurchaseOrderItems i ON i.Id=a.PurchaseOrderItemId
    JOIN procurement.PurchaseOrders p ON i.PurchaseOrderId=p.Id
    WHERE p.Status=N'Cancelled' AND p.OrderedAt IS NOT NULL AND (a.ReceivedQuantity<>0 OR a.CancelledQuantity<>a.Quantity))
  AND EXISTS(SELECT 1 FROM inventory.StockBalances WHERE OnHand=25 AND Reserved=0)
  AND (SELECT COUNT(*) FROM inventory.StockMovements)=1
  THEN 1 ELSE 0 END;
'@
    if ($sql.ExecuteScalar() -ne 1) { throw 'Persisted PO history or inventory differs from the browser expectations.' }
    'SQL verified cancelled confirmed order history, closed allocations and unchanged stock.'
    $transaction = $db.BeginTransaction([System.Data.IsolationLevel]::Serializable)
    try {
        $sql.Transaction = $transaction
        foreach ($file in @('reconcile-purchasing.sql','reconcile-inventory.sql')) {
            $sql.CommandText = Get-Content -LiteralPath (Join-Path $PSScriptRoot $file) -Raw
            if ($sql.ExecuteScalar() -ne 0) { throw "Reconciliation reported violations in $file." }
            "SQL reconciliation passed: $file"
        }
        $transaction.Commit()
    } finally { $transaction.Dispose() }
} finally {
    if ($server -and !$server.HasExited) { Stop-Process -Id $server.Id }
    if ($db) { $db.Dispose() }
    Pop-Location
}

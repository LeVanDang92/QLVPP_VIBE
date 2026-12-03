$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
Push-Location $root
$server = $null
$db = $null
try {
    $localDotnet = Join-Path $root '.local/dotnet'
    $localNode = Join-Path $root '.local/node-v24.22.3-win-x64'
    if (Test-Path "$localDotnet/dotnet.exe") { $env:Path = "$localDotnet;$env:Path" }
    if (Test-Path "$localNode/node.exe") { $env:Path = "$localNode;$env:Path" }
    if (Test-Path '.local/playwright') { $env:PLAYWRIGHT_BROWSERS_PATH = Join-Path $root '.local/playwright' }
    $env:DOTNET_CLI_HOME = Join-Path $root '.local/dotnet-home'
    $publish = Join-Path $root '.local/s48-http'
    $assets = Join-Path $root 'src/frontend/office-supply-web/dist/office-supply-web/browser'
    if (!(Test-Path "$assets/index.html") -or !(Test-Path "$publish/OfficeSupply.Api.dll")) {
        throw 'Build Angular and publish the API into .local/s48-http before running the live suite.'
    }
    New-Item -ItemType Directory -Path "$publish/wwwroot" -Force | Out-Null
    Copy-Item -Path "$assets/*" -Destination "$publish/wwwroot" -Recurse -Force
    $instance = 'QLVPP_S48_' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $catalog = 'QLVPP_S48_' + [Guid]::NewGuid().ToString('N').Substring(0, 10) + '_Browser'
    $target = "(localdb)\$instance"
    $migration = '.local/s48-clean.sql'
    dotnet tool run dotnet-ef migrations script 0 20261201061816_AddStockReservations --idempotent --project src/backend/OfficeSupply.Persistence --startup-project src/backend/OfficeSupply.Api --no-build --output $migration
    if ($LASTEXITCODE) { throw 'Unable to generate the isolated migration script.' }
    sqllocaldb create $instance 13.0
    if ($LASTEXITCODE) { throw 'Unable to create SQL Server 2016 LocalDB instance.' }
    sqllocaldb start $instance
    if ($LASTEXITCODE) { throw 'Unable to start SQL Server 2016 LocalDB.' }
    sqlcmd -S $target -d master -E -I -b -Q "CREATE DATABASE [$catalog]; ALTER DATABASE [$catalog] SET COMPATIBILITY_LEVEL=130;"
    if ($LASTEXITCODE) { throw 'Unable to create the browser fixture catalog.' }
    sqlcmd -S $target -d $catalog -E -I -b -f 65001 -i $migration *> .local/s48-fixture-schema.log
    if ($LASTEXITCODE) { throw 'Unable to migrate the isolated catalog. See .local/s48-fixture-schema.log.' }

    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_URLS = 'https://localhost:17498'
    $env:QLVPP_S48_LIVE_URL = $env:ASPNETCORE_URLS
    $env:ConnectionStrings__DefaultConnection = "Server=$target;Database=$catalog;Integrated Security=True;Encrypt=False;Connect Timeout=15;"
    $env:EmailConfiguration__EnableDelivery = 'false'
    $env:QLVPP_S48_BUYER = 's48-buyer-' + [Guid]::NewGuid().ToString('N')
    $env:QLVPP_S48_ADMIN = 's48-admin-' + [Guid]::NewGuid().ToString('N')
    $env:QLVPP_S48_BUYER_FIRST = [Guid]::NewGuid().ToString('N')
    $env:QLVPP_S48_BUYER_NEXT = [Guid]::NewGuid().ToString('N')
    $env:QLVPP_S48_ADMIN_FIRST = [Guid]::NewGuid().ToString('N')
    $env:QLVPP_S48_ADMIN_NEXT = [Guid]::NewGuid().ToString('N')
    $env:QLVPP_S48_ITEM_ID = [Guid]::NewGuid().ToString('D')
    $env:QLVPP_S48_LOCALDB = $target
    $env:QLVPP_S48_CATALOG = $catalog

    $db = [Data.SqlClient.SqlConnection]::new($env:ConnectionStrings__DefaultConnection)
    $db.Open()
    if ($db.Database -cne $catalog -or $catalog -notmatch '^QLVPP_S48_[a-f0-9]{10}_Browser$') {
        throw 'Unexpected browser fixture database.'
    }
    $sql = $db.CreateCommand()
    [void]$sql.Parameters.Add('@buyer', [Data.SqlDbType]::NVarChar, 256)
    [void]$sql.Parameters.Add('@admin', [Data.SqlDbType]::NVarChar, 256)
    [void]$sql.Parameters.Add('@item', [Data.SqlDbType]::UniqueIdentifier)
    $sql.Parameters['@buyer'].Value = $env:QLVPP_S48_BUYER.ToUpperInvariant()
    $sql.Parameters['@admin'].Value = $env:QLVPP_S48_ADMIN.ToUpperInvariant()
    $sql.Parameters['@item'].Value = [Guid]$env:QLVPP_S48_ITEM_ID

    function Provision([string]$user, [string]$temporaryPassword) {
        $env:QLVPP_BOOTSTRAP_ADMIN_PASSWORD = $temporaryPassword
        Push-Location $publish
        try {
            dotnet OfficeSupply.Api.dll provision-admin $catalog $user "$user@example.test"
            if ($LASTEXITCODE) { throw 'Unable to provision test login.' }
        } finally { Pop-Location }
    }

    Provision $env:QLVPP_S48_BUYER $env:QLVPP_S48_BUYER_FIRST
    $sql.CommandText = @'
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @userId uniqueidentifier = (SELECT Id FROM [identity].Users WHERE NormalizedUserName=@buyer);
DECLARE @roleId uniqueidentifier = (SELECT Id FROM [identity].Roles WHERE NormalizedName=N'PURCHASINGSTAFF');
DELETE FROM [identity].UserRoles WHERE UserId=@userId;
INSERT [identity].UserRoles(UserId,RoleId) VALUES(@userId,@roleId);
COMMIT;
'@
    [void]$sql.ExecuteNonQuery()
    Provision $env:QLVPP_S48_ADMIN $env:QLVPP_S48_ADMIN_FIRST
    $env:QLVPP_BOOTSTRAP_ADMIN_PASSWORD = $null

    $sql.CommandText = @'
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @now datetimeoffset='2035-12-01T00:00:00+00:00';
DECLARE @buyerId uniqueidentifier=(SELECT Id FROM [identity].Users WHERE NormalizedUserName=@buyer);
DECLARE @adminId uniqueidentifier=(SELECT Id FROM [identity].Users WHERE NormalizedUserName=@admin);
DECLARE @warehouse uniqueidentifier=(SELECT Id FROM inventory.Warehouses WHERE IsActive=1 AND DepartmentId IS NULL);
DECLARE @unit uniqueidentifier=(SELECT Id FROM catalog.UnitsOfMeasure WHERE Code=N'PCS');
DECLARE @department uniqueidentifier=NEWID(), @category uniqueidentifier=NEWID(), @cycle uniqueidentifier=NEWID(), @request uniqueidentifier=NEWID();
DECLARE @products TABLE (Sequence int, Id uniqueidentifier, Code nvarchar(50));
INSERT @products
SELECT n,NEWID(),N'S48-P'+RIGHT(N'00'+CONVERT(varchar(3),n),2) FROM
  (SELECT TOP (27) ROW_NUMBER() OVER(ORDER BY object_id)-1 AS n FROM sys.all_objects) s;
INSERT organization.Departments(Id,Code,Name,IsActive,CreatedAt) VALUES(@department,N'S48-DEPT',N'S48 Fixture Department',1,@now);
DECLARE @buyerEmployee uniqueidentifier=NEWID(), @adminEmployee uniqueidentifier=NEWID(), @approverRole uniqueidentifier=NEWID();
INSERT organization.Employees(Id,Code,Name,Email,DepartmentId,IsActive,CreatedAt) VALUES
 (@buyerEmployee,N'S48-STAFF',N'S48 Staff',N's48-staff@example.test',@department,1,@now),
 (@adminEmployee,N'S48-MANAGER',N'S48 Manager',N's48-manager@example.test',@department,1,@now);
UPDATE [identity].Users SET EmployeeId=@buyerEmployee WHERE Id=@buyerId;
UPDATE [identity].Users SET EmployeeId=@adminEmployee WHERE Id=@adminId;
INSERT [identity].UserRoles(UserId,RoleId)
 SELECT @buyerId,Id FROM [identity].Roles WHERE NormalizedName=N'DEPARTMENTSTAFF'
 UNION ALL SELECT @adminId,Id FROM [identity].Roles WHERE NormalizedName=N'DEPARTMENTMANAGER';
INSERT [identity].Roles(Id,Name,NormalizedName,CreatedAt) VALUES(@approverRole,N'S48 Approver Scope',N'S48 APPROVER SCOPE',@now);
INSERT [identity].RolePermissions(RoleId,PermissionId,Scope)
 SELECT @approverRole,Id,N'Department' FROM [identity].Permissions WHERE [Key]=N'requisitions.approve';
INSERT [identity].UserRoles(UserId,RoleId) VALUES(@adminId,@approverRole);
INSERT organization.DepartmentManagers(DepartmentId,UserId) VALUES(@department,@adminId);
INSERT catalog.Categories(Id,Code,Name,IsActive,CreatedAt) VALUES(@category,N'S48-CAT',N'S48 Fixture Category',1,@now);
INSERT catalog.Products(Id,Code,Name,CategoryId,UnitOfMeasureId,MinimumStockLevel,IsActive,CreatedAt)
 SELECT Id,Code,Code+N' Fixture',@category,@unit,0,1,@now FROM @products;
INSERT procurement.OrderCycles(Id,Code,DeadlineAt,Status,CreatedAt,CreatedBy)
 VALUES(@cycle,N'2098-08',DATEADD(day,1,@now),N'Closed',@now,@buyerId);
INSERT procurement.OrderCycles(Id,Code,DeadlineAt,Status,CreatedAt,CreatedBy)
 VALUES(NEWID(),N'2098-09',DATEADD(day,2,SYSUTCDATETIME()),N'Open',SYSUTCDATETIME(),@buyerId);
INSERT procurement.Requisitions(Id,Number,CycleId,DepartmentId,RequestedBy,AssignedApproverId,Status,SubmittedAt,CreatedAt,CreatedBy)
 VALUES(@request,N'S48-APPROVED',@cycle,@department,@buyerId,@adminId,N'Approved',@now,@now,@buyerId);
INSERT procurement.RequisitionItems(Id,RequisitionId,ProductId,UnitOfMeasureId,Quantity,CreatedAt,CreatedBy)
 SELECT CASE WHEN Sequence=0 THEN @item ELSE NEWID() END,@request,Id,@unit,10,@now,@buyerId FROM @products;
DECLARE @product uniqueidentifier=(SELECT Id FROM @products WHERE Sequence=0);
INSERT inventory.StockMovements(Id,WarehouseId,ProductId,MovementType,QuantityDelta,OccurredAt,SourceType,SourceId,SourceItemId,Leg,CreatedAt,CreatedBy)
 VALUES(NEWID(),@warehouse,@product,N'Receipt',10,@now,N'GoodsReceipt',NEWID(),NEWID(),N'Single',@now,@buyerId);
INSERT inventory.StockBalances(WarehouseId,ProductId,OnHand,Reserved,CreatedAt,CreatedBy)
 VALUES(@warehouse,@product,10,0,@now,@buyerId);
COMMIT;
'@
    [void]$sql.ExecuteNonQuery()
    $server = Start-Process -FilePath dotnet -ArgumentList 'OfficeSupply.Api.dll' -WorkingDirectory $publish -WindowStyle Hidden -PassThru -RedirectStandardOutput "$publish/s48-live.log" -RedirectStandardError "$publish/s48-live.err"
    $ready = $false
    foreach ($attempt in 1..30) {
        curl.exe -k -f -s 'https://localhost:17498/health/ready' -o NUL
        if ($LASTEXITCODE -eq 0) { $ready = $true; break }
        if ($server.HasExited) { break }
        Start-Sleep -Milliseconds 250
    }
    if (!$ready) { throw 'Local API did not become ready.' }
    $document = curl.exe -k -f -s 'https://localhost:17498/openapi/v1.json' | ConvertFrom-Json
    if ($LASTEXITCODE -or !$document.paths) { throw 'Unable to read OpenAPI from the isolated API.' }
    $consolidation = '/api/v1/consolidations'
    foreach ($path in @('/api/v1/stock-balances', '/api/v1/stock-movements', '/api/v1/stock-balances/options',
        "$consolidation/shortages", "$consolidation/shortages/options", "$consolidation/requisition-items/{id}/reservations")) {
        if (!$document.paths.$path.get) { throw "Missing OpenAPI GET $path." }
    }
    foreach ($path in @("$consolidation/reservations", "$consolidation/reservations/{id}/release")) {
        $headers = @($document.paths.$path.post.parameters | Where-Object { $_.in -eq 'header' -and $_.required } | ForEach-Object { $_.name })
        if ($headers -notcontains 'Idempotency-Key' -or $headers -notcontains 'X-XSRF-TOKEN' -or
            ($path.EndsWith('/release') -and $headers -notcontains 'If-Match')) { throw "OpenAPI mutation header mismatch on $path." }
    }
    'OpenAPI inventory and consolidation routes and required mutation headers verified.'
    Push-Location (Join-Path $root 'src/frontend/office-supply-web')
    try {
        npx playwright test --config=playwright.consolidation.config.ts
        if ($LASTEXITCODE) { throw 'Browser-to-API suite failed.' }
    } finally { Pop-Location }
    $verification = $db.BeginTransaction([Data.IsolationLevel]::Serializable)
    $sql.Transaction = $verification
    $sql.CommandText = @'
DECLARE @actualItem uniqueidentifier, @requisition uniqueidentifier;
SELECT @actualItem=i.Id, @requisition=r.Id FROM procurement.RequisitionItems i
JOIN procurement.Requisitions r ON r.Id=i.RequisitionId
JOIN procurement.OrderCycles c ON c.Id=r.CycleId
JOIN catalog.Products p ON p.Id=i.ProductId
WHERE c.Code=N'2098-09' AND p.Code=N'S48-P00';
SELECT CASE WHEN
    (SELECT COUNT(*) FROM inventory.StockReservations WHERE RequisitionItemId=@actualItem AND ConsumedQuantity=0 AND Quantity=ReleasedQuantity)=2
    AND (SELECT SUM(Quantity) FROM inventory.StockReservations WHERE RequisitionItemId=@actualItem)=3.500
    AND EXISTS (SELECT 1 FROM inventory.StockBalances b JOIN procurement.RequisitionItems i ON i.ProductId=b.ProductId WHERE i.Id=@actualItem AND b.OnHand=10 AND b.Reserved=0)
    AND (SELECT COUNT(*) FROM inventory.StockMovements m JOIN procurement.RequisitionItems i ON i.ProductId=m.ProductId WHERE i.Id=@actualItem)=1
    AND (SELECT COUNT(*) FROM [system].AuditLogs WHERE Action=N'consolidations.reservations.create')=2
    AND (SELECT COUNT(*) FROM [system].AuditLogs WHERE Action=N'consolidations.reservations.release' AND NULLIF(Reason,N'') IS NOT NULL)=2
    AND (SELECT COUNT(*) FROM [system].IdempotencyRecords WHERE Operation LIKE N'consolidations.reservations.%')=4
    AND EXISTS (SELECT 1 FROM procurement.Requisitions WHERE Id=@requisition AND Status=N'Approved')
    AND (SELECT COUNT(*) FROM procurement.ApprovalActions WHERE RequisitionId=@requisition AND ToStatus IN (N'PendingApproval',N'Approved'))=2
    AND (SELECT COUNT(*) FROM notification.OutboxMessages o JOIN procurement.ApprovalActions a
        ON TRY_CONVERT(uniqueidentifier, JSON_VALUE(o.Payload,'$.occurrenceId'))=a.Id
        WHERE a.RequisitionId=@requisition AND
            ((a.ToStatus=N'PendingApproval' AND o.Type=N'requisition.submitted'
                AND TRY_CONVERT(uniqueidentifier, JSON_VALUE(o.Payload,'$.recipientUserId'))=(SELECT Id FROM [identity].Users WHERE NormalizedUserName=@admin))
             OR (a.ToStatus=N'Approved' AND o.Type=N'requisition.approved'
                AND TRY_CONVERT(uniqueidentifier, JSON_VALUE(o.Payload,'$.recipientUserId'))=(SELECT Id FROM [identity].Users WHERE NormalizedUserName=@buyer))))=2
    AND (SELECT COUNT(*) FROM notification.OutboxMessages)=2
THEN 1 ELSE 0 END;
'@
    if ($sql.ExecuteScalar() -ne 1) { throw 'Committed SQL fixture state differs from expected browser results.' }
    $sql.CommandText = Get-Content -Raw (Join-Path $PSScriptRoot 'reconcile-inventory.sql')
    if ($sql.ExecuteScalar() -ne 0) { throw 'Inventory reconciliation found inconsistencies.' }
    $verification.Commit()
    "SQL verification passed on $($catalog): two approval actions, two recipient outbox records, two retained releases, four idempotency records, and zero inventory reconciliation violations."
} finally {
    if ($server -and !$server.HasExited) { Stop-Process -Id $server.Id }
    if ($db) { $db.Dispose() }
    Pop-Location
}

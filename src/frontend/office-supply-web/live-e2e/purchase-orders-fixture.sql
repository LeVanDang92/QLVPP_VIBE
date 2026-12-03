SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @now datetimeoffset=SYSUTCDATETIME(), @today date=CONVERT(date,SWITCHOFFSET(SYSDATETIMEOFFSET(),'+07:00'));
DECLARE @buyer uniqueidentifier=(SELECT Id FROM [identity].Users WHERE NormalizedUserName=N'S59-BUYER');
DECLARE @manager uniqueidentifier=(SELECT Id FROM [identity].Users WHERE NormalizedUserName=N'S59-ADMIN');
DECLARE @warehouseUser uniqueidentifier=(SELECT Id FROM [identity].Users WHERE NormalizedUserName=N'S59-WAREHOUSE');
DECLARE @warehouse uniqueidentifier=(SELECT Id FROM inventory.Warehouses WHERE IsActive=1 AND DepartmentId IS NULL);
DECLARE @unit uniqueidentifier=(SELECT Id FROM catalog.UnitsOfMeasure WHERE Code=N'PCS');
DECLARE @supplier uniqueidentifier=NEWID(), @supplierB uniqueidentifier=NEWID(), @category uniqueidentifier=NEWID(),
        @product uniqueidentifier=NEWID(), @otherProduct uniqueidentifier=NEWID(), @cycle uniqueidentifier=NEWID(),
        @deptA uniqueidentifier=NEWID(), @deptB uniqueidentifier=NEWID(), @reqB uniqueidentifier=NEWID(),
        @quoteB uniqueidentifier=NEWID();
INSERT [identity].UserWarehouseAssignments(UserId,WarehouseId) VALUES(@warehouseUser,@warehouse);
INSERT supplier.Suppliers(Id,Code,Name,IsActive,CreatedAt) VALUES
 (@supplier,N'S59-SUP-A',N'S59 Supplier A',1,@now),(@supplierB,N'S59-SUP-B',N'S59 Supplier B',1,@now);
INSERT catalog.Categories(Id,Code,Name,IsActive,CreatedAt) VALUES(@category,N'S59-CAT',N'S59 Category',1,@now);
INSERT catalog.Products(Id,Code,Name,CategoryId,UnitOfMeasureId,MinimumStockLevel,IsActive,CreatedAt) VALUES
 (@product,N'S59-PROD-A',N'S59 Paper',@category,@unit,0,1,@now),
 (@otherProduct,N'S59-PROD-B',N'S59 Pencil',@category,@unit,0,1,@now);
INSERT organization.Departments(Id,Code,Name,IsActive,CreatedAt) VALUES
 (@deptA,N'S59-A',N'S59 Department A',1,@now),(@deptB,N'S59-B',N'S59 Department B',1,@now);
DECLARE @buyerEmployee uniqueidentifier=NEWID(), @managerEmployee uniqueidentifier=NEWID(), @scopeRole uniqueidentifier=NEWID();
INSERT organization.Employees(Id,Code,Name,Email,DepartmentId,IsActive,CreatedAt) VALUES
 (@buyerEmployee,N'S511-BUYER',N'S511 Buyer',N's511-staff@example.test',@deptA,1,@now),
 (@managerEmployee,N'S511-MANAGER',N'S511 Manager',N's511-manager@example.test',@deptA,1,@now);
UPDATE [identity].Users SET EmployeeId=@buyerEmployee WHERE Id=@buyer;
UPDATE [identity].Users SET EmployeeId=@managerEmployee WHERE Id=@manager;
INSERT [identity].UserRoles(UserId,RoleId)
 SELECT @buyer,Id FROM [identity].Roles WHERE NormalizedName=N'DEPARTMENTSTAFF'
 UNION ALL SELECT @manager,Id FROM [identity].Roles WHERE NormalizedName=N'DEPARTMENTMANAGER';
INSERT [identity].Roles(Id,Name,NormalizedName,CreatedAt)
 VALUES(@scopeRole,N'S511 Approval Department',N'S511 APPROVAL DEPARTMENT',@now);
INSERT [identity].RolePermissions(RoleId,PermissionId,Scope)
 SELECT @scopeRole,Id,N'Department' FROM [identity].Permissions WHERE [Key]=N'requisitions.approve';
INSERT [identity].UserRoles(UserId,RoleId) VALUES(@manager,@scopeRole);
INSERT organization.DepartmentManagers(DepartmentId,UserId) VALUES(@deptA,@manager);
INSERT procurement.OrderCycles(Id,Code,DeadlineAt,Status,CreatedAt,CreatedBy)
 VALUES(@cycle,N'2099-01',DATEADD(day,1,@now),N'Open',@now,@buyer);
INSERT procurement.Requisitions(Id,Number,CycleId,DepartmentId,RequestedBy,AssignedApproverId,Status,SubmittedAt,CreatedAt,CreatedBy) VALUES
 (@reqB,N'S59-REQ-B',@cycle,@deptB,@buyer,@manager,N'Approved',@now,@now,@buyer);
INSERT procurement.RequisitionItems(Id,RequisitionId,ProductId,UnitOfMeasureId,Quantity,CreatedAt,CreatedBy) VALUES
 (NEWID(),@reqB,@product,@unit,9,@now,@buyer),
 (NEWID(),@reqB,@otherProduct,@unit,7,@now,@buyer);
INSERT supplier.Quotations(Id,Number,SupplierId,Status,Currency,ValidUntil,CreatedAt) VALUES
 (@quoteB,N'QTN-S59-B',@supplierB,N'Accepted','VND',DATEADD(day,20,@today),@now);
INSERT supplier.QuotationItems(Id,QuotationId,ProductId,UnitOfMeasureId,Quantity,UnitPrice,CreatedAt) VALUES
 (NEWID(),@quoteB,@otherProduct,@unit,1,77.2222,@now);
INSERT supplier.SupplierProductPrices(Id,SupplierId,ProductId,QuotationItemId,Currency,UnitPrice,EffectiveFrom,CreatedAt) VALUES
 (NEWID(),@supplier,@product,NULL,N'VND',100.0001,DATEADD(day,-1,@today),@now),
 (NEWID(),@supplierB,@otherProduct,NULL,N'VND',70.2222,DATEADD(day,-1,@today),@now);
INSERT inventory.StockMovements(Id,WarehouseId,ProductId,MovementType,QuantityDelta,OccurredAt,SourceType,SourceId,SourceItemId,Leg,CreatedAt,CreatedBy)
 VALUES(NEWID(),@warehouse,@product,N'Receipt',25,@now,N'GoodsReceipt',NEWID(),NEWID(),N'Single',@now,@buyer);
INSERT inventory.StockBalances(WarehouseId,ProductId,OnHand,Reserved,CreatedAt,CreatedBy)
 VALUES(@warehouse,@product,25,0,@now,@buyer);
COMMIT;

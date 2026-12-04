-- Run only against the explicitly authorized local warehouse_db. All test rows and
-- stock changes are rolled back; SQL Server identity values may still advance.
:ON ERROR EXIT
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'warehouse_db' THROW 51000, 'Incorrect database.', 1;

DECLARE @admin int = (SELECT MIN(id) FROM dbo.users WHERE role = 'ADMIN' AND status = 'ACTIVE');
DECLARE @manager int = (SELECT MIN(id) FROM dbo.users WHERE role = 'MANAGER' AND status = 'ACTIVE');
DECLARE @employee int = (SELECT MIN(id) FROM dbo.users WHERE role = 'EMPLOYEE' AND status = 'ACTIVE');
DECLARE @supplier int = (SELECT MIN(id) FROM dbo.suppliers WHERE status = 'ACTIVE');
DECLARE @product int = (SELECT MIN(p.id) FROM dbo.products p JOIN dbo.inventory i ON i.product_id = p.id WHERE p.status = 'ACTIVE' AND i.quantity BETWEEN 1 AND 1000000000);
IF @admin IS NULL OR @manager IS NULL OR @employee IS NULL OR @supplier IS NULL OR @product IS NULL
    THROW 51001, 'Required active test references not available.', 1;

DECLARE @id int, @before int, @code varchar(30), @error int;
BEGIN TRY
    BEGIN TRAN;
    SELECT @before = quantity FROM dbo.inventory WITH (UPDLOCK, HOLDLOCK) WHERE product_id = @product;
    SET @code = 'TEST-' + LEFT(REPLACE(CONVERT(varchar(36), NEWID()), '-', ''), 25);
    INSERT dbo.import_orders(code, supplier_id, created_by, import_date, status) VALUES (@code, @supplier, @employee, CAST(GETDATE() AS date), 'DRAFT');
    SET @id = SCOPE_IDENTITY();
    INSERT dbo.import_order_details(import_order_id, product_id, quantity, unit_price, manufacturing_date, expiry_date)
        VALUES (@id, @product, 1, 1, '2025-01-01', '2099-01-01');
    EXEC dbo.sp_submit_import_order @id, @employee;
    EXEC dbo.sp_approve_import_order @id, @admin;
    IF NOT EXISTS (SELECT 1 FROM dbo.import_orders WHERE id=@id AND status='APPROVED' AND approved_by=@admin) THROW 51002, 'Import approval failed.', 1;
    IF (SELECT quantity FROM dbo.inventory WHERE product_id=@product) <> @before + 1 THROW 51003, 'Import stock incorrect.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.stock_movements WHERE reference_type='IMPORT_ORDER' AND reference_id=@id AND quantity=1) THROW 51004, 'Import movement missing.', 1;
    ROLLBACK;
    PRINT 'PASS: Admin approves import, increases stock and records movement; rolled back.';

    BEGIN TRAN;
    SELECT @before = quantity FROM dbo.inventory WITH (UPDLOCK, HOLDLOCK) WHERE product_id = @product;
    SET @code = 'TEST-' + LEFT(REPLACE(CONVERT(varchar(36), NEWID()), '-', ''), 25);
    INSERT dbo.export_orders(code, type, destination, export_date, created_by, status) VALUES (@code, 'DELIVERY', N'Test', CAST(GETDATE() AS date), @employee, 'DRAFT');
    SET @id = SCOPE_IDENTITY();
    INSERT dbo.export_order_details(export_order_id, product_id, quantity, unit_price) VALUES (@id, @product, 1, 1);
    EXEC dbo.sp_submit_export_order @id, @employee;
    EXEC dbo.sp_approve_export_order @id, @manager;
    IF NOT EXISTS (SELECT 1 FROM dbo.export_orders WHERE id=@id AND status='APPROVED' AND approved_by=@manager) THROW 51005, 'Export approval failed.', 1;
    IF (SELECT quantity FROM dbo.inventory WHERE product_id=@product) <> @before - 1 THROW 51006, 'Export stock incorrect.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.stock_movements WHERE reference_type='EXPORT_ORDER' AND reference_id=@id AND quantity=-1) THROW 51007, 'Export movement missing.', 1;
    ROLLBACK;
    PRINT 'PASS: Manager approves export, decreases stock and records movement; rolled back.';

    SET @error = 0;
    BEGIN TRY
        EXEC dbo.sp_approve_export_order -1, @employee;
    END TRY
    BEGIN CATCH
        SET @error = ERROR_NUMBER();
    END CATCH;
    IF @error <> 50001 THROW 51008, 'Employee was not rejected.', 1;
    PRINT 'PASS: Employee approval rejected.';

    BEGIN TRAN;
    SELECT @before = quantity FROM dbo.inventory WITH (UPDLOCK, HOLDLOCK) WHERE product_id = @product;
    SET @code = 'TEST-' + LEFT(REPLACE(CONVERT(varchar(36), NEWID()), '-', ''), 25);
    INSERT dbo.export_orders(code, type, destination, export_date, created_by, status) VALUES (@code, 'DELIVERY', N'Test', CAST(GETDATE() AS date), @employee, 'DRAFT');
    SET @id = SCOPE_IDENTITY();
    INSERT dbo.export_order_details(export_order_id, product_id, quantity, unit_price) VALUES (@id, @product, 1, 1);
    EXEC dbo.sp_submit_export_order @id, @employee;
    UPDATE dbo.inventory SET quantity = 0 WHERE product_id = @product;
    SET @error = 0;
    BEGIN TRY
        EXEC dbo.sp_approve_export_order @id, @manager;
    END TRY
    BEGIN CATCH
        SET @error = ERROR_NUMBER();
    END CATCH;
    IF @error <> 50032 THROW 51009, 'Insufficient stock was not rejected.', 1;
    IF @@TRANCOUNT <> 0 THROW 51010, 'Failed approval did not roll back transaction.', 1;
    IF EXISTS (SELECT 1 FROM dbo.export_orders WHERE id=@id) OR (SELECT quantity FROM dbo.inventory WHERE product_id=@product) <> @before
        THROW 51011, 'Insufficient stock test left changes.', 1;
    PRINT 'PASS: insufficient stock rejects export and rolls back changes.';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK;
    THROW;
END CATCH;

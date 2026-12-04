-- Test data and updates are rolled back; SQL Server identity values may advance.
:ON ERROR EXIT
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'warehouse_db' THROW 51000, 'Incorrect database.', 1;
DECLARE @manager int = (SELECT MIN(id) FROM dbo.users WHERE role='MANAGER' AND status='ACTIVE');
DECLARE @employee int = (SELECT MIN(id) FROM dbo.users WHERE role='EMPLOYEE' AND status='ACTIVE');
DECLARE @supplier int = (SELECT MIN(id) FROM dbo.suppliers WHERE status='ACTIVE');
DECLARE @product int = (SELECT MIN(p.id) FROM dbo.products p JOIN dbo.inventory i ON i.product_id=p.id WHERE p.status='ACTIVE' AND i.quantity >= 2);
IF @manager IS NULL OR @employee IS NULL OR @supplier IS NULL OR @product IS NULL THROW 51001, 'Test references unavailable.', 1;
DECLARE @id int, @code varchar(30), @error int;
BEGIN TRY
    BEGIN TRAN;
    SET @code = 'TEST-' + LEFT(REPLACE(CONVERT(varchar(36), NEWID()), '-', ''), 25);
    INSERT dbo.import_orders(code,supplier_id,created_by,import_date,status) VALUES(@code,@supplier,@employee,CAST(GETDATE() AS date),'DRAFT');
    SET @id = SCOPE_IDENTITY();
    INSERT dbo.import_order_details(import_order_id,product_id,quantity,unit_price,manufacturing_date,expiry_date) VALUES(@id,@product,1,1,'2025-01-01','2099-01-01');
    EXEC dbo.sp_submit_import_order @id,@employee;
    EXEC dbo.sp_reject_order 'IMPORT_ORDER',@id,@manager,N'Test';
    IF NOT EXISTS (SELECT 1 FROM dbo.import_orders WHERE id=@id AND status='REJECTED' AND rejection_reason=N'Test') THROW 51008, 'Import rejection reason missing.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.status_history WHERE document_type='IMPORT_ORDER' AND document_id=@id AND old_status='PENDING' AND new_status='REJECTED' AND reason=N'Test' AND changed_by=@manager) THROW 51009, 'Import rejection history missing.', 1;
    EXEC dbo.sp_reopen_order 'IMPORT_ORDER',@id,@employee;
    IF NOT EXISTS (SELECT 1 FROM dbo.status_history WHERE document_type='IMPORT_ORDER' AND document_id=@id AND old_status='REJECTED' AND new_status='DRAFT' AND changed_by=@employee) THROW 51002, 'Import history missing.', 1;
    UPDATE dbo.import_order_details SET quantity=2 WHERE import_order_id=@id;
    EXEC dbo.sp_submit_import_order @id,@employee;
    IF NOT EXISTS (SELECT 1 FROM dbo.import_orders WHERE id=@id AND status='PENDING') THROW 51003, 'Import resubmit failed.', 1;
    ROLLBACK;
    PRINT 'PASS: rejected import reopens, edits and resubmits; history recorded.';

    BEGIN TRAN;
    SET @code = 'TEST-' + LEFT(REPLACE(CONVERT(varchar(36), NEWID()), '-', ''), 25);
    INSERT dbo.export_orders(code,type,destination,export_date,created_by,status) VALUES(@code,'DELIVERY',N'Test',CAST(GETDATE() AS date),@employee,'DRAFT');
    SET @id = SCOPE_IDENTITY();
    INSERT dbo.export_order_details(export_order_id,product_id,quantity,unit_price) VALUES(@id,@product,1,1);
    EXEC dbo.sp_submit_export_order @id,@employee;
    EXEC dbo.sp_reject_order 'EXPORT_ORDER',@id,@manager,N'Test';
    IF NOT EXISTS (SELECT 1 FROM dbo.export_orders WHERE id=@id AND status='REJECTED' AND rejection_reason=N'Test') THROW 51010, 'Export rejection reason missing.', 1;
    IF NOT EXISTS (SELECT 1 FROM dbo.status_history WHERE document_type='EXPORT_ORDER' AND document_id=@id AND old_status='PENDING' AND new_status='REJECTED' AND reason=N'Test' AND changed_by=@manager) THROW 51011, 'Export rejection history missing.', 1;
    EXEC dbo.sp_reopen_order 'EXPORT_ORDER',@id,@employee;
    IF NOT EXISTS (SELECT 1 FROM dbo.status_history WHERE document_type='EXPORT_ORDER' AND document_id=@id AND old_status='REJECTED' AND new_status='DRAFT' AND changed_by=@employee) THROW 51004, 'Export history missing.', 1;
    UPDATE dbo.export_order_details SET quantity=2 WHERE export_order_id=@id;
    EXEC dbo.sp_submit_export_order @id,@employee;
    IF NOT EXISTS (SELECT 1 FROM dbo.export_orders WHERE id=@id AND status='PENDING') THROW 51005, 'Export resubmit failed.', 1;
    ROLLBACK;
    PRINT 'PASS: rejected export reopens, edits and resubmits; history recorded.';

    BEGIN TRAN;
    SET @code = 'TEST-' + LEFT(REPLACE(CONVERT(varchar(36), NEWID()), '-', ''), 25);
    INSERT dbo.import_orders(code,supplier_id,created_by,import_date,status) VALUES(@code,@supplier,@employee,CAST(GETDATE() AS date),'DRAFT');
    SET @id = SCOPE_IDENTITY();
    SET @error=0;
    BEGIN TRY
        EXEC dbo.sp_reopen_order 'IMPORT_ORDER',@id,@employee;
    END TRY
    BEGIN CATCH
        SET @error=ERROR_NUMBER();
    END CATCH;
    IF @error <> 50052 OR @@TRANCOUNT <> 0 THROW 51006, 'Non-rejected reopen was not rejected.', 1;
    IF EXISTS (SELECT 1 FROM dbo.import_orders WHERE id=@id) THROW 51007, 'Test order was not rolled back.', 1;
    PRINT 'PASS: non-rejected order cannot reopen.';

    SET @error=0;
    BEGIN TRY
        EXEC dbo.sp_reject_order 'IMPORT_ORDER',-1,@manager,N'   ';
    END TRY
    BEGIN CATCH
        SET @error=ERROR_NUMBER();
    END CATCH;
    IF @error <> 50048 THROW 51012, 'Blank reason was not rejected.', 1;
    SET @error=0;
    BEGIN TRY
        EXEC dbo.sp_reject_order 'EXPORT_ORDER',-1,@employee,N'Test';
    END TRY
    BEGIN CATCH
        SET @error=ERROR_NUMBER();
    END CATCH;
    IF @error <> 50001 THROW 51013, 'Employee rejection was not forbidden.', 1;
    PRINT 'PASS: blank rejection reason and employee rejection rejected.';

    BEGIN TRAN;
    SET @code = 'TEST-' + LEFT(REPLACE(CONVERT(varchar(36), NEWID()), '-', ''), 25);
    INSERT dbo.import_orders(code,supplier_id,created_by,import_date,status) VALUES(@code,@supplier,@employee,CAST(GETDATE() AS date),'DRAFT');
    SET @id = SCOPE_IDENTITY();
    SET @error=0;
    BEGIN TRY
        EXEC dbo.sp_reject_order 'IMPORT_ORDER',@id,@manager,N'Test';
    END TRY
    BEGIN CATCH
        SET @error=ERROR_NUMBER();
    END CATCH;
    IF @error <> 50051 OR @@TRANCOUNT <> 0 THROW 51014, 'Non-pending order rejection was not refused.', 1;
    IF EXISTS (SELECT 1 FROM dbo.import_orders WHERE id=@id) THROW 51015, 'Test order was not rolled back.', 1;
    PRINT 'PASS: non-pending order cannot be rejected.';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK;
    THROW;
END CATCH;

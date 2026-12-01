-- WarehouseManagement: create OR upgrade, SQL Server 2022 or newer.
-- One file for all team members. Stop the app and back up existing data before running.
-- New/empty database: create the complete schema. Existing database: apply MVC upgrades.
-- No row data or server logins included. Existing business/session data is preserved.
-- sqlcmd -S . -E -b -i warehouse_db_sqlserver.sql
-- SSMS: enable Query > SQLCMD Mode before executing (required for fail-fast behavior).
:ON ERROR EXIT
USE [master];
GO
IF DB_ID(N'warehouse_db') IS NULL
    EXEC(N'CREATE DATABASE [warehouse_db] COLLATE Vietnamese_CI_AS');
GO
USE [warehouse_db];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;

BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dbo.users', N'U') IS NULL
    BEGIN
        IF EXISTS (SELECT 1 FROM sys.objects WHERE is_ms_shipped = 0
                   AND type IN ('U','V','P','FN','IF','TF','TT','TR','D','C'))
            THROW 50202, 'Database is partially initialized. Review existing objects before continuing.', 1;
        -- Fresh-install batches run separately because CREATE VIEW/FUNCTION/TRIGGER
        -- must start their own batch. This branch is skipped on existing databases.
        EXEC sys.sp_executesql N'CREATE TYPE [dbo].[StockDeltaTable] AS TABLE(
	[product_id] [int] NOT NULL,
	[delta] [int] NOT NULL,
	PRIMARY KEY CLUSTERED
(
	[product_id] ASC
)WITH (IGNORE_DUP_KEY = OFF)
)';
        EXEC sys.sp_executesql N'-- Giờ hiện tại theo GMT+7 (NFR-08), độc lập múi giờ của máy chủ
CREATE FUNCTION dbo.fn_now()
RETURNS DATETIME2(0)
AS
BEGIN
    RETURN CAST(SYSDATETIMEOFFSET() AT TIME ZONE N''SE Asia Standard Time'' AS DATETIME2(0));
END';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[categories](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](100) COLLATE Vietnamese_CI_AS NOT NULL,
	[status] [varchar](10) COLLATE Vietnamese_CI_AS NOT NULL,
 CONSTRAINT [pk_categories] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF),
 CONSTRAINT [uq_categories_name] UNIQUE NONCLUSTERED
(
	[name] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[units](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](50) COLLATE Vietnamese_CI_AS NOT NULL,
	[status] [varchar](10) COLLATE Vietnamese_CI_AS NOT NULL,
 CONSTRAINT [pk_units] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF),
 CONSTRAINT [uq_units_name] UNIQUE NONCLUSTERED
(
	[name] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[products](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[sku] [varchar](50) COLLATE Vietnamese_CI_AS NOT NULL,
	[barcode] [varchar](50) COLLATE Vietnamese_CI_AS NULL,
	[name] [nvarchar](200) COLLATE Vietnamese_CI_AS NOT NULL,
	[category_id] [int] NOT NULL,
	[unit_id] [int] NOT NULL,
	[cost_price] [decimal](15, 2) NOT NULL,
	[export_price] [decimal](15, 2) NOT NULL,
	[minimum_stock] [int] NOT NULL,
	[has_expiry] [bit] NOT NULL,
	[status] [varchar](10) COLLATE Vietnamese_CI_AS NOT NULL,
	[created_at] [datetime2](0) NOT NULL,
 CONSTRAINT [pk_products] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF),
 CONSTRAINT [uq_products_sku] UNIQUE NONCLUSTERED
(
	[sku] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[inventory](
	[product_id] [int] NOT NULL,
	[quantity] [int] NOT NULL,
	[updated_at] [datetime2](0) NOT NULL,
 CONSTRAINT [pk_inventory] PRIMARY KEY CLUSTERED
(
	[product_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'/* #####################################################################
   5. VIEW
   ##################################################################### */

-- FR9.1, FR9.2, FR11.2: tồn kho theo sản phẩm (kèm nhóm hàng, giá trị tồn)
CREATE   VIEW dbo.v_inventory_status AS
SELECT p.id            AS product_id,
       p.sku,
       p.barcode,
       p.name          AS product_name,
       c.id            AS category_id,
       c.name          AS category_name,
       u.name          AS unit_name,
       p.status        AS product_status,
       i.quantity,
       p.minimum_stock,
       CAST(CASE WHEN i.quantity <= p.minimum_stock THEN 1 ELSE 0 END AS BIT) AS is_low_stock,
       p.cost_price,
       CAST(i.quantity AS DECIMAL(18,2)) * p.cost_price AS stock_value,
       i.updated_at
  FROM dbo.products p
  JOIN dbo.inventory  i ON i.product_id = p.id
  JOIN dbo.categories c ON c.id = p.category_id
  JOIN dbo.units      u ON u.id = p.unit_id;';
        EXEC sys.sp_executesql N'-- FR9.3: cảnh báo tồn thấp
CREATE   VIEW dbo.v_low_stock_alerts AS
SELECT *
  FROM dbo.v_inventory_status
 WHERE product_status = ''ACTIVE''
   AND quantity <= minimum_stock;';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[import_orders](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[code] [varchar](30) COLLATE Vietnamese_CI_AS NOT NULL,
	[supplier_id] [int] NOT NULL,
	[created_by] [int] NOT NULL,
	[approved_by] [int] NULL,
	[import_date] [date] NOT NULL,
	[status] [varchar](10) COLLATE Vietnamese_CI_AS NOT NULL,
	[rejection_reason] [nvarchar](500) COLLATE Vietnamese_CI_AS NULL,
	[created_at] [datetime2](0) NOT NULL,
 CONSTRAINT [pk_import_orders] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF),
 CONSTRAINT [uq_import_orders_code] UNIQUE NONCLUSTERED
(
	[code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[import_order_details](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[import_order_id] [int] NOT NULL,
	[product_id] [int] NOT NULL,
	[quantity] [int] NOT NULL,
	[unit_price] [decimal](15, 2) NOT NULL,
	[manufacturing_date] [date] NULL,
	[expiry_date] [date] NULL,
 CONSTRAINT [pk_import_order_details] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'-- FR9.4, FR9.5: cảnh báo HSD dựa trên dòng nhập ĐÃ DUYỆT của sản phẩm has_expiry còn tồn > 0.
--   days_to_expiry < 0 -> đã hết hạn. Ngưỡng "sắp hết hạn" lọc ở tầng ứng dụng.
--   Chỉ mang tính tham khảo vì không theo dõi tồn riêng theo từng dòng nhập (BR-18).
CREATE   VIEW dbo.v_expiry_alerts AS
SELECT p.id           AS product_id,
       p.sku,
       p.name         AS product_name,
       io.id          AS import_order_id,
       io.code        AS import_code,
       io.import_date,
       d.id           AS import_detail_id,
       d.quantity     AS imported_quantity,
       d.manufacturing_date,
       d.expiry_date,
       DATEDIFF(DAY, CAST(dbo.fn_now() AS DATE), d.expiry_date) AS days_to_expiry,
       i.quantity     AS current_stock
  FROM dbo.import_order_details d
  JOIN dbo.import_orders io ON io.id = d.import_order_id AND io.status = ''APPROVED''
  JOIN dbo.products      p  ON p.id  = d.product_id      AND p.has_expiry = 1
  JOIN dbo.inventory     i  ON i.product_id = p.id
 WHERE d.expiry_date IS NOT NULL
   AND i.quantity > 0;';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[suppliers](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](150) COLLATE Vietnamese_CI_AS NOT NULL,
	[phone] [varchar](20) COLLATE Vietnamese_CI_AS NULL,
	[email] [varchar](150) COLLATE Vietnamese_CI_AS NULL,
	[address] [nvarchar](255) COLLATE Vietnamese_CI_AS NULL,
	[status] [varchar](10) COLLATE Vietnamese_CI_AS NOT NULL,
 CONSTRAINT [pk_suppliers] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'-- FR4.5: tổng số lượng / giá trị phiếu nhập
CREATE   VIEW dbo.v_import_order_totals AS
SELECT io.id, io.code, io.import_date, io.status, io.supplier_id,
       s.name AS supplier_name,
       COUNT(d.id)                                   AS line_count,
       ISNULL(SUM(d.quantity), 0)                    AS total_quantity,
       ISNULL(SUM(d.quantity * d.unit_price), 0)     AS total_amount
  FROM dbo.import_orders io
  JOIN dbo.suppliers s ON s.id = io.supplier_id
  LEFT JOIN dbo.import_order_details d ON d.import_order_id = io.id
 GROUP BY io.id, io.code, io.import_date, io.status, io.supplier_id, s.name;';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[export_order_details](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[export_order_id] [int] NOT NULL,
	[product_id] [int] NOT NULL,
	[quantity] [int] NOT NULL,
	[unit_price] [decimal](15, 2) NOT NULL,
 CONSTRAINT [pk_export_order_details] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[export_orders](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[code] [varchar](30) COLLATE Vietnamese_CI_AS NOT NULL,
	[type] [varchar](10) COLLATE Vietnamese_CI_AS NOT NULL,
	[destination] [nvarchar](255) COLLATE Vietnamese_CI_AS NULL,
	[export_date] [date] NOT NULL,
	[created_by] [int] NOT NULL,
	[approved_by] [int] NULL,
	[reason] [nvarchar](500) COLLATE Vietnamese_CI_AS NULL,
	[rejection_reason] [nvarchar](500) COLLATE Vietnamese_CI_AS NULL,
	[status] [varchar](10) COLLATE Vietnamese_CI_AS NOT NULL,
	[created_at] [datetime2](0) NOT NULL,
 CONSTRAINT [pk_export_orders] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF),
 CONSTRAINT [uq_export_orders_code] UNIQUE NONCLUSTERED
(
	[code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'-- FR4.5: tổng số lượng / giá trị phiếu xuất
CREATE   VIEW dbo.v_export_order_totals AS
SELECT eo.id, eo.code, eo.type, eo.destination, eo.export_date, eo.status,
       COUNT(d.id)                                   AS line_count,
       ISNULL(SUM(d.quantity), 0)                    AS total_quantity,
       ISNULL(SUM(d.quantity * d.unit_price), 0)     AS total_amount
  FROM dbo.export_orders eo
  LEFT JOIN dbo.export_order_details d ON d.export_order_id = eo.id
 GROUP BY eo.id, eo.code, eo.type, eo.destination, eo.export_date, eo.status;';
        EXEC sys.sp_executesql N'-- FR11.4: xuất giao hàng theo destination / sản phẩm / tháng (chỉ phiếu Đã duyệt)
CREATE   VIEW dbo.v_export_by_destination AS
SELECT eo.destination,
       CONVERT(CHAR(7), eo.export_date, 120) AS export_month,
       eo.export_date,
       p.id   AS product_id,
       p.sku,
       p.name AS product_name,
       SUM(d.quantity)                AS total_quantity,
       SUM(d.quantity * d.unit_price) AS total_amount
  FROM dbo.export_orders eo
  JOIN dbo.export_order_details d ON d.export_order_id = eo.id
  JOIN dbo.products p ON p.id = d.product_id
 WHERE eo.type = ''DELIVERY'' AND eo.status = ''APPROVED''
 GROUP BY eo.destination, CONVERT(CHAR(7), eo.export_date, 120), eo.export_date,
          p.id, p.sku, p.name;';
        EXEC sys.sp_executesql N'-- FR11.5: xuất hư hỏng / hết hạn (chỉ phiếu Đã duyệt)
CREATE   VIEW dbo.v_damage_expired_report AS
SELECT eo.id AS export_order_id, eo.code, eo.type, eo.export_date, eo.reason,
       p.id AS product_id, p.sku, p.name AS product_name,
       d.quantity,
       d.quantity * d.unit_price AS amount
  FROM dbo.export_orders eo
  JOIN dbo.export_order_details d ON d.export_order_id = eo.id
  JOIN dbo.products p ON p.id = d.product_id
 WHERE eo.type IN (''DAMAGE'',''EXPIRED'') AND eo.status = ''APPROVED'';';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[stock_movements](
	[id] [bigint] IDENTITY(1,1) NOT NULL,
	[product_id] [int] NOT NULL,
	[type] [varchar](20) COLLATE Vietnamese_CI_AS NOT NULL,
	[reference_type] [varchar](20) COLLATE Vietnamese_CI_AS NOT NULL,
	[reference_id] [int] NOT NULL,
	[quantity] [int] NOT NULL,
	[quantity_before] [int] NOT NULL,
	[quantity_after] [int] NOT NULL,
	[created_by] [int] NOT NULL,
	[created_at] [datetime2](0) NOT NULL,
 CONSTRAINT [pk_stock_movements] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[users](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[full_name] [nvarchar](100) COLLATE Vietnamese_CI_AS NOT NULL,
	[username] [nvarchar](50) COLLATE Vietnamese_CI_AS NOT NULL,
	[email] [nvarchar](150) COLLATE Vietnamese_CI_AS NOT NULL,
	[password_hash] [varchar](255) COLLATE Vietnamese_CI_AS NOT NULL,
	[role] [varchar](10) COLLATE Vietnamese_CI_AS NOT NULL,
	[status] [varchar](10) COLLATE Vietnamese_CI_AS NOT NULL,
	[last_login_at] [datetime2](0) NULL,
	[created_at] [datetime2](0) NOT NULL,
	[updated_at] [datetime2](0) NOT NULL,
 CONSTRAINT [pk_users] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF),
 CONSTRAINT [uq_users_email] UNIQUE NONCLUSTERED
(
	[email] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF),
 CONSTRAINT [uq_users_username] UNIQUE NONCLUSTERED
(
	[username] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'-- FR9.6: lịch sử biến động tồn
CREATE   VIEW dbo.v_stock_movement_history AS
SELECT sm.id, sm.created_at, sm.product_id, p.sku, p.name AS product_name,
       sm.type, sm.reference_type, sm.reference_id,
       sm.quantity, sm.quantity_before, sm.quantity_after,
       sm.created_by, u.full_name AS created_by_name
  FROM dbo.stock_movements sm
  JOIN dbo.products p ON p.id = sm.product_id
  JOIN dbo.users    u ON u.id = sm.created_by;';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[status_history](
	[id] [bigint] IDENTITY(1,1) NOT NULL,
	[document_type] [varchar](20) COLLATE Vietnamese_CI_AS NOT NULL,
	[document_id] [int] NOT NULL,
	[old_status] [varchar](10) COLLATE Vietnamese_CI_AS NULL,
	[new_status] [varchar](10) COLLATE Vietnamese_CI_AS NOT NULL,
	[reason] [nvarchar](500) COLLATE Vietnamese_CI_AS NULL,
	[changed_by] [int] NOT NULL,
	[changed_at] [datetime2](0) NOT NULL,
 CONSTRAINT [pk_status_history] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[audit_logs](
	[id] [bigint] IDENTITY(1,1) NOT NULL,
	[user_id] [int] NOT NULL,
	[action] [varchar](50) COLLATE Vietnamese_CI_AS NOT NULL,
	[module] [varchar](50) COLLATE Vietnamese_CI_AS NOT NULL,
	[reference_id] [bigint] NULL,
	[metadata] [nvarchar](max) COLLATE Vietnamese_CI_AS NULL,
	[created_at] [datetime2](0) NOT NULL,
 CONSTRAINT [pk_audit_logs] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[stock_take_details](
	[stock_take_id] [int] NOT NULL,
	[product_id] [int] NOT NULL,
	[system_quantity] [int] NOT NULL,
	[actual_quantity] [int] NULL,
	[difference]  AS ([actual_quantity]-[system_quantity]) PERSISTED,
 CONSTRAINT [pk_stock_take_details] PRIMARY KEY CLUSTERED
(
	[stock_take_id] ASC,
	[product_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[stock_takes](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[code] [varchar](30) COLLATE Vietnamese_CI_AS NOT NULL,
	[created_by] [int] NOT NULL,
	[approved_by] [int] NULL,
	[status] [varchar](10) COLLATE Vietnamese_CI_AS NOT NULL,
	[rejection_reason] [nvarchar](500) COLLATE Vietnamese_CI_AS NULL,
	[created_at] [datetime2](0) NOT NULL,
 CONSTRAINT [pk_stock_takes] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF),
 CONSTRAINT [uq_stock_takes_code] UNIQUE NONCLUSTERED
(
	[code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'CREATE TABLE [dbo].[refresh_sessions](
	[id] [varchar](32) COLLATE Vietnamese_CI_AS NOT NULL,
	[user_id] [int] NOT NULL,
	[expires_at] [datetime2](0) NOT NULL,
	[created_at] [datetime2](0) NOT NULL,
	[revoked_at] [datetime2](0) NULL,
 CONSTRAINT [pk_refresh_sessions] PRIMARY KEY CLUSTERED
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)
)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_products_category] ON [dbo].[products]
(
	[category_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'SET ANSI_PADDING ON';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_products_name] ON [dbo].[products]
(
	[name] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_products_unit] ON [dbo].[products]
(
	[unit_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'SET ANSI_PADDING ON';
        EXEC sys.sp_executesql N'CREATE UNIQUE NONCLUSTERED INDEX [uq_products_barcode] ON [dbo].[products]
(
	[barcode] ASC
)
WHERE ([barcode] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'SET ANSI_PADDING ON';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_suppliers_name] ON [dbo].[suppliers]
(
	[name] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_sm_created_by] ON [dbo].[stock_movements]
(
	[created_by] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_sm_product_time] ON [dbo].[stock_movements]
(
	[product_id] ASC,
	[created_at] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'SET ANSI_PADDING ON';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_sm_reference] ON [dbo].[stock_movements]
(
	[reference_type] ASC,
	[reference_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_sh_changed_by] ON [dbo].[status_history]
(
	[changed_by] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'SET ANSI_PADDING ON';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_sh_document] ON [dbo].[status_history]
(
	[document_type] ASC,
	[document_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_iod_expiry] ON [dbo].[import_order_details]
(
	[expiry_date] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_iod_order] ON [dbo].[import_order_details]
(
	[import_order_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_iod_product] ON [dbo].[import_order_details]
(
	[product_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_io_approved_by] ON [dbo].[import_orders]
(
	[approved_by] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_io_created_by] ON [dbo].[import_orders]
(
	[created_by] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'SET ANSI_PADDING ON';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_io_status_date] ON [dbo].[import_orders]
(
	[status] ASC,
	[import_date] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_io_supplier] ON [dbo].[import_orders]
(
	[supplier_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_eod_order] ON [dbo].[export_order_details]
(
	[export_order_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_eod_product] ON [dbo].[export_order_details]
(
	[product_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_eo_approved_by] ON [dbo].[export_orders]
(
	[approved_by] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_eo_created_by] ON [dbo].[export_orders]
(
	[created_by] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'SET ANSI_PADDING ON';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_eo_destination] ON [dbo].[export_orders]
(
	[destination] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'SET ANSI_PADDING ON';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_eo_type_status_date] ON [dbo].[export_orders]
(
	[type] ASC,
	[status] ASC,
	[export_date] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'SET ANSI_PADDING ON';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_al_module_time] ON [dbo].[audit_logs]
(
	[module] ASC,
	[created_at] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_al_user_time] ON [dbo].[audit_logs]
(
	[user_id] ASC,
	[created_at] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_std_product] ON [dbo].[stock_take_details]
(
	[product_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_st_approved_by] ON [dbo].[stock_takes]
(
	[approved_by] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_st_created_by] ON [dbo].[stock_takes]
(
	[created_by] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'SET ANSI_PADDING ON';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_st_status] ON [dbo].[stock_takes]
(
	[status] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'CREATE NONCLUSTERED INDEX [idx_refresh_sessions_user_id] ON [dbo].[refresh_sessions]
(
	[user_id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[categories] ADD  CONSTRAINT [df_categories_status]  DEFAULT (''ACTIVE'') FOR [status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[inventory] ADD  CONSTRAINT [df_inventory_qty]  DEFAULT ((0)) FOR [quantity]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[inventory] ADD  CONSTRAINT [df_inventory_updated]  DEFAULT ([dbo].[fn_now]()) FOR [updated_at]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] ADD  CONSTRAINT [df_products_cost]  DEFAULT ((0)) FOR [cost_price]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] ADD  CONSTRAINT [df_products_export]  DEFAULT ((0)) FOR [export_price]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] ADD  CONSTRAINT [df_products_min]  DEFAULT ((0)) FOR [minimum_stock]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] ADD  CONSTRAINT [df_products_expiry]  DEFAULT ((0)) FOR [has_expiry]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] ADD  CONSTRAINT [df_products_status]  DEFAULT (''ACTIVE'') FOR [status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] ADD  CONSTRAINT [df_products_created]  DEFAULT ([dbo].[fn_now]()) FOR [created_at]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[units] ADD  CONSTRAINT [df_units_status]  DEFAULT (''ACTIVE'') FOR [status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[suppliers] ADD  CONSTRAINT [df_suppliers_status]  DEFAULT (''ACTIVE'') FOR [status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements] ADD  CONSTRAINT [df_sm_created]  DEFAULT ([dbo].[fn_now]()) FOR [created_at]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[users] ADD  CONSTRAINT [df_users_role]  DEFAULT (''EMPLOYEE'') FOR [role]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[users] ADD  CONSTRAINT [df_users_status]  DEFAULT (''ACTIVE'') FOR [status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[users] ADD  CONSTRAINT [df_users_created]  DEFAULT ([dbo].[fn_now]()) FOR [created_at]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[users] ADD  CONSTRAINT [df_users_updated]  DEFAULT ([dbo].[fn_now]()) FOR [updated_at]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[status_history] ADD  CONSTRAINT [df_sh_changed]  DEFAULT ([dbo].[fn_now]()) FOR [changed_at]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders] ADD  CONSTRAINT [df_io_status]  DEFAULT (''DRAFT'') FOR [status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders] ADD  CONSTRAINT [df_io_created]  DEFAULT ([dbo].[fn_now]()) FOR [created_at]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders] ADD  CONSTRAINT [df_eo_status]  DEFAULT (''DRAFT'') FOR [status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders] ADD  CONSTRAINT [df_eo_created]  DEFAULT ([dbo].[fn_now]()) FOR [created_at]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[audit_logs] ADD  CONSTRAINT [df_al_created]  DEFAULT ([dbo].[fn_now]()) FOR [created_at]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes] ADD  CONSTRAINT [df_st_status]  DEFAULT (''DRAFT'') FOR [status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes] ADD  CONSTRAINT [df_st_created]  DEFAULT ([dbo].[fn_now]()) FOR [created_at]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[refresh_sessions] ADD  CONSTRAINT [df_refresh_sessions_created]  DEFAULT (sysutcdatetime()) FOR [created_at]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[inventory]  WITH CHECK ADD  CONSTRAINT [fk_inventory_product] FOREIGN KEY([product_id])
REFERENCES [dbo].[products] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[inventory] CHECK CONSTRAINT [fk_inventory_product]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products]  WITH CHECK ADD  CONSTRAINT [fk_products_category] FOREIGN KEY([category_id])
REFERENCES [dbo].[categories] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] CHECK CONSTRAINT [fk_products_category]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products]  WITH CHECK ADD  CONSTRAINT [fk_products_unit] FOREIGN KEY([unit_id])
REFERENCES [dbo].[units] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] CHECK CONSTRAINT [fk_products_unit]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements]  WITH CHECK ADD  CONSTRAINT [fk_sm_created_by] FOREIGN KEY([created_by])
REFERENCES [dbo].[users] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements] CHECK CONSTRAINT [fk_sm_created_by]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements]  WITH CHECK ADD  CONSTRAINT [fk_sm_product] FOREIGN KEY([product_id])
REFERENCES [dbo].[products] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements] CHECK CONSTRAINT [fk_sm_product]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[status_history]  WITH CHECK ADD  CONSTRAINT [fk_sh_changed_by] FOREIGN KEY([changed_by])
REFERENCES [dbo].[users] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[status_history] CHECK CONSTRAINT [fk_sh_changed_by]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_order_details]  WITH CHECK ADD  CONSTRAINT [fk_iod_order] FOREIGN KEY([import_order_id])
REFERENCES [dbo].[import_orders] ([id])
ON DELETE CASCADE';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_order_details] CHECK CONSTRAINT [fk_iod_order]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_order_details]  WITH CHECK ADD  CONSTRAINT [fk_iod_product] FOREIGN KEY([product_id])
REFERENCES [dbo].[products] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_order_details] CHECK CONSTRAINT [fk_iod_product]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders]  WITH CHECK ADD  CONSTRAINT [fk_io_approved_by] FOREIGN KEY([approved_by])
REFERENCES [dbo].[users] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders] CHECK CONSTRAINT [fk_io_approved_by]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders]  WITH CHECK ADD  CONSTRAINT [fk_io_created_by] FOREIGN KEY([created_by])
REFERENCES [dbo].[users] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders] CHECK CONSTRAINT [fk_io_created_by]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders]  WITH CHECK ADD  CONSTRAINT [fk_io_supplier] FOREIGN KEY([supplier_id])
REFERENCES [dbo].[suppliers] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders] CHECK CONSTRAINT [fk_io_supplier]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_order_details]  WITH CHECK ADD  CONSTRAINT [fk_eod_order] FOREIGN KEY([export_order_id])
REFERENCES [dbo].[export_orders] ([id])
ON DELETE CASCADE';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_order_details] CHECK CONSTRAINT [fk_eod_order]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_order_details]  WITH CHECK ADD  CONSTRAINT [fk_eod_product] FOREIGN KEY([product_id])
REFERENCES [dbo].[products] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_order_details] CHECK CONSTRAINT [fk_eod_product]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders]  WITH CHECK ADD  CONSTRAINT [fk_eo_approved_by] FOREIGN KEY([approved_by])
REFERENCES [dbo].[users] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders] CHECK CONSTRAINT [fk_eo_approved_by]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders]  WITH CHECK ADD  CONSTRAINT [fk_eo_created_by] FOREIGN KEY([created_by])
REFERENCES [dbo].[users] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders] CHECK CONSTRAINT [fk_eo_created_by]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[audit_logs]  WITH CHECK ADD  CONSTRAINT [fk_al_user] FOREIGN KEY([user_id])
REFERENCES [dbo].[users] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[audit_logs] CHECK CONSTRAINT [fk_al_user]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_take_details]  WITH CHECK ADD  CONSTRAINT [fk_std_product] FOREIGN KEY([product_id])
REFERENCES [dbo].[products] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_take_details] CHECK CONSTRAINT [fk_std_product]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_take_details]  WITH CHECK ADD  CONSTRAINT [fk_std_stock_take] FOREIGN KEY([stock_take_id])
REFERENCES [dbo].[stock_takes] ([id])
ON DELETE CASCADE';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_take_details] CHECK CONSTRAINT [fk_std_stock_take]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes]  WITH CHECK ADD  CONSTRAINT [fk_st_approved_by] FOREIGN KEY([approved_by])
REFERENCES [dbo].[users] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes] CHECK CONSTRAINT [fk_st_approved_by]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes]  WITH CHECK ADD  CONSTRAINT [fk_st_created_by] FOREIGN KEY([created_by])
REFERENCES [dbo].[users] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes] CHECK CONSTRAINT [fk_st_created_by]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[refresh_sessions]  WITH CHECK ADD  CONSTRAINT [fk_refresh_sessions_user] FOREIGN KEY([user_id])
REFERENCES [dbo].[users] ([id])';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[refresh_sessions] CHECK CONSTRAINT [fk_refresh_sessions_user]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[categories]  WITH CHECK ADD  CONSTRAINT [chk_categories_status] CHECK  (([status]=''INACTIVE'' OR [status]=''ACTIVE''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[categories] CHECK CONSTRAINT [chk_categories_status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[inventory]  WITH CHECK ADD  CONSTRAINT [chk_inventory_quantity] CHECK  (([quantity]>=(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[inventory] CHECK CONSTRAINT [chk_inventory_quantity]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products]  WITH CHECK ADD  CONSTRAINT [chk_products_cost_price] CHECK  (([cost_price]>=(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] CHECK CONSTRAINT [chk_products_cost_price]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products]  WITH CHECK ADD  CONSTRAINT [chk_products_export_price] CHECK  (([export_price]>=(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] CHECK CONSTRAINT [chk_products_export_price]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products]  WITH CHECK ADD  CONSTRAINT [chk_products_minimum_stock] CHECK  (([minimum_stock]>=(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] CHECK CONSTRAINT [chk_products_minimum_stock]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products]  WITH CHECK ADD  CONSTRAINT [chk_products_name_blank] CHECK  ((len(ltrim(rtrim([name])))>(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] CHECK CONSTRAINT [chk_products_name_blank]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products]  WITH CHECK ADD  CONSTRAINT [chk_products_sku_blank] CHECK  ((len(ltrim(rtrim([sku])))>(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] CHECK CONSTRAINT [chk_products_sku_blank]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products]  WITH CHECK ADD  CONSTRAINT [chk_products_status] CHECK  (([status]=''INACTIVE'' OR [status]=''ACTIVE''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] CHECK CONSTRAINT [chk_products_status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[units]  WITH CHECK ADD  CONSTRAINT [chk_units_status] CHECK  (([status]=''INACTIVE'' OR [status]=''ACTIVE''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[units] CHECK CONSTRAINT [chk_units_status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[suppliers]  WITH CHECK ADD  CONSTRAINT [chk_suppliers_status] CHECK  (([status]=''INACTIVE'' OR [status]=''ACTIVE''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[suppliers] CHECK CONSTRAINT [chk_suppliers_status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements]  WITH CHECK ADD  CONSTRAINT [chk_sm_balance] CHECK  (([quantity_after]=([quantity_before]+[quantity])))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements] CHECK CONSTRAINT [chk_sm_balance]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements]  WITH CHECK ADD  CONSTRAINT [chk_sm_direction] CHECK  (([type]=''IMPORT'' AND [quantity]>(0) OR ([type]=''EXPORT_EXPIRED'' OR [type]=''EXPORT_DAMAGE'' OR [type]=''EXPORT_DELIVERY'') AND [quantity]<(0) OR ([type]=''REVERSAL'' OR [type]=''STOCKTAKE_ADJUST'')))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements] CHECK CONSTRAINT [chk_sm_direction]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements]  WITH CHECK ADD  CONSTRAINT [chk_sm_non_negative] CHECK  (([quantity_before]>=(0) AND [quantity_after]>=(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements] CHECK CONSTRAINT [chk_sm_non_negative]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements]  WITH CHECK ADD  CONSTRAINT [chk_sm_nonzero] CHECK  (([quantity]<>(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements] CHECK CONSTRAINT [chk_sm_nonzero]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements]  WITH CHECK ADD  CONSTRAINT [chk_sm_reftype] CHECK  (([reference_type]=''STOCK_TAKE'' OR [reference_type]=''EXPORT_ORDER'' OR [reference_type]=''IMPORT_ORDER''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements] CHECK CONSTRAINT [chk_sm_reftype]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements]  WITH CHECK ADD  CONSTRAINT [chk_sm_type] CHECK  (([type]=''REVERSAL'' OR [type]=''STOCKTAKE_ADJUST'' OR [type]=''EXPORT_EXPIRED'' OR [type]=''EXPORT_DAMAGE'' OR [type]=''EXPORT_DELIVERY'' OR [type]=''IMPORT''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements] CHECK CONSTRAINT [chk_sm_type]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[users]  WITH CHECK ADD  CONSTRAINT [chk_users_role] CHECK  (([role]=''EMPLOYEE'' OR [role]=''MANAGER'' OR [role]=''ADMIN''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[users] CHECK CONSTRAINT [chk_users_role]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[users]  WITH CHECK ADD  CONSTRAINT [chk_users_status] CHECK  (([status]=''INACTIVE'' OR [status]=''ACTIVE''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[users] CHECK CONSTRAINT [chk_users_status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[status_history]  WITH CHECK ADD  CONSTRAINT [chk_sh_doctype] CHECK  (([document_type]=''STOCK_TAKE'' OR [document_type]=''EXPORT_ORDER'' OR [document_type]=''IMPORT_ORDER''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[status_history] CHECK CONSTRAINT [chk_sh_doctype]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[status_history]  WITH CHECK ADD  CONSTRAINT [chk_sh_new] CHECK  (([new_status]=''CANCELLED'' OR [new_status]=''REJECTED'' OR [new_status]=''APPROVED'' OR [new_status]=''PENDING'' OR [new_status]=''DRAFT''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[status_history] CHECK CONSTRAINT [chk_sh_new]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[status_history]  WITH CHECK ADD  CONSTRAINT [chk_sh_old] CHECK  (([old_status] IS NULL OR ([old_status]=''CANCELLED'' OR [old_status]=''REJECTED'' OR [old_status]=''APPROVED'' OR [old_status]=''PENDING'' OR [old_status]=''DRAFT'')))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[status_history] CHECK CONSTRAINT [chk_sh_old]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_order_details]  WITH CHECK ADD  CONSTRAINT [chk_iod_dates] CHECK  (([expiry_date] IS NULL OR [manufacturing_date] IS NULL OR [expiry_date]>[manufacturing_date]))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_order_details] CHECK CONSTRAINT [chk_iod_dates]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_order_details]  WITH CHECK ADD  CONSTRAINT [chk_iod_quantity] CHECK  (([quantity]>(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_order_details] CHECK CONSTRAINT [chk_iod_quantity]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_order_details]  WITH CHECK ADD  CONSTRAINT [chk_iod_unit_price] CHECK  (([unit_price]>=(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_order_details] CHECK CONSTRAINT [chk_iod_unit_price]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders]  WITH CHECK ADD  CONSTRAINT [chk_io_approver] CHECK  ((NOT ([status]=''CANCELLED'' OR [status]=''APPROVED'') OR [approved_by] IS NOT NULL))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders] CHECK CONSTRAINT [chk_io_approver]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders]  WITH CHECK ADD  CONSTRAINT [chk_io_rejection] CHECK  (([status]<>''REJECTED'' OR [rejection_reason] IS NOT NULL AND len(ltrim(rtrim([rejection_reason])))>(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders] CHECK CONSTRAINT [chk_io_rejection]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders]  WITH CHECK ADD  CONSTRAINT [chk_io_status] CHECK  (([status]=''CANCELLED'' OR [status]=''REJECTED'' OR [status]=''APPROVED'' OR [status]=''PENDING'' OR [status]=''DRAFT''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders] CHECK CONSTRAINT [chk_io_status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_order_details]  WITH CHECK ADD  CONSTRAINT [chk_eod_quantity] CHECK  (([quantity]>(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_order_details] CHECK CONSTRAINT [chk_eod_quantity]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_order_details]  WITH CHECK ADD  CONSTRAINT [chk_eod_unit_price] CHECK  (([unit_price]>=(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_order_details] CHECK CONSTRAINT [chk_eod_unit_price]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders]  WITH CHECK ADD  CONSTRAINT [chk_eo_approver] CHECK  ((NOT ([status]=''CANCELLED'' OR [status]=''APPROVED'') OR [approved_by] IS NOT NULL))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders] CHECK CONSTRAINT [chk_eo_approver]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders]  WITH CHECK ADD  CONSTRAINT [chk_eo_rejection] CHECK  (([status]<>''REJECTED'' OR [rejection_reason] IS NOT NULL AND len(ltrim(rtrim([rejection_reason])))>(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders] CHECK CONSTRAINT [chk_eo_rejection]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders]  WITH CHECK ADD  CONSTRAINT [chk_eo_status] CHECK  (([status]=''CANCELLED'' OR [status]=''REJECTED'' OR [status]=''APPROVED'' OR [status]=''PENDING'' OR [status]=''DRAFT''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders] CHECK CONSTRAINT [chk_eo_status]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders]  WITH CHECK ADD  CONSTRAINT [chk_eo_type] CHECK  (([type]=''EXPIRED'' OR [type]=''DAMAGE'' OR [type]=''DELIVERY''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders] CHECK CONSTRAINT [chk_eo_type]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders]  WITH CHECK ADD  CONSTRAINT [chk_eo_type_fields] CHECK  (([type]=''DELIVERY'' AND [destination] IS NOT NULL AND len(ltrim(rtrim([destination])))>(0) OR ([type]=''EXPIRED'' OR [type]=''DAMAGE'') AND [destination] IS NULL AND [reason] IS NOT NULL AND len(ltrim(rtrim([reason])))>(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders] CHECK CONSTRAINT [chk_eo_type_fields]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[audit_logs]  WITH CHECK ADD  CONSTRAINT [chk_al_metadata_json] CHECK  (([metadata] IS NULL OR isjson([metadata])=(1)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[audit_logs] CHECK CONSTRAINT [chk_al_metadata_json]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_take_details]  WITH CHECK ADD  CONSTRAINT [chk_std_actual_qty] CHECK  (([actual_quantity] IS NULL OR [actual_quantity]>=(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_take_details] CHECK CONSTRAINT [chk_std_actual_qty]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_take_details]  WITH CHECK ADD  CONSTRAINT [chk_std_system_qty] CHECK  (([system_quantity]>=(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_take_details] CHECK CONSTRAINT [chk_std_system_qty]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes]  WITH CHECK ADD  CONSTRAINT [chk_st_approver] CHECK  (([status]<>''APPROVED'' OR [approved_by] IS NOT NULL))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes] CHECK CONSTRAINT [chk_st_approver]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes]  WITH CHECK ADD  CONSTRAINT [chk_st_rejection] CHECK  (([status]<>''REJECTED'' OR [rejection_reason] IS NOT NULL AND len(ltrim(rtrim([rejection_reason])))>(0)))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes] CHECK CONSTRAINT [chk_st_rejection]';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes]  WITH CHECK ADD  CONSTRAINT [chk_st_status] CHECK  (([status]=''CANCELLED'' OR [status]=''REJECTED'' OR [status]=''APPROVED'' OR [status]=''PENDING'' OR [status]=''DRAFT''))';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes] CHECK CONSTRAINT [chk_st_status]';
        EXEC sys.sp_executesql N'-- BR-03 / FR7.2: kiểm tra tồn lần 1 (gộp theo sản phẩm)
CREATE   PROCEDURE dbo.sp_check_export_stock @export_order_id INT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1
                 FROM (SELECT product_id, SUM(quantity) AS qty
                         FROM dbo.export_order_details
                        WHERE export_order_id = @export_order_id
                        GROUP BY product_id) x
                 JOIN dbo.inventory i ON i.product_id = x.product_id
                WHERE x.qty > i.quantity)
    BEGIN
        THROW 50034, N''BR-03: Số lượng xuất vượt quá tồn kho khả dụng'', 1;
    END
END';
        EXEC sys.sp_executesql N'-- Áp dụng danh sách thay đổi tồn: khóa -> kiểm tra không âm -> cập nhật -> ghi StockMovement.
-- Phải gọi bên trong transaction của procedure nghiệp vụ.
CREATE   PROCEDURE dbo.sp_apply_stock_delta
    @lines    dbo.StockDeltaTable READONLY,
    @type     VARCHAR(20),
    @ref_type VARCHAR(20),
    @ref_id   INT,
    @user_id  INT,
    @context  NVARCHAR(100)
AS
BEGIN
    SET NOCOUNT ON;
    IF @@TRANCOUNT = 0
    BEGIN
        THROW 50031, N''sp_apply_stock_delta phải được gọi trong một transaction'', 1;
    END

    DECLARE @locked INT, @bad INT, @before INT, @delta INT, @msg NVARCHAR(400);

    -- khóa toàn bộ dòng tồn liên quan
    SELECT @locked = COUNT(*)
      FROM dbo.inventory i WITH (UPDLOCK, HOLDLOCK)
      JOIN @lines l ON l.product_id = i.product_id;

    IF @locked <> (SELECT COUNT(*) FROM @lines)
    BEGIN
        THROW 50033, N''Có sản phẩm chưa có dòng tồn kho'', 1;
    END

    -- kiểm tra tồn sau thay đổi không âm (BR-03/BR-15/BR-08)
    SELECT TOP (1) @bad = l.product_id, @before = i.quantity, @delta = l.delta
      FROM @lines l
      JOIN dbo.inventory i ON i.product_id = l.product_id
     WHERE i.quantity + l.delta < 0
     ORDER BY l.product_id;

    IF @bad IS NOT NULL
    BEGIN
        SET @msg = CONCAT(@context, N'', sản phẩm id='', @bad,
                          N'' (tồn '', @before, N'', thay đổi '', @delta, N'')'');
        THROW 50032, @msg, 1;
    END

    DECLARE @mv TABLE (product_id INT, before_qty INT, after_qty INT);

    UPDATE i
       SET quantity   = i.quantity + l.delta,
           updated_at = dbo.fn_now()
    OUTPUT inserted.product_id, deleted.quantity, inserted.quantity
      INTO @mv (product_id, before_qty, after_qty)
      FROM dbo.inventory i
      JOIN @lines l ON l.product_id = i.product_id;

    INSERT INTO dbo.stock_movements
        (product_id, type, reference_type, reference_id, quantity, quantity_before, quantity_after, created_by)
    SELECT product_id, @type, @ref_type, @ref_id, after_qty - before_qty, before_qty, after_qty, @user_id
      FROM @mv
     WHERE after_qty <> before_qty;
END';
        EXEC sys.sp_executesql N'-- Thêm dòng vào phiếu xuất (BR-16, BR-03)
--   @unit_price = NULL -> lấy Product.export_price; khác mặc định -> chỉ Admin/Manager
CREATE   PROCEDURE dbo.sp_add_export_item
    @order_id   INT,
    @product_id INT,
    @quantity   INT,
    @unit_price DECIMAL(15,2) = NULL,
    @user_id    INT
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @role VARCHAR(10), @default DECIMAL(15,2), @price DECIMAL(15,2),
            @stock INT = 0, @in_order INT = 0;

    SELECT @role = role FROM dbo.users WHERE id = @user_id;
    SELECT @default = export_price FROM dbo.products WHERE id = @product_id;

    IF @default IS NULL
    BEGIN
        THROW 50035, N''Không tìm thấy sản phẩm'', 1;
    END

    IF @unit_price IS NULL
        SET @price = @default;
    ELSE IF @unit_price <> @default AND ISNULL(@role, '''') NOT IN (''ADMIN'',''MANAGER'')
    BEGIN
        THROW 50036, N''BR-16: Chỉ Admin/Manager được điều chỉnh đơn giá xuất'', 1;
    END
    ELSE
        SET @price = @unit_price;

    SELECT @stock = quantity FROM dbo.inventory WHERE product_id = @product_id;
    SELECT @in_order = ISNULL(SUM(quantity), 0)
      FROM dbo.export_order_details
     WHERE export_order_id = @order_id AND product_id = @product_id;

    IF @in_order + @quantity > @stock
    BEGIN
        THROW 50034, N''BR-03: Số lượng xuất vượt quá tồn kho khả dụng'', 1;
    END

    -- trigger trg_eod_iud kiểm tra phiếu còn Nháp và sản phẩm còn kinh doanh
    INSERT INTO dbo.export_order_details (export_order_id, product_id, quantity, unit_price)
    VALUES (@order_id, @product_id, @quantity, @price);
END';
        EXEC sys.sp_executesql N'-- BR-11: chỉ Admin/Manager đang hoạt động
CREATE   PROCEDURE dbo.sp_assert_approver @user_id INT
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @role VARCHAR(10), @status VARCHAR(10);
    SELECT @role = role, @status = status FROM dbo.users WHERE id = @user_id;
    IF @role IS NULL OR @status <> ''ACTIVE'' OR @role NOT IN (''ADMIN'',''MANAGER'')
    BEGIN
        THROW 50001, N''BR-11: Chỉ Admin/Manager đang hoạt động mới có quyền thực hiện'', 1;
    END
END';
        EXEC sys.sp_executesql N'CREATE   PROCEDURE dbo.sp_audit
    @user_id INT, @action VARCHAR(50), @module VARCHAR(50),
    @ref BIGINT = NULL, @meta NVARCHAR(MAX) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    INSERT INTO dbo.audit_logs (user_id, action, module, reference_id, metadata)
    VALUES (@user_id, @action, @module, @ref, @meta);
END';
        EXEC sys.sp_executesql N'CREATE   PROCEDURE dbo.sp_submit_stock_take @id INT, @user_id INT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @status VARCHAR(10), @cnt INT, @missing INT;
    BEGIN TRY
        BEGIN TRAN;
        SELECT @status = status FROM dbo.stock_takes WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        IF @status IS NULL  BEGIN THROW 50044, N''Không tìm thấy phiếu kiểm kê'', 1; END
        IF @status <> ''DRAFT'' BEGIN THROW 50041, N''Chỉ phiếu Nháp mới được gửi duyệt'', 1; END

        SELECT @cnt = COUNT(*),
               @missing = ISNULL(SUM(CASE WHEN actual_quantity IS NULL THEN 1 ELSE 0 END), 0)
          FROM dbo.stock_take_details WHERE stock_take_id = @id;
        IF @cnt = 0 BEGIN THROW 50045, N''Phiếu kiểm kê chưa có sản phẩm'', 1; END
        IF @missing > 0 BEGIN THROW 50046, N''Còn sản phẩm chưa nhập số lượng thực tế'', 1; END

        UPDATE dbo.stock_takes SET status = ''PENDING'' WHERE id = @id;
        EXEC dbo.sp_log_status ''STOCK_TAKE'', @id, ''DRAFT'', ''PENDING'', NULL, @user_id;
        EXEC dbo.sp_audit @user_id, ''SUBMIT'', ''STOCKTAKE'', @id;
        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK;
        THROW;
    END CATCH
END';
        EXEC sys.sp_executesql N'-- GỬI DUYỆT (FR5.2): DRAFT -> PENDING
CREATE   PROCEDURE dbo.sp_submit_import_order @id INT, @user_id INT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @status VARCHAR(10), @cnt INT;
    BEGIN TRY
        BEGIN TRAN;
        SELECT @status = status FROM dbo.import_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        IF @status IS NULL  BEGIN THROW 50040, N''Không tìm thấy phiếu nhập'', 1; END
        IF @status <> ''DRAFT'' BEGIN THROW 50041, N''Chỉ phiếu Nháp mới được gửi duyệt'', 1; END
        SELECT @cnt = COUNT(*) FROM dbo.import_order_details WHERE import_order_id = @id;
        IF @cnt = 0 BEGIN THROW 50042, N''Phiếu chưa có chi tiết, không thể gửi duyệt'', 1; END

        UPDATE dbo.import_orders SET status = ''PENDING'' WHERE id = @id;
        EXEC dbo.sp_log_status ''IMPORT_ORDER'', @id, ''DRAFT'', ''PENDING'', NULL, @user_id;
        EXEC dbo.sp_audit @user_id, ''SUBMIT'', ''IMPORT'', @id;
        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK;
        THROW;
    END CATCH
END';
        EXEC sys.sp_executesql N'CREATE   PROCEDURE dbo.sp_submit_export_order @id INT, @user_id INT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @status VARCHAR(10), @cnt INT;
    BEGIN TRY
        BEGIN TRAN;
        SELECT @status = status FROM dbo.export_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        IF @status IS NULL  BEGIN THROW 50043, N''Không tìm thấy phiếu xuất'', 1; END
        IF @status <> ''DRAFT'' BEGIN THROW 50041, N''Chỉ phiếu Nháp mới được gửi duyệt'', 1; END
        SELECT @cnt = COUNT(*) FROM dbo.export_order_details WHERE export_order_id = @id;
        IF @cnt = 0 BEGIN THROW 50042, N''Phiếu chưa có chi tiết, không thể gửi duyệt'', 1; END

        EXEC dbo.sp_check_export_stock @id;                     -- kiểm tra tồn lần 1 (BR-03)

        UPDATE dbo.export_orders SET status = ''PENDING'' WHERE id = @id;
        EXEC dbo.sp_log_status ''EXPORT_ORDER'', @id, ''DRAFT'', ''PENDING'', NULL, @user_id;
        EXEC dbo.sp_audit @user_id, ''SUBMIT'', ''EXPORT'', @id;
        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK;
        THROW;
    END CATCH
END';
        EXEC sys.sp_executesql N'-- TẠO PHIẾU KIỂM KÊ (FR10.1, FR10.2)
--   @category_id = NULL -> toàn bộ sản phẩm đang kinh doanh; chụp tồn hệ thống vào system_quantity
CREATE   PROCEDURE dbo.sp_create_stock_take
    @code          VARCHAR(30),
    @user_id       INT,
    @category_id   INT = NULL,
    @stock_take_id INT OUTPUT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @id INT, @cnt INT;
    BEGIN TRY
        BEGIN TRAN;
        INSERT INTO dbo.stock_takes (code, created_by) VALUES (@code, @user_id);
        SET @id = CAST(SCOPE_IDENTITY() AS INT);

        INSERT INTO dbo.stock_take_details (stock_take_id, product_id, system_quantity)
        SELECT @id, p.id, i.quantity
          FROM dbo.products p
          JOIN dbo.inventory i ON i.product_id = p.id
         WHERE p.status = ''ACTIVE''
           AND (@category_id IS NULL OR p.category_id = @category_id);
        SET @cnt = @@ROWCOUNT;

        IF @cnt = 0 BEGIN THROW 50056, N''Không có sản phẩm nào để kiểm kê'', 1; END

        EXEC dbo.sp_log_status ''STOCK_TAKE'', @id, NULL, ''DRAFT'', NULL, @user_id;
        EXEC dbo.sp_audit @user_id, ''CREATE'', ''STOCKTAKE'', @id;
        COMMIT;
        SET @stock_take_id = @id;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK;
        THROW;
    END CATCH
END';
        EXEC sys.sp_executesql N'-- HỦY PHIẾU ĐÃ DUYỆT (FR5.6, BR-08): hoàn tác tồn bằng StockMovement REVERSAL
--   @doc: ''IMPORT_ORDER'' (trừ lại tồn) | ''EXPORT_ORDER'' (cộng lại tồn)
--   Không cho hủy nếu tồn sau hoàn tác < 0.
CREATE   PROCEDURE dbo.sp_cancel_order
    @doc VARCHAR(20), @id INT, @user_id INT, @reason NVARCHAR(500)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @status VARCHAR(10), @meta NVARCHAR(MAX);
    DECLARE @lines dbo.StockDeltaTable;
    BEGIN TRY
        EXEC dbo.sp_assert_approver @user_id;
        IF @reason IS NULL OR LEN(LTRIM(RTRIM(@reason))) = 0
        BEGIN THROW 50053, N''BR-08: Hủy phiếu phải ghi lý do'', 1; END
        IF @doc NOT IN (''IMPORT_ORDER'',''EXPORT_ORDER'')
        BEGIN THROW 50054, N''Chỉ hủy được phiếu nhập hoặc phiếu xuất'', 1; END

        BEGIN TRAN;
        IF @doc = ''IMPORT_ORDER''
            SELECT @status = status FROM dbo.import_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        ELSE
            SELECT @status = status FROM dbo.export_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;

        IF @status IS NULL       BEGIN THROW 50050, N''Không tìm thấy phiếu'', 1; END
        IF @status <> ''APPROVED'' BEGIN THROW 50055, N''Chỉ phiếu Đã duyệt mới được hủy'', 1; END

        IF @doc = ''IMPORT_ORDER''        -- hủy phiếu nhập => giảm tồn
            INSERT INTO @lines (product_id, delta)
            SELECT product_id, -SUM(quantity)
              FROM dbo.import_order_details WHERE import_order_id = @id
             GROUP BY product_id;
        ELSE                            -- hủy phiếu xuất => tăng tồn
            INSERT INTO @lines (product_id, delta)
            SELECT product_id, SUM(quantity)
              FROM dbo.export_order_details WHERE export_order_id = @id
             GROUP BY product_id;

        EXEC dbo.sp_apply_stock_delta @lines = @lines, @type = ''REVERSAL'', @ref_type = @doc,
             @ref_id = @id, @user_id = @user_id, @context = N''BR-08: Không thể hủy vì tồn sẽ âm'';

        IF @doc = ''IMPORT_ORDER''
            UPDATE dbo.import_orders SET status = ''CANCELLED'' WHERE id = @id;
        ELSE
            UPDATE dbo.export_orders SET status = ''CANCELLED'' WHERE id = @id;

        EXEC dbo.sp_log_status @doc, @id, ''APPROVED'', ''CANCELLED'', @reason, @user_id;
        SET @meta = (SELECT @reason AS reason FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        EXEC dbo.sp_audit @user_id, ''CANCEL'', @doc, @id, @meta;
        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK;
        THROW;
    END CATCH
END';
        EXEC sys.sp_executesql N'-- DUYỆT KIỂM KÊ (FR10.5, FR10.6, BR-12)
--   Cộng phần CHÊNH LỆCH vào tồn hiện tại (không ghi đè bằng số thực tế).
CREATE   PROCEDURE dbo.sp_approve_stock_take @id INT, @user_id INT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @status VARCHAR(10);
    DECLARE @lines dbo.StockDeltaTable;
    BEGIN TRY
        EXEC dbo.sp_assert_approver @user_id;
        BEGIN TRAN;
        SELECT @status = status FROM dbo.stock_takes WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        IF @status IS NULL    BEGIN THROW 50044, N''Không tìm thấy phiếu kiểm kê'', 1; END
        IF @status <> ''PENDING'' BEGIN THROW 50047, N''Chỉ phiếu Chờ duyệt mới được duyệt'', 1; END

        INSERT INTO @lines (product_id, delta)
        SELECT product_id, difference
          FROM dbo.stock_take_details
         WHERE stock_take_id = @id AND difference <> 0;

        EXEC dbo.sp_apply_stock_delta @lines = @lines, @type = ''STOCKTAKE_ADJUST'', @ref_type = ''STOCK_TAKE'',
             @ref_id = @id, @user_id = @user_id, @context = N''Điều chỉnh làm tồn âm'';

        UPDATE dbo.stock_takes SET status = ''APPROVED'', approved_by = @user_id WHERE id = @id;
        EXEC dbo.sp_log_status ''STOCK_TAKE'', @id, ''PENDING'', ''APPROVED'', NULL, @user_id;
        EXEC dbo.sp_audit @user_id, ''ADJUST'', ''STOCKTAKE'', @id;
        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK;
        THROW;
    END CATCH
END';
        EXEC sys.sp_executesql N'-- DUYỆT PHIẾU NHẬP (FR6.3, FR6.4, BR-05, BR-13): cộng tồn + StockMovement
CREATE   PROCEDURE dbo.sp_approve_import_order @id INT, @user_id INT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @status VARCHAR(10);
    DECLARE @lines dbo.StockDeltaTable;
    BEGIN TRY
        EXEC dbo.sp_assert_approver @user_id;
        BEGIN TRAN;
        SELECT @status = status FROM dbo.import_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        IF @status IS NULL    BEGIN THROW 50040, N''Không tìm thấy phiếu nhập'', 1; END
        IF @status <> ''PENDING'' BEGIN THROW 50047, N''Chỉ phiếu Chờ duyệt mới được duyệt'', 1; END

        INSERT INTO @lines (product_id, delta)
        SELECT product_id, SUM(quantity)
          FROM dbo.import_order_details WHERE import_order_id = @id
         GROUP BY product_id;

        EXEC dbo.sp_apply_stock_delta @lines = @lines, @type = ''IMPORT'', @ref_type = ''IMPORT_ORDER'',
             @ref_id = @id, @user_id = @user_id, @context = N''Lỗi cập nhật tồn'';

        UPDATE dbo.import_orders SET status = ''APPROVED'', approved_by = @user_id WHERE id = @id;
        EXEC dbo.sp_log_status ''IMPORT_ORDER'', @id, ''PENDING'', ''APPROVED'', NULL, @user_id;
        EXEC dbo.sp_audit @user_id, ''APPROVE'', ''IMPORT'', @id;
        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK;
        THROW;
    END CATCH
END';
        EXEC sys.sp_executesql N'-- DUYỆT PHIẾU XUẤT (FR7.3, FR7.4, FR7.6, BR-06, BR-15)
--   Kiểm tra tồn lần 2 trong transaction, sau khi đã khóa dòng tồn.
--   Thiếu tồn -> lỗi -> ROLLBACK, phiếu giữ nguyên Chờ duyệt.
CREATE   PROCEDURE dbo.sp_approve_export_order @id INT, @user_id INT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @status VARCHAR(10), @type VARCHAR(10), @mtype VARCHAR(20), @meta NVARCHAR(MAX);
    DECLARE @lines dbo.StockDeltaTable;
    BEGIN TRY
        EXEC dbo.sp_assert_approver @user_id;
        BEGIN TRAN;
        SELECT @status = status, @type = type
          FROM dbo.export_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        IF @status IS NULL    BEGIN THROW 50043, N''Không tìm thấy phiếu xuất'', 1; END
        IF @status <> ''PENDING'' BEGIN THROW 50047, N''Chỉ phiếu Chờ duyệt mới được duyệt'', 1; END

        SET @mtype = CASE @type WHEN ''DELIVERY'' THEN ''EXPORT_DELIVERY''
                                WHEN ''DAMAGE''   THEN ''EXPORT_DAMAGE''
                                ELSE ''EXPORT_EXPIRED'' END;

        INSERT INTO @lines (product_id, delta)
        SELECT product_id, -SUM(quantity)
          FROM dbo.export_order_details WHERE export_order_id = @id
         GROUP BY product_id;

        EXEC dbo.sp_apply_stock_delta @lines = @lines, @type = @mtype, @ref_type = ''EXPORT_ORDER'',
             @ref_id = @id, @user_id = @user_id, @context = N''BR-15: Không đủ tồn kho'';

        UPDATE dbo.export_orders SET status = ''APPROVED'', approved_by = @user_id WHERE id = @id;
        EXEC dbo.sp_log_status ''EXPORT_ORDER'', @id, ''PENDING'', ''APPROVED'', NULL, @user_id;
        SET @meta = (SELECT @type AS [type] FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        EXEC dbo.sp_audit @user_id, ''APPROVE'', ''EXPORT'', @id, @meta;
        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK;
        THROW;
    END CATCH
END';
        EXEC sys.sp_executesql N'CREATE   PROCEDURE dbo.sp_log_status
    @doc VARCHAR(20), @id INT, @old VARCHAR(10), @new VARCHAR(10),
    @reason NVARCHAR(500), @user_id INT
AS
BEGIN
    SET NOCOUNT ON;
    INSERT INTO dbo.status_history (document_type, document_id, old_status, new_status, reason, changed_by)
    VALUES (@doc, @id, @old, @new, @reason, @user_id);
END';
        EXEC sys.sp_executesql N'-- TRẢ VỀ NHÁP (FR5.5): REJECTED -> DRAFT để chỉnh sửa và gửi lại
CREATE   PROCEDURE dbo.sp_reopen_order @doc VARCHAR(20), @id INT, @user_id INT
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @status VARCHAR(10);
    BEGIN TRY
        BEGIN TRAN;
        IF @doc = ''IMPORT_ORDER''
            SELECT @status = status FROM dbo.import_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        ELSE IF @doc = ''EXPORT_ORDER''
            SELECT @status = status FROM dbo.export_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        ELSE IF @doc = ''STOCK_TAKE''
            SELECT @status = status FROM dbo.stock_takes   WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        ELSE
        BEGIN THROW 50049, N''Loại phiếu không hợp lệ'', 1; END

        IF @status IS NULL        BEGIN THROW 50050, N''Không tìm thấy phiếu'', 1; END
        IF @status <> ''REJECTED''  BEGIN THROW 50052, N''Chỉ phiếu Bị từ chối mới được trả về Nháp'', 1; END

        IF @doc = ''IMPORT_ORDER''
            UPDATE dbo.import_orders SET status = ''DRAFT'' WHERE id = @id;
        ELSE IF @doc = ''EXPORT_ORDER''
            UPDATE dbo.export_orders SET status = ''DRAFT'' WHERE id = @id;
        ELSE
            UPDATE dbo.stock_takes   SET status = ''DRAFT'' WHERE id = @id;

        EXEC dbo.sp_log_status @doc, @id, ''REJECTED'', ''DRAFT'', NULL, @user_id;
        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK;
        THROW;
    END CATCH
END';
        EXEC sys.sp_executesql N'-- TỪ CHỐI (FR5.4, BR-07): PENDING -> REJECTED, bắt buộc có lý do
--   @doc: ''IMPORT_ORDER'' | ''EXPORT_ORDER'' | ''STOCK_TAKE''
CREATE   PROCEDURE dbo.sp_reject_order
    @doc VARCHAR(20), @id INT, @user_id INT, @reason NVARCHAR(500)
AS
BEGIN
    SET NOCOUNT ON; SET XACT_ABORT ON;
    DECLARE @status VARCHAR(10), @meta NVARCHAR(MAX);
    BEGIN TRY
        EXEC dbo.sp_assert_approver @user_id;
        IF @reason IS NULL OR LEN(LTRIM(RTRIM(@reason))) = 0
        BEGIN THROW 50048, N''BR-07: Từ chối phiếu phải kèm lý do'', 1; END

        BEGIN TRAN;
        IF @doc = ''IMPORT_ORDER''
            SELECT @status = status FROM dbo.import_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        ELSE IF @doc = ''EXPORT_ORDER''
            SELECT @status = status FROM dbo.export_orders WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        ELSE IF @doc = ''STOCK_TAKE''
            SELECT @status = status FROM dbo.stock_takes   WITH (UPDLOCK, HOLDLOCK) WHERE id = @id;
        ELSE
        BEGIN THROW 50049, N''Loại phiếu không hợp lệ'', 1; END

        IF @status IS NULL      BEGIN THROW 50050, N''Không tìm thấy phiếu'', 1; END
        IF @status <> ''PENDING'' BEGIN THROW 50051, N''Chỉ phiếu Chờ duyệt mới được từ chối'', 1; END

        IF @doc = ''IMPORT_ORDER''
            UPDATE dbo.import_orders SET status = ''REJECTED'', rejection_reason = @reason WHERE id = @id;
        ELSE IF @doc = ''EXPORT_ORDER''
            UPDATE dbo.export_orders SET status = ''REJECTED'', rejection_reason = @reason WHERE id = @id;
        ELSE
            UPDATE dbo.stock_takes   SET status = ''REJECTED'', rejection_reason = @reason WHERE id = @id;

        EXEC dbo.sp_log_status @doc, @id, ''PENDING'', ''REJECTED'', @reason, @user_id;
        SET @meta = (SELECT @reason AS reason FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        EXEC dbo.sp_audit @user_id, ''REJECT'', @doc, @id, @meta;
        COMMIT;
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0 ROLLBACK;
        THROW;
    END CATCH
END';
        EXEC sys.sp_executesql N'/* #####################################################################
   3. TRIGGER
   Mẫu xử lý lỗi: ROLLBACK giao dịch hiện tại rồi THROW, nên phía gọi
   (procedure / ứng dụng) nhận được lỗi 5xxxx kèm thông báo tiếng Việt.
   ##################################################################### */

-- 3.1 Tự tạo dòng tồn kho = 0 khi thêm sản phẩm
CREATE   TRIGGER [dbo].[trg_products_ai] ON [dbo].[products]
AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    INSERT INTO dbo.inventory (product_id, quantity)
    SELECT id, 0 FROM inserted;
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[products] ENABLE TRIGGER [trg_products_ai]';
        EXEC sys.sp_executesql N'-- 3.9 BR-17: StockMovement / StatusHistory / AuditLog là append-only
CREATE   TRIGGER [dbo].[trg_sm_block] ON [dbo].[stock_movements]
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    THROW 50023, N''BR-17: Không được sửa/xóa StockMovement'', 1;
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_movements] ENABLE TRIGGER [trg_sm_block]';
        EXEC sys.sp_executesql N'-- 3.2 Tự cập nhật users.updated_at
CREATE   TRIGGER [dbo].[trg_users_au] ON [dbo].[users]
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF TRIGGER_NESTLEVEL(OBJECT_ID(N''dbo.trg_users_au'')) > 1 RETURN;
    UPDATE u SET updated_at = dbo.fn_now()
      FROM dbo.users u JOIN inserted i ON i.id = u.id;
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[users] ENABLE TRIGGER [trg_users_au]';
        EXEC sys.sp_executesql N'CREATE   TRIGGER [dbo].[trg_sh_block] ON [dbo].[status_history]
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    THROW 50024, N''BR-17: Không được sửa/xóa StatusHistory'', 1;
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[status_history] ENABLE TRIGGER [trg_sh_block]';
        EXEC sys.sp_executesql N'-- 3.3 Chi tiết phiếu nhập: BR-04 (chỉ Nháp), BR-09 (SP ngừng KD), BR-14 (has_expiry => expiry_date)
CREATE   TRIGGER [dbo].[trg_iod_iud] ON [dbo].[import_order_details]
AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted) RETURN;

    IF EXISTS (SELECT 1
                 FROM (SELECT import_order_id FROM inserted
                       UNION
                       SELECT import_order_id FROM deleted) x
                 JOIN dbo.import_orders o ON o.id = x.import_order_id
                WHERE o.status <> ''DRAFT'')
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50010, N''BR-04: Chỉ phiếu ở trạng thái Nháp mới được sửa/xóa chi tiết'', 1;
    END

    IF EXISTS (SELECT 1
                 FROM inserted i
                 JOIN dbo.products p ON p.id = i.product_id
                 LEFT JOIN deleted d ON d.id = i.id
                WHERE p.status <> ''ACTIVE''
                  AND (d.id IS NULL OR d.product_id <> i.product_id))
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50011, N''BR-09: Sản phẩm ngừng kinh doanh không được chọn cho giao dịch mới'', 1;
    END

    IF EXISTS (SELECT 1
                 FROM inserted i
                 JOIN dbo.products p ON p.id = i.product_id
                WHERE p.has_expiry = 1 AND i.expiry_date IS NULL)
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50012, N''BR-14: Sản phẩm có quản lý HSD bắt buộc nhập expiry_date'', 1;
    END
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_order_details] ENABLE TRIGGER [trg_iod_iud]';
        EXEC sys.sp_executesql N'-- 3.8 BR-17: chỉ phiếu Nháp mới được xóa vật lý
CREATE   TRIGGER [dbo].[trg_io_ad] ON [dbo].[import_orders]
AFTER DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM deleted WHERE status <> ''DRAFT'')
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50020, N''BR-17: Chỉ phiếu Nháp mới được xóa'', 1;
    END
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders] ENABLE TRIGGER [trg_io_ad]';
        EXEC sys.sp_executesql N'-- 3.7 Máy trạng thái phiếu (FR5.1):
--     DRAFT -> PENDING -> APPROVED | REJECTED ; REJECTED -> DRAFT ; APPROVED -> CANCELLED
--     (phiếu kiểm kê không có bước hủy)
CREATE   TRIGGER [dbo].[trg_io_au] ON [dbo].[import_orders]
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT UPDATE(status) RETURN;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.id = i.id
                WHERE i.status <> d.status
                  AND NOT (   (d.status = ''DRAFT''    AND i.status = ''PENDING'')
                           OR (d.status = ''PENDING''  AND i.status IN (''APPROVED'',''REJECTED''))
                           OR (d.status = ''REJECTED'' AND i.status = ''DRAFT'')
                           OR (d.status = ''APPROVED'' AND i.status = ''CANCELLED'')))
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50017, N''FR5.1: Chuyển trạng thái phiếu nhập không hợp lệ'', 1;
    END
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[import_orders] ENABLE TRIGGER [trg_io_au]';
        EXEC sys.sp_executesql N'-- 3.4 Chi tiết phiếu xuất: BR-04, BR-09
CREATE   TRIGGER [dbo].[trg_eod_iud] ON [dbo].[export_order_details]
AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted) RETURN;

    IF EXISTS (SELECT 1
                 FROM (SELECT export_order_id FROM inserted
                       UNION
                       SELECT export_order_id FROM deleted) x
                 JOIN dbo.export_orders o ON o.id = x.export_order_id
                WHERE o.status <> ''DRAFT'')
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50013, N''BR-04: Chỉ phiếu ở trạng thái Nháp mới được sửa/xóa chi tiết'', 1;
    END

    IF EXISTS (SELECT 1
                 FROM inserted i
                 JOIN dbo.products p ON p.id = i.product_id
                 LEFT JOIN deleted d ON d.id = i.id
                WHERE p.status <> ''ACTIVE''
                  AND (d.id IS NULL OR d.product_id <> i.product_id))
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50014, N''BR-09: Sản phẩm ngừng kinh doanh không được chọn cho giao dịch mới'', 1;
    END
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_order_details] ENABLE TRIGGER [trg_eod_iud]';
        EXEC sys.sp_executesql N'CREATE   TRIGGER [dbo].[trg_eo_ad] ON [dbo].[export_orders]
AFTER DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM deleted WHERE status <> ''DRAFT'')
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50021, N''BR-17: Chỉ phiếu Nháp mới được xóa'', 1;
    END
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders] ENABLE TRIGGER [trg_eo_ad]';
        EXEC sys.sp_executesql N'-- 3.6 Phiếu xuất: chỉ Admin/Manager được lập phiếu DAMAGE / EXPIRED
CREATE   TRIGGER [dbo].[trg_eo_ai] ON [dbo].[export_orders]
AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1
                 FROM inserted i
                 LEFT JOIN dbo.users u ON u.id = i.created_by
                WHERE i.type IN (''DAMAGE'',''EXPIRED'')
                  AND ISNULL(u.role, '''') NOT IN (''ADMIN'',''MANAGER''))
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50016, N''Chỉ Admin/Manager được lập phiếu hư hỏng/hết hạn'', 1;
    END
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders] ENABLE TRIGGER [trg_eo_ai]';
        EXEC sys.sp_executesql N'CREATE   TRIGGER [dbo].[trg_eo_au] ON [dbo].[export_orders]
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT UPDATE(status) RETURN;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.id = i.id
                WHERE i.status <> d.status
                  AND NOT (   (d.status = ''DRAFT''    AND i.status = ''PENDING'')
                           OR (d.status = ''PENDING''  AND i.status IN (''APPROVED'',''REJECTED''))
                           OR (d.status = ''REJECTED'' AND i.status = ''DRAFT'')
                           OR (d.status = ''APPROVED'' AND i.status = ''CANCELLED'')))
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50018, N''FR5.1: Chuyển trạng thái phiếu xuất không hợp lệ'', 1;
    END
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[export_orders] ENABLE TRIGGER [trg_eo_au]';
        EXEC sys.sp_executesql N'CREATE   TRIGGER [dbo].[trg_al_block] ON [dbo].[audit_logs]
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    THROW 50025, N''BR-17: Không được sửa/xóa AuditLog'', 1;
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[audit_logs] ENABLE TRIGGER [trg_al_block]';
        EXEC sys.sp_executesql N'-- 3.5 Chi tiết kiểm kê: chỉ sửa khi phiếu Nháp
CREATE   TRIGGER [dbo].[trg_std_iud] ON [dbo].[stock_take_details]
AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted) RETURN;

    IF EXISTS (SELECT 1
                 FROM (SELECT stock_take_id FROM inserted
                       UNION
                       SELECT stock_take_id FROM deleted) x
                 JOIN dbo.stock_takes s ON s.id = x.stock_take_id
                WHERE s.status <> ''DRAFT'')
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50015, N''BR-04: Chỉ phiếu ở trạng thái Nháp mới được sửa/xóa chi tiết'', 1;
    END
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_take_details] ENABLE TRIGGER [trg_std_iud]';
        EXEC sys.sp_executesql N'CREATE   TRIGGER [dbo].[trg_st_ad] ON [dbo].[stock_takes]
AFTER DELETE
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM deleted WHERE status <> ''DRAFT'')
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50022, N''BR-17: Chỉ phiếu Nháp mới được xóa'', 1;
    END
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes] ENABLE TRIGGER [trg_st_ad]';
        EXEC sys.sp_executesql N'CREATE   TRIGGER [dbo].[trg_st_au] ON [dbo].[stock_takes]
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;
    IF NOT UPDATE(status) RETURN;
    IF EXISTS (SELECT 1 FROM inserted i JOIN deleted d ON d.id = i.id
                WHERE i.status <> d.status
                  AND NOT (   (d.status = ''DRAFT''    AND i.status = ''PENDING'')
                           OR (d.status = ''PENDING''  AND i.status IN (''APPROVED'',''REJECTED''))
                           OR (d.status = ''REJECTED'' AND i.status = ''DRAFT'')))
    BEGIN
        IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        THROW 50019, N''FR5.1: Chuyển trạng thái phiếu kiểm kê không hợp lệ'', 1;
    END
END';
        EXEC sys.sp_executesql N'ALTER TABLE [dbo].[stock_takes] ENABLE TRIGGER [trg_st_au]';
        PRINT 'Created the complete MVC schema.';
    END;

-- WMS_UPGRADE_BEGIN
    IF OBJECT_ID(N'dbo.refresh_sessions', N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.refresh_sessions (
            id VARCHAR(32) NOT NULL CONSTRAINT pk_refresh_sessions PRIMARY KEY,
            user_id INT NOT NULL,
            expires_at DATETIME2(0) NOT NULL,
            created_at DATETIME2(0) NOT NULL CONSTRAINT df_refresh_sessions_created DEFAULT (SYSUTCDATETIME()),
            revoked_at DATETIME2(0) NULL,
            CONSTRAINT fk_refresh_sessions_user FOREIGN KEY (user_id) REFERENCES dbo.users(id)
        );
        CREATE INDEX idx_refresh_sessions_user_id ON dbo.refresh_sessions(user_id);
    END;

    IF EXISTS (
        SELECT 1 FROM sys.foreign_keys
        WHERE referenced_object_id = OBJECT_ID(N'dbo.revoked_tokens')
    ) OR EXISTS (
        SELECT 1 FROM sys.sql_expression_dependencies
        WHERE referenced_id IN (OBJECT_ID(N'dbo.revoked_tokens'), OBJECT_ID(N'dbo.refresh_sessions'))
    )
        THROW 50103, 'Stop: unexpected database dependencies require another review.', 1;

    IF OBJECT_ID(N'dbo.revoked_tokens', N'U') IS NOT NULL
    BEGIN
        EXEC sys.sp_executesql N'
            IF EXISTS (SELECT 1 FROM dbo.revoked_tokens WITH (TABLOCKX, HOLDLOCK))
                THROW 50104, ''Stop: JWT denylist is not empty; obtain approval for its data first.'', 1;
            DROP TABLE dbo.revoked_tokens;';
    END;

    IF COL_LENGTH(N'dbo.refresh_sessions', N'token_hash') IS NOT NULL
    BEGIN
        IF EXISTS (
            SELECT 1 FROM sys.key_constraints
            WHERE parent_object_id = OBJECT_ID(N'dbo.refresh_sessions')
              AND name = N'uq_refresh_sessions_token_hash'
        )
            ALTER TABLE dbo.refresh_sessions DROP CONSTRAINT uq_refresh_sessions_token_hash;
        ALTER TABLE dbo.refresh_sessions DROP COLUMN token_hash;
    END;
-- WMS_UPGRADE_END

    COMMIT TRANSACTION;
    PRINT 'Database is ready for MVC. Business data and cookie sessions preserved.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO

USE master;
GO

IF DB_ID('ProcVaultDemo') IS NOT NULL
BEGIN
    ALTER DATABASE ProcVaultDemo SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE ProcVaultDemo;
END
GO

CREATE DATABASE ProcVaultDemo;
GO
 
-- Seeds a small, made-up order-management schema with objects for ProcVault to track.
-- Includes deliberate edge cases:
--   * an encrypted procedure            (edge case 4: definition is NULL)
--   * a second schema "sales"           (edge case 6: folder per schema)
--   * a name with a slash and a space   (edge case 6: file-name sanitizing)
-- Safe to re-run (CREATE OR ALTER needs SQL Server 2016 SP1 or later).

USE ProcVaultDemo;
GO

-------------------------------------------------------------------------------
-- Tables (not tracked by ProcVault v1, but the objects below need them)
-------------------------------------------------------------------------------
IF OBJECT_ID('dbo.Customers') IS NULL
CREATE TABLE dbo.Customers (
    CustomerId   int IDENTITY PRIMARY KEY,
    Name         nvarchar(100) NOT NULL,
    Email        nvarchar(200) NOT NULL,
    IsActive     bit NOT NULL DEFAULT 1,
    CreatedAt    datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
);

IF OBJECT_ID('dbo.Products') IS NULL
CREATE TABLE dbo.Products (
    ProductId    int IDENTITY PRIMARY KEY,
    Name         nvarchar(100) NOT NULL,
    UnitPrice    decimal(10,2) NOT NULL
);

IF OBJECT_ID('dbo.Orders') IS NULL
CREATE TABLE dbo.Orders (
    OrderId      int IDENTITY PRIMARY KEY,
    CustomerId   int NOT NULL REFERENCES dbo.Customers(CustomerId),
    OrderDate    datetime2 NOT NULL DEFAULT SYSUTCDATETIME(),
    Status       varchar(20) NOT NULL DEFAULT 'New',
    Total        decimal(12,2) NOT NULL DEFAULT 0
);

IF OBJECT_ID('dbo.OrderItems') IS NULL
CREATE TABLE dbo.OrderItems (
    OrderItemId  int IDENTITY PRIMARY KEY,
    OrderId      int NOT NULL REFERENCES dbo.Orders(OrderId),
    ProductId    int NOT NULL REFERENCES dbo.Products(ProductId),
    Quantity     int NOT NULL,
    UnitPrice    decimal(10,2) NOT NULL
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.schemas WHERE name = 'sales')
    EXEC('CREATE SCHEMA sales');
GO

-------------------------------------------------------------------------------
-- Functions
-------------------------------------------------------------------------------
CREATE OR ALTER FUNCTION dbo.fn_GetOrderTotal (@OrderId int)
RETURNS decimal(12,2)
AS
BEGIN
    RETURN (SELECT ISNULL(SUM(Quantity * UnitPrice), 0)
            FROM dbo.OrderItems
            WHERE OrderId = @OrderId);
END
GO

CREATE OR ALTER FUNCTION dbo.fn_OrdersInRange (@From date, @To date)
RETURNS TABLE
AS
RETURN
    SELECT OrderId, CustomerId, OrderDate, Total
    FROM dbo.Orders
    WHERE OrderDate >= @From AND OrderDate < @To;
GO

-------------------------------------------------------------------------------
-- Procedures
-------------------------------------------------------------------------------
CREATE OR ALTER PROCEDURE dbo.usp_GetCustomerById
    @CustomerId int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT CustomerId, Name, Email, IsActive, CreatedAt
    FROM dbo.Customers
    WHERE CustomerId = @CustomerId;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_GetOrdersByCustomer
    @CustomerId int,
    @Status     varchar(20) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SELECT OrderId, OrderDate, Status, Total
    FROM dbo.Orders
    WHERE CustomerId = @CustomerId
      AND (@Status IS NULL OR Status = @Status)
    ORDER BY OrderDate DESC;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_CreateOrder
    @CustomerId int,
    @OrderId    int OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    INSERT INTO dbo.Orders (CustomerId) VALUES (@CustomerId);
    SET @OrderId = SCOPE_IDENTITY();
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_RecalculateOrderTotal
    @OrderId int
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.Orders
    SET Total = dbo.fn_GetOrderTotal(@OrderId)
    WHERE OrderId = @OrderId;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_AddOrderItem
    @OrderId   int,
    @ProductId int,
    @Quantity  int
AS
BEGIN
    SET NOCOUNT ON;
    INSERT INTO dbo.OrderItems (OrderId, ProductId, Quantity, UnitPrice)
    SELECT @OrderId, ProductId, @Quantity, UnitPrice
    FROM dbo.Products
    WHERE ProductId = @ProductId;

    EXEC dbo.usp_RecalculateOrderTotal @OrderId = @OrderId;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_UpdateOrderStatus
    @OrderId int,
    @Status  varchar(20)
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.Orders SET Status = @Status WHERE OrderId = @OrderId;
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_SearchProducts
    @Term nvarchar(100)
AS
BEGIN
    SET NOCOUNT ON;
    SELECT ProductId, Name, UnitPrice
    FROM dbo.Products
    WHERE Name LIKE @Term + N'%';
END
GO

CREATE OR ALTER PROCEDURE dbo.usp_DeactivateCustomer
    @CustomerId int
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE dbo.Customers SET IsActive = 0 WHERE CustomerId = @CustomerId;
END
GO

CREATE OR ALTER PROCEDURE sales.usp_GetDailySales
    @Day date
AS
BEGIN
    SET NOCOUNT ON;
    SELECT COUNT(*) AS Orders, SUM(Total) AS Revenue
    FROM dbo.Orders
    WHERE OrderDate >= @Day AND OrderDate < DATEADD(DAY, 1, @Day);
END
GO

CREATE OR ALTER PROCEDURE sales.usp_GetTopCustomers
    @Top int = 10
AS
BEGIN
    SET NOCOUNT ON;
    SELECT TOP (@Top) c.CustomerId, c.Name, SUM(o.Total) AS Revenue
    FROM dbo.Customers c
    JOIN dbo.Orders o ON o.CustomerId = c.CustomerId
    GROUP BY c.CustomerId, c.Name
    ORDER BY Revenue DESC;
END
GO

-- Edge case 6: slash and space in the name. A naive file writer would create a folder here.
CREATE OR ALTER PROCEDURE sales.[usp_Report/Monthly Summary]
    @Year int,
    @Month int
AS
BEGIN
    SET NOCOUNT ON;
    SELECT COUNT(*) AS Orders, SUM(Total) AS Revenue
    FROM dbo.Orders
    WHERE YEAR(OrderDate) = @Year AND MONTH(OrderDate) = @Month;
END
GO

-- Edge case 4: encrypted. sys.sql_modules.definition will be NULL.
CREATE OR ALTER PROCEDURE dbo.usp_SecretPricing
    @ProductId int
WITH ENCRYPTION
AS
BEGIN
    SET NOCOUNT ON;
    SELECT ProductId, UnitPrice * 0.85 AS PartnerPrice
    FROM dbo.Products
    WHERE ProductId = @ProductId;
END
GO

-------------------------------------------------------------------------------
-- Views
-------------------------------------------------------------------------------
CREATE OR ALTER VIEW dbo.vw_ActiveCustomers
AS
    SELECT CustomerId, Name, Email
    FROM dbo.Customers
    WHERE IsActive = 1;
GO

CREATE OR ALTER VIEW dbo.vw_OrderSummary
AS
    SELECT o.OrderId, c.Name AS CustomerName, o.OrderDate, o.Status, o.Total
    FROM dbo.Orders o
    JOIN dbo.Customers c ON c.CustomerId = o.CustomerId;
GO

-------------------------------------------------------------------------------
-- Quick check: you should see 16 rows, one with a NULL definition.
-------------------------------------------------------------------------------
SELECT s.name AS [schema], o.name, o.type_desc,
       CASE WHEN m.definition IS NULL THEN 'ENCRYPTED' ELSE 'ok' END AS definition
FROM sys.objects o
JOIN sys.schemas s ON s.schema_id = o.schema_id
JOIN sys.sql_modules m ON m.object_id = o.object_id
WHERE o.is_ms_shipped = 0
ORDER BY s.name, o.name;
GO
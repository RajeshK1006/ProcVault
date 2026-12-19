-- ProcVault event mode: records every CREATE / ALTER / DROP / RENAME of a procedure, view or function
-- the moment it happens, with the login that ran it.
--
-- Run once per database you want in event mode (change the USE line), then set
-- "Mode": "Events" for that database in the Worker's configuration.
-- Needs db_owner (or ALTER ANY DATABASE DDL TRIGGER + CREATE TABLE) to install.
-- Safe to re-run.

USE ProcVaultDemo;
GO

-------------------------------------------------------------------------------
-- 1. Audit table: one row per DDL event. Id is the bookmark ProcVault reads from.
-------------------------------------------------------------------------------
IF OBJECT_ID(N'dbo.ProcVaultDdlAudit', N'U') IS NULL
CREATE TABLE dbo.ProcVaultDdlAudit
(
    Id            bigint IDENTITY(1, 1) NOT NULL CONSTRAINT PK_ProcVaultDdlAudit PRIMARY KEY,
    EventTimeUtc  datetime2(3)  NOT NULL CONSTRAINT DF_ProcVaultDdlAudit_EventTimeUtc DEFAULT SYSUTCDATETIME(),
    EventType     nvarchar(64)  NOT NULL,   -- CREATE_PROCEDURE, ALTER_VIEW, DROP_FUNCTION, RENAME ...
    SchemaName    sysname       NULL,
    ObjectName    sysname       NULL,
    ObjectType    nvarchar(64)  NULL,       -- PROCEDURE, VIEW, FUNCTION
    NewObjectName sysname       NULL,       -- only for RENAME
    LoginName     sysname       NOT NULL,   -- who ran it
    HostName      nvarchar(128) NULL,       -- from which machine
    ProgramName   nvarchar(128) NULL,       -- from which tool (SSMS, an app ...)
    CommandText   nvarchar(max) NULL        -- the full statement; NULL for WITH ENCRYPTION objects
);
GO

-------------------------------------------------------------------------------
-- 2. DDL trigger. Rules it follows, because an audit must never break a deployment:
--    * It only INSERTs one row. No emails, no logic: ProcVault does the work later, outside
--      the developer's transaction.
--    * If the audit table is missing, it does nothing and the developer's DDL still succeeds.
--    * EXECUTE AS 'dbo': a developer allowed to ALTER a procedure doesn't also need INSERT
--      permission on the audit table. The real login is still recorded (from EVENTDATA).
--    * XACT_ABORT OFF + TRY/CATCH: an unexpected error while auditing is swallowed instead of
--      rolling back the developer's change.
--    * Encrypted objects: their text is not stored, so the audit can't leak code that was
--      deliberately hidden.
-------------------------------------------------------------------------------
CREATE OR ALTER TRIGGER ProcVault_DdlAudit
ON DATABASE
WITH EXECUTE AS 'dbo'
FOR DDL_PROCEDURE_EVENTS, DDL_VIEW_EVENTS, DDL_FUNCTION_EVENTS, RENAME
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT OFF;

    IF OBJECT_ID(N'dbo.ProcVaultDdlAudit', N'U') IS NULL
        RETURN;

    BEGIN TRY
        DECLARE @event      xml           = EVENTDATA();
        DECLARE @eventType  nvarchar(64)  = @event.value('(/EVENT_INSTANCE/EventType)[1]',  'nvarchar(64)');
        DECLARE @objectType nvarchar(64)  = @event.value('(/EVENT_INSTANCE/ObjectType)[1]', 'nvarchar(64)');
        DECLARE @schema     sysname       = @event.value('(/EVENT_INSTANCE/SchemaName)[1]', 'sysname');
        DECLARE @object     sysname       = @event.value('(/EVENT_INSTANCE/ObjectName)[1]', 'sysname');
        DECLARE @command    nvarchar(max) = @event.value('(/EVENT_INSTANCE/TSQLCommand/CommandText)[1]', 'nvarchar(max)');

        -- RENAME also fires for tables and columns: keep only the object types ProcVault tracks.
        IF @eventType = N'RENAME' AND ISNULL(@objectType, N'') NOT IN (N'PROCEDURE', N'VIEW', N'FUNCTION')
            RETURN;

        -- The trigger runs after the change, so a just-created/altered object is visible here.
        IF OBJECTPROPERTY(OBJECT_ID(QUOTENAME(@schema) + N'.' + QUOTENAME(@object)), 'IsEncrypted') = 1
            SET @command = NULL;

        INSERT INTO dbo.ProcVaultDdlAudit
            (EventType, SchemaName, ObjectName, ObjectType, NewObjectName, LoginName, HostName, ProgramName, CommandText)
        VALUES
            (@eventType, @schema, @object, @objectType,
             @event.value('(/EVENT_INSTANCE/NewObjectName)[1]', 'sysname'),
             @event.value('(/EVENT_INSTANCE/LoginName)[1]', 'sysname'),
             HOST_NAME(), APP_NAME(), @command);
    END TRY
    BEGIN CATCH
        -- Never block the developer's change because auditing failed.
    END CATCH
END;
GO

-------------------------------------------------------------------------------
-- 3. Quick check: ALTER any procedure, then look at the newest rows.
-------------------------------------------------------------------------------
SELECT TOP (10) Id, EventTimeUtc, EventType, SchemaName, ObjectName, LoginName, HostName, ProgramName
FROM dbo.ProcVaultDdlAudit
ORDER BY Id DESC;
GO

-------------------------------------------------------------------------------
-- To remove event mode from this database:
--   DROP TRIGGER ProcVault_DdlAudit ON DATABASE;
--   DROP TABLE dbo.ProcVaultDdlAudit;
-------------------------------------------------------------------------------
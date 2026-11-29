-- ProcVault demo database. Run in SSMS against your LOCAL SQL Server only.
-- Safe to re-run: drops and recreates the demo database.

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

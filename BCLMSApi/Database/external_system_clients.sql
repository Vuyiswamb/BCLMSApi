SET XACT_ABORT ON;
BEGIN TRANSACTION;

-- Run this script before home_affairs_lookups.sql because the lookup table
-- references dbo.ExternalSystemUsers.

IF OBJECT_ID(N'dbo.ExternalSystemUsers', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ExternalSystemUsers
    (
        ExternalSystemUserId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ExternalSystemUsers PRIMARY KEY,
        UserName NVARCHAR(150) NOT NULL CONSTRAINT UQ_ExternalSystemUsers_UserName UNIQUE,
        DisplayName NVARCHAR(150) NOT NULL,
        IsActive BIT NOT NULL CONSTRAINT DF_ExternalSystemUsers_IsActive DEFAULT (1),
        CreatedDate DATETIME2(0) NOT NULL CONSTRAINT DF_ExternalSystemUsers_CreatedDate DEFAULT (SYSUTCDATETIME())
    );
END;

IF OBJECT_ID('dbo.ExternalSystemClients', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ExternalSystemClients
    (
        ExternalSystemClientId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ExternalSystemClients PRIMARY KEY,
        ExternalSystemUserId INT NOT NULL,
        SystemName NVARCHAR(150) NOT NULL,
        ClientId NVARCHAR(100) NOT NULL CONSTRAINT UQ_ExternalSystemClients_ClientId UNIQUE,
        EncryptedSharedSecret VARBINARY(MAX) NOT NULL,
        IsActive BIT NOT NULL CONSTRAINT DF_ExternalSystemClients_IsActive DEFAULT (1),
        CreatedByUserId INT NOT NULL,
        CreatedDate DATETIME2(0) NOT NULL CONSTRAINT DF_ExternalSystemClients_CreatedDate DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_ExternalSystemClients_ExternalSystemUsers FOREIGN KEY (ExternalSystemUserId)
            REFERENCES dbo.ExternalSystemUsers(ExternalSystemUserId)
    );
END;

-- Upgrade the earlier prototype, if it was already applied before the
-- dedicated external-user design was introduced.
IF COL_LENGTH(N'dbo.ExternalSystemClients', N'ExternalSystemUserId') IS NULL
BEGIN
    EXEC sys.sp_executesql N'ALTER TABLE dbo.ExternalSystemClients ADD ExternalSystemUserId INT NULL;';
    INSERT dbo.ExternalSystemUsers (UserName, DisplayName, IsActive)
    SELECT CONCAT(N'external:legacy-', c.ExternalSystemClientId), c.SystemName, c.IsActive
    FROM dbo.ExternalSystemClients c
    WHERE NOT EXISTS
    (
        SELECT 1 FROM dbo.ExternalSystemUsers eu
        WHERE eu.UserName = CONCAT(N'external:legacy-', c.ExternalSystemClientId)
    );
    EXEC sys.sp_executesql N'
        UPDATE c
        SET ExternalSystemUserId = eu.ExternalSystemUserId
        FROM dbo.ExternalSystemClients c
        INNER JOIN dbo.ExternalSystemUsers eu
            ON eu.UserName = CONCAT(N''external:legacy-'', c.ExternalSystemClientId)
        WHERE c.ExternalSystemUserId IS NULL;';
    EXEC sys.sp_executesql N'ALTER TABLE dbo.ExternalSystemClients ALTER COLUMN ExternalSystemUserId INT NOT NULL;';
END;

-- The prototype stored a BCLMS Users.UserId here. External identities no
-- longer use that column, so remove it after the dedicated identity exists.
IF COL_LENGTH(N'dbo.ExternalSystemClients', N'AuditUserId') IS NOT NULL
    EXEC sys.sp_executesql N'ALTER TABLE dbo.ExternalSystemClients DROP COLUMN AuditUserId;';

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_ExternalSystemClients_ExternalSystemUsers')
BEGIN
    EXEC sys.sp_executesql N'ALTER TABLE dbo.ExternalSystemClients ADD CONSTRAINT FK_ExternalSystemClients_ExternalSystemUsers
        FOREIGN KEY (ExternalSystemUserId) REFERENCES dbo.ExternalSystemUsers(ExternalSystemUserId);';
END;

COMMIT;

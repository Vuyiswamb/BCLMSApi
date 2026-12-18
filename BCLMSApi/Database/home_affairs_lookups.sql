SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.HomeAffairsIdentityLookups', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.HomeAffairsIdentityLookups
    (
        ApplicationId INT NOT NULL CONSTRAINT PK_HomeAffairsIdentityLookups PRIMARY KEY,
        IdNumber NVARCHAR(50) NOT NULL,
        ApplicantName NVARCHAR(150) NOT NULL,
        SourceEnvironment NVARCHAR(400) NOT NULL,
        IdentityJson NVARCHAR(MAX) NOT NULL,
        PhotoJpeg VARBINARY(MAX) NULL,
        HanisTransactionId NVARCHAR(120) NULL,
        LookedUpAtUtc DATETIME2(7) NOT NULL,
        ExpiresAtUtc DATETIME2(7) NOT NULL,
        LookedUpByUserId INT NULL,
        LookedUpByExternalSystemUserId INT NULL,
        CONSTRAINT FK_HomeAffairsIdentityLookups_Applications FOREIGN KEY (ApplicationId)
            REFERENCES dbo.Applications(ApplicationId),
        CONSTRAINT FK_HomeAffairsIdentityLookups_ExternalSystemUser FOREIGN KEY (LookedUpByExternalSystemUserId)
            REFERENCES dbo.ExternalSystemUsers(ExternalSystemUserId),
        CONSTRAINT CK_HomeAffairsIdentityLookups_Actor CHECK ((LookedUpByUserId IS NOT NULL AND LookedUpByExternalSystemUserId IS NULL) OR (LookedUpByUserId IS NULL AND LookedUpByExternalSystemUserId IS NOT NULL)),
        CONSTRAINT CK_HomeAffairsIdentityLookups_Json CHECK (ISJSON(IdentityJson) = 1),
        CONSTRAINT CK_HomeAffairsIdentityLookups_Expiry CHECK (ExpiresAtUtc > LookedUpAtUtc),
        CONSTRAINT CK_HomeAffairsIdentityLookups_PhotoSize CHECK (DATALENGTH(PhotoJpeg) <= 5242880)
    );
END;

IF OBJECT_ID(N'dbo.HomeAffairsIdentityLookups', N'U') IS NOT NULL
BEGIN
    IF COL_LENGTH(N'dbo.HomeAffairsIdentityLookups', N'LookedUpByExternalSystemUserId') IS NULL
        EXEC sys.sp_executesql N'ALTER TABLE dbo.HomeAffairsIdentityLookups ADD LookedUpByExternalSystemUserId INT NULL;';

    EXEC sys.sp_executesql N'ALTER TABLE dbo.HomeAffairsIdentityLookups ALTER COLUMN LookedUpByUserId INT NULL;';

    IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_HomeAffairsIdentityLookups_ExternalSystemUser')
        EXEC sys.sp_executesql N'ALTER TABLE dbo.HomeAffairsIdentityLookups ADD CONSTRAINT FK_HomeAffairsIdentityLookups_ExternalSystemUser
            FOREIGN KEY (LookedUpByExternalSystemUserId) REFERENCES dbo.ExternalSystemUsers(ExternalSystemUserId);';

    IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_HomeAffairsIdentityLookups_Actor')
        EXEC sys.sp_executesql N'ALTER TABLE dbo.HomeAffairsIdentityLookups ADD CONSTRAINT CK_HomeAffairsIdentityLookups_Actor
            CHECK ((LookedUpByUserId IS NOT NULL AND LookedUpByExternalSystemUserId IS NULL) OR (LookedUpByUserId IS NULL AND LookedUpByExternalSystemUserId IS NOT NULL));';
END;
COMMIT;

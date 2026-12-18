IF OBJECT_ID(N'dbo.ExternalHomeAffairsLookupAudit', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ExternalHomeAffairsLookupAudit
    (
        AuditId BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ExternalHomeAffairsLookupAudit PRIMARY KEY,
        ExternalSystemUserId INT NOT NULL,
        IdNumber NVARCHAR(50) NOT NULL,
        ApplicantName NVARCHAR(250) NULL,
        IdExists BIT NOT NULL,
        NameMatches BIT NOT NULL,
        IsAlive BIT NOT NULL,
        IsVerified BIT NOT NULL,
        FailureReason NVARCHAR(2000) NULL,
        HanisTransactionId NVARCHAR(120) NULL,
        CreatedDate DATETIME2(0) NOT NULL CONSTRAINT DF_ExternalHomeAffairsLookupAudit_CreatedDate DEFAULT SYSUTCDATETIME(),
        CONSTRAINT FK_ExternalHomeAffairsLookupAudit_User FOREIGN KEY (ExternalSystemUserId) REFERENCES dbo.ExternalSystemUsers(ExternalSystemUserId)
    );
END;
GO

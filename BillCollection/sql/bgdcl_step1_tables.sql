/* ====================================================================================
   BGDCL (Bakhrabad Gas) - step 1: tables + provider.
   Run once on the BillCollection database. Safe to run again (every object is checked first).
   ==================================================================================== */

-- 1) collected / failed payments  (old table: BillPaymentTxn)
IF OBJECT_ID('dbo.BGDCLTransactions', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.BGDCLTransactions
    (
        Id                 int IDENTITY(1,1) NOT NULL CONSTRAINT PK_BGDCLTransactions PRIMARY KEY,
        BranchId           int            NOT NULL,
        BranchCode         nvarchar(4)    NOT NULL,
        BankName           nvarchar(100)  NOT NULL,
        CustomerCode       nvarchar(20)   NOT NULL,
        CustomerMobile     nvarchar(15)   NOT NULL,
        CustomerName       nvarchar(100)  NOT NULL,
        PaymentDate        date           NOT NULL,
        TransactionID      nvarchar(25)   NULL,
        TotalCollection    decimal(15,2)  NOT NULL,
        BillType           nvarchar(2)    NOT NULL,   -- NM, MM, MP, DN
        PaymentType        nvarchar(2)    NULL,       -- CA, CH, AD, PO, CQ, CC, PC
        ChequeDetails      nvarchar(200)  NULL,
        ChequePaydate      nvarchar(10)   NULL,
        LastPaymentDate    nvarchar(15)   NULL,
        BillMonth          nvarchar(15)   NULL,
        BillYear           nvarchar(4)    NULL,
        BillCreatedOn      datetime2(7)   NOT NULL,
        BillCreatedBy      nvarchar(20)   NULL,
        RequestURL         nvarchar(500)  NULL,
        TxnStatus          nvarchar(10)   NULL,       -- Success, Failed, Pending
        ResMessage         nvarchar(400)  NULL,
        IsGovt             nvarchar(10)   NULL,
        SurCharge          decimal(12,2)  NULL,
        GasBill            decimal(12,2)  NULL,
        MeteredCharge      decimal(12,2)  NULL,
        AITAmount          decimal(12,2)  NULL,
        InstallmentNo      int            NULL,
        InstallmentAmount  decimal(12,2)  NULL,
        ChalanNo           nvarchar(50)   NULL,
        ChalanDate         nvarchar(10)   NULL,
        ChalanBank         nvarchar(200)  NULL,
        ChalanBranch       nvarchar(200)  NULL,
        PayOrderNo         nvarchar(50)   NULL,
        PayOrderDate       nvarchar(10)   NULL,
        PayOrderBank       nvarchar(200)  NULL,
        PayOrderBranch     nvarchar(200)  NULL,
        PayOrderAuthDate   nvarchar(10)   NULL,
        Category           nvarchar(100)  NULL,
        Zone               nvarchar(100)  NULL,
        BillingMonths      nvarchar(100)  NULL,
        DNoteDetails       nvarchar(100)  NULL,
        DNoteStatus        nvarchar(100)  NULL,
        DNoteLastPaydate   nvarchar(100)  NULL,
        DNoteBankAccType   nvarchar(100)  NULL,
        DNoteCode          nvarchar(100)  NULL,
        PostDateTime       datetime       NULL,
        LegacyId           int            NULL,       -- id in the old BGDCL application (data import only)
        CONSTRAINT FK_BGDCLTransactions_Branches FOREIGN KEY (BranchId) REFERENCES dbo.Branches (Id)
    );
END
GO

-- 2) payments held until a cheque / pay order is cleared  (old table: PendingBillsPayTxn)
IF OBJECT_ID('dbo.BGDCLPendingPayments', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.BGDCLPendingPayments
    (
        Id                   int IDENTITY(1,1) NOT NULL CONSTRAINT PK_BGDCLPendingPayments PRIMARY KEY,
        BranchId             int            NOT NULL,
        BranchCode           nvarchar(4)    NOT NULL,
        BankName             nvarchar(100)  NOT NULL,
        CustomerCode         nvarchar(20)   NOT NULL,
        CustomerMobile       nvarchar(15)   NOT NULL,
        CustomerName         nvarchar(100)  NOT NULL,
        TotalCollection      decimal(15,2)  NOT NULL,
        BillType             nvarchar(2)    NOT NULL,
        PaymentType          nvarchar(2)    NOT NULL,
        ChequeDetails        nvarchar(200)  NULL,
        ChequePaydate        nvarchar(10)   NULL,
        LastPaymentDate      nvarchar(15)   NULL,
        BillMonth            nvarchar(15)   NULL,
        BillYear             nvarchar(4)    NULL,
        BillCreatedOn        datetime2(7)   NOT NULL,
        BillCreatedBy        nvarchar(20)   NULL,
        RequestURL           nvarchar(500)  NULL,
        IsGovt               nvarchar(10)   NULL,
        SurCharge            decimal(12,2)  NULL,
        GasBill              decimal(12,2)  NULL,
        MeteredCharge        decimal(12,2)  NULL,
        AITAmount            decimal(12,2)  NULL,
        InstallmentNo        int            NULL,
        InstallmentAmount    decimal(12,2)  NULL,
        ChalanNo             nvarchar(50)   NULL,
        ChalanDate           nvarchar(10)   NULL,
        ChalanBank           nvarchar(200)  NULL,
        ChalanBranch         nvarchar(200)  NULL,
        PayOrderNo           nvarchar(50)   NULL,
        PayOrderDate         nvarchar(10)   NULL,
        PayOrderBank         nvarchar(200)  NULL,
        PayOrderBranch       nvarchar(200)  NULL,
        PayOrderAuthDate     nvarchar(10)   NULL,
        Category             nvarchar(100)  NULL,
        Zone                 nvarchar(100)  NULL,
        BillingMonths        nvarchar(100)  NULL,
        DNoteCode            nvarchar(100)  NULL,
        PendingStatus        nvarchar(20)   NOT NULL CONSTRAINT DF_BGDCLPendingPayments_Status DEFAULT N'Pending',  -- Pending, Cleared, Cancelled
        ClearedOn            datetime2(7)   NULL,
        ClearedBy            nvarchar(20)   NULL,
        ClearedTransactionId int            NULL,
        LegacyId             int            NULL,
        CONSTRAINT FK_BGDCLPendingPayments_Branches FOREIGN KEY (BranchId) REFERENCES dbo.Branches (Id)
    );
END
GO

-- 3) what we were about to send (written BEFORE every payment call)
IF OBJECT_ID('dbo.BGDCLTxnLogs', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.BGDCLTxnLogs
    (
        Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_BGDCLTxnLogs PRIMARY KEY,
        BranchId         int            NOT NULL,
        BranchCode       nvarchar(4)    NOT NULL,
        CustomerCode     nvarchar(20)   NOT NULL,
        CustomerMobile   nvarchar(15)   NOT NULL,
        TotalCollection  decimal(15,2)  NOT NULL,
        BillType         nvarchar(2)    NOT NULL,
        PaymentType      nvarchar(2)    NULL,
        RequestURL       nvarchar(500)  NULL,
        CreatedOn        datetime2(7)   NOT NULL,
        CreatedBy        nvarchar(20)   NULL,
        Outcome          nvarchar(20)   NOT NULL CONSTRAINT DF_BGDCLTxnLogs_Outcome DEFAULT N'Sent',   -- Sent, Success, Failed, Unknown
        ResponseText     nvarchar(400)  NULL,
        TransactionID    nvarchar(25)   NULL
    );
END
GO

-- 4) indexes
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_BGDCLTransactions_Branch_Date' AND object_id = OBJECT_ID('dbo.BGDCLTransactions'))
    CREATE NONCLUSTERED INDEX IX_BGDCLTransactions_Branch_Date
        ON dbo.BGDCLTransactions (BranchId, PaymentDate) INCLUDE (TxnStatus, TotalCollection);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_BGDCLTransactions_Customer' AND object_id = OBJECT_ID('dbo.BGDCLTransactions'))
    CREATE NONCLUSTERED INDEX IX_BGDCLTransactions_Customer
        ON dbo.BGDCLTransactions (CustomerCode, PaymentDate) INCLUDE (PaymentType, TxnStatus);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_BGDCLTransactions_TransactionID' AND object_id = OBJECT_ID('dbo.BGDCLTransactions'))
    CREATE NONCLUSTERED INDEX IX_BGDCLTransactions_TransactionID
        ON dbo.BGDCLTransactions (TransactionID);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_BGDCLTransactions_LegacyId' AND object_id = OBJECT_ID('dbo.BGDCLTransactions'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_BGDCLTransactions_LegacyId
        ON dbo.BGDCLTransactions (LegacyId) WHERE LegacyId IS NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_BGDCLPendingPayments_Branch_Status' AND object_id = OBJECT_ID('dbo.BGDCLPendingPayments'))
    CREATE NONCLUSTERED INDEX IX_BGDCLPendingPayments_Branch_Status
        ON dbo.BGDCLPendingPayments (BranchId, PendingStatus);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UX_BGDCLPendingPayments_LegacyId' AND object_id = OBJECT_ID('dbo.BGDCLPendingPayments'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_BGDCLPendingPayments_LegacyId
        ON dbo.BGDCLPendingPayments (LegacyId) WHERE LegacyId IS NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_BGDCLTxnLogs_Branch_Created' AND object_id = OBJECT_ID('dbo.BGDCLTxnLogs'))
    CREATE NONCLUSTERED INDEX IX_BGDCLTxnLogs_Branch_Created
        ON dbo.BGDCLTxnLogs (BranchId, CreatedOn);
GO

-- 5) the provider (the Branch Dashboard and the "Bill Provider Access" of a branch use this table).
--    Your database already has a provider called Bakhrabad: it is used as it is. Only when there is none, one is created.
IF NOT EXISTS (SELECT 1 FROM dbo.BillProviders
               WHERE ProviderCode IN (N'BGDCL', N'BAKHRABAD')
                  OR UPPER(ProviderName) LIKE N'%BGDCL%' OR UPPER(ProviderName) LIKE N'%BAKHRABAD%')
    INSERT INTO dbo.BillProviders (ProviderCode, ProviderName, IsActive, CreatedDate)
    VALUES (N'BGDCL', N'Bakhrabad', 1, SYSDATETIME());
GO

-- 6) check: 3 tables OK and exactly ONE Bakhrabad provider
SELECT
    CASE WHEN OBJECT_ID(N'dbo.BGDCLTransactions', N'U') IS NOT NULL
          AND OBJECT_ID(N'dbo.BGDCLPendingPayments', N'U') IS NOT NULL
          AND OBJECT_ID(N'dbo.BGDCLTxnLogs', N'U') IS NOT NULL THEN N'OK' ELSE N'MISSING' END AS Tables_3,
    (SELECT COUNT(*) FROM dbo.BillProviders
      WHERE ProviderCode IN (N'BGDCL', N'BAKHRABAD')
         OR UPPER(ProviderName) LIKE N'%BGDCL%' OR UPPER(ProviderName) LIKE N'%BAKHRABAD%') AS Bakhrabad_providers_must_be_1;
SELECT Id, ProviderCode, ProviderName, IsActive FROM dbo.BillProviders ORDER BY ProviderName;
GO

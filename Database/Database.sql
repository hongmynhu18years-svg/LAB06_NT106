IF DB_ID(N'ClinicQueueDb') IS NULL
    CREATE DATABASE ClinicQueueDb;
GO
USE ClinicQueueDb;
GO

CREATE TABLE dbo.Patients (
    PatientId INT IDENTITY(1,1) PRIMARY KEY,
    FullName NVARCHAR(120) NOT NULL,
    Phone NVARCHAR(20) NOT NULL,
    DateOfBirth DATE NULL,
    CreatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
);

CREATE TABLE dbo.Visits (
    VisitId INT IDENTITY(1,1) PRIMARY KEY,
    PatientId INT NOT NULL REFERENCES dbo.Patients(PatientId),
    VisitType NVARCHAR(20) NOT NULL CHECK (VisitType IN (N'APPOINTMENT', N'WALKIN', N'RETURN')),
    RoomNumber INT NOT NULL DEFAULT 1,
    Status NVARCHAR(20) NOT NULL DEFAULT N'WAITING',
    ClinicalNotes NVARCHAR(MAX) NULL,
    CreatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CompletedAt DATETIME2 NULL
);

CREATE TABLE dbo.QueueCounters (
    RoomNumber INT PRIMARY KEY,
    LastTicketNumber INT NOT NULL DEFAULT 0
);
INSERT INTO dbo.QueueCounters (RoomNumber, LastTicketNumber)
VALUES (1, 0), (2, 0), (3, 0), (4, 0);

CREATE TABLE dbo.QueueItems (
    QueueId INT IDENTITY(1,1) PRIMARY KEY,
    VisitId INT NOT NULL REFERENCES dbo.Visits(VisitId),
    RoomNumber INT NOT NULL,
    TicketNumber INT NOT NULL,
    QueueType NVARCHAR(20) NOT NULL CHECK (QueueType IN (N'APPOINTMENT', N'WALKIN', N'RETURN')),
    BaseWeight INT NOT NULL DEFAULT 1,
    AgingScore INT NOT NULL DEFAULT 0,
    Status NVARCHAR(20) NOT NULL DEFAULT N'WAITING',
    CreatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CalledAt DATETIME2 NULL,
    CONSTRAINT UQ_Room_Ticket UNIQUE (RoomNumber, TicketNumber)
);

CREATE TABLE dbo.Orders (
    OrderId INT IDENTITY(1,1) PRIMARY KEY,
    VisitId INT NOT NULL REFERENCES dbo.Visits(VisitId),
    OrderCode NVARCHAR(50) NOT NULL,
    ImagePath NVARCHAR(500) NULL,
    Sha256Hash CHAR(64) NULL,
    ResultSummary NVARCHAR(MAX) NULL,
    CreatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT UQ_Visit_OrderCode UNIQUE (VisitId, OrderCode)
);

CREATE TABLE dbo.Prescriptions (
    PrescriptionId INT IDENTITY(1,1) PRIMARY KEY,
    VisitId INT NOT NULL REFERENCES dbo.Visits(VisitId),
    MedicationName NVARCHAR(200) NOT NULL,
    Dosage NVARCHAR(100) NOT NULL,
    Dispensed BIT NOT NULL DEFAULT 0,
    CreatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
);

CREATE TABLE dbo.RegistrationIdempotency (
    IdempotencyKey NVARCHAR(100) PRIMARY KEY,
    VisitId INT NOT NULL,
    TicketNumber INT NOT NULL,
    RoomNumber INT NOT NULL,
    CreatedAt DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
);
GO

CREATE OR ALTER VIEW dbo.vw_DailySummary_D7 AS
SELECT
    CAST(v.CreatedAt AS DATE) AS VisitDate,
    v.RoomNumber,
    COUNT(*) AS TotalVisits,
    SUM(CASE WHEN v.Status = N'COMPLETED' THEN 1 ELSE 0 END) AS CompletedVisits,
    SUM(CASE WHEN v.VisitType = N'RETURN' THEN 1 ELSE 0 END) AS ReturnVisits,
    (SELECT COUNT(*) FROM dbo.Orders o WHERE o.VisitId = v.VisitId) AS OrderCount
FROM dbo.Visits v
GROUP BY CAST(v.CreatedAt AS DATE), v.RoomNumber;
GO

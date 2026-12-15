-- Stage 9b (docs/STAGE9-FABRIC-PLAN.md): the only part of the database Fabric can see.
-- One view per table, with only the columns the dashboards need: no emails, dates of birth, street addresses, VINs,
-- licence plates, contact details, typed text or logins. The user fabric_reader (02-fabric-reader.sql) can read this
-- schema and nothing else.
-- Run as the database owner. Re-runnable: it creates or updates the views and changes no data.
-- Columns a Copy job uses to take only changed rows: LastChangedAt, or Id for rows that are only ever added.

IF SCHEMA_ID(N'fabric') IS NULL EXEC (N'CREATE SCHEMA fabric AUTHORIZATION dbo');
GO

-- Age band instead of the date of birth, worked out as of today in New Jersey.
CREATE OR ALTER VIEW fabric.Customers AS
SELECT c.Id, c.FirstName, c.LastName,
       CASE WHEN a.Age IS NULL THEN 'Unknown'
            WHEN a.Age < 18 THEN 'Under 18'
            WHEN a.Age < 25 THEN '18-24'
            WHEN a.Age < 35 THEN '25-34'
            WHEN a.Age < 45 THEN '35-44'
            WHEN a.Age < 55 THEN '45-54'
            WHEN a.Age < 65 THEN '55-64'
            ELSE '65+' END AS AgeBand,
       c.Gender, c.MergedIntoCustomerId, c.GenerationRunId, c.CreatedAt, c.LastChangedAt
FROM dbo.Customers c
CROSS APPLY (SELECT CAST(SYSDATETIMEOFFSET() AT TIME ZONE 'Eastern Standard Time' AS date) AS Today) t
CROSS APPLY (SELECT DATEDIFF(year, c.DateOfBirth, t.Today)
                    - CASE WHEN DATEADD(year, DATEDIFF(year, c.DateOfBirth, t.Today), c.DateOfBirth) > t.Today THEN 1 ELSE 0 END AS Age) a;
GO

CREATE OR ALTER VIEW fabric.Policies AS
SELECT Id, PolicyNumber, ProductLine, CustomerId, State, Status, CancelledOn, EndReason, GenerationRunId, CreatedAt, LastChangedAt
FROM dbo.Policies;
GO

CREATE OR ALTER VIEW fabric.PolicyTerms AS
SELECT Id, PolicyId, TermNumber, TermType, EffectiveDate, ExpirationDate, WrittenPremium, RetroactiveDate, CreatedAt, LastChangedAt
FROM dbo.PolicyTerms;
GO

CREATE OR ALTER VIEW fabric.PolicyCoverages AS
SELECT Id, PolicyId, PolicyTermId, CoverageType, IsIncluded, Limit, Deductible, PerPersonLimit, PerAccidentLimit, AggregateLimit,
       ExtendedReplacementPercent, SettlementBasis, LimitMonths, CreatedAt, LastChangedAt
FROM dbo.PolicyCoverages;
GO

CREATE OR ALTER VIEW fabric.CoverageDefinitions AS
SELECT CoverageType, ProductLine, DisplayName, IsActive, EffectiveDate
FROM dbo.CoverageDefinitions;
GO

CREATE OR ALTER VIEW fabric.InsuredBusinesses AS
SELECT Id, PolicyId, LegalName, Industry, Employees, AnnualRevenue, AnnualPayroll, State, CreatedAt, LastChangedAt
FROM dbo.InsuredBusinesses;
GO

-- City and ZIP, not the street; no mortgage details.
CREATE OR ALTER VIEW fabric.InsuredProperties AS
SELECT Id, PolicyId, City, State, Zip, YearBuilt, ConstructionType, SquareFeet, ReplacementCost, RoofYear, RoofMaterial, Occupancy,
       CreatedAt, LastChangedAt
FROM dbo.InsuredProperties;
GO

-- No VIN or licence plate.
CREATE OR ALTER VIEW fabric.Vehicles AS
SELECT Id, CustomerId, Year, Make, Model, VehicleClass, VehicleValue, CreatedAt, LastChangedAt
FROM dbo.Vehicles;
GO

CREATE OR ALTER VIEW fabric.PolicyVehicles AS
SELECT Id, PolicyId, VehicleId, CoveredFrom, CoveredUntil, CreatedAt, LastChangedAt
FROM dbo.PolicyVehicles;
GO

-- No location (often a street address), description, decision reason, or AI and intake data. IncidentTypeLabel comes
-- from the claim form's pick list ("Theft"), not typed; the loss run shows it as "What happened".
CREATE OR ALTER VIEW fabric.Claims AS
SELECT Id, ClaimNumber, PolicyId, PolicyTermId, CustomerId, ClaimantType, ThirdPartyClaimantId, DepartmentId, AssignedEmployeeId,
       IncidentType, IncidentTypeLabel, IncidentDate, ReportedLossAmount, EstimatedLossAmount, PayableAmount, HeldBackAmount,
       Status, Severity, DecisionType, CreatedAt, DecidedAt, ClosedAt, GenerationRunId, LastChangedAt
FROM dbo.Claims;
GO

-- No reduction reason (typed text).
CREATE OR ALTER VIEW fabric.ClaimCoverages AS
SELECT Id, ClaimId, PolicyCoverageId, VerifiedEstimateAmount, SupportedLossAmount, PayableAmount, CreatedAt, LastChangedAt
FROM dbo.ClaimCoverages;
GO

CREATE OR ALTER VIEW fabric.ClaimStatusHistory AS
SELECT Id, ClaimId, FromStatus, ToStatus, ChangedAt, IsReconstructed
FROM dbo.ClaimStatusHistory;
GO

-- No reason (typed text).
CREATE OR ALTER VIEW fabric.ClaimTransactions AS
SELECT Id, ClaimId, ClaimCoverageId, TransactionType, ReserveBucket, Amount, EffectiveDate, CreatedAt, CreatedByEmployeeId, IsReconstructed
FROM dbo.ClaimTransactions;
GO

-- Name and demand only: no email, phone, address or attorney details.
CREATE OR ALTER VIEW fabric.ThirdPartyClaimants AS
SELECT Id, Name, RepresentedByAttorney, DemandAmount, CreatedAt, LastChangedAt
FROM dbo.ThirdPartyClaimants;
GO

-- No defence counsel.
CREATE OR ALTER VIEW fabric.LiabilityClaimDetails AS
SELECT ClaimId, Allegation, LawsuitFiled, LawsuitFiledOn, CreatedAt, LastChangedAt
FROM dbo.LiabilityClaimDetails;
GO

-- No injured employee's name or job title: next to the injury that is health information (decision 9.4).
CREATE OR ALTER VIEW fabric.WorkersCompClaimDetails AS
SELECT ClaimId, Injury, BodyPart, LostTime, LostTimeDays, BackToWorkOn, CreatedAt, LastChangedAt
FROM dbo.WorkersCompClaimDetails;
GO

-- No email.
CREATE OR ALTER VIEW fabric.Employees AS
SELECT Id, FirstName, LastName, Role, AdjusterLevel, DepartmentId, DailyCapacity, IsActive, IsSystem, GenerationRunId, CreatedAt, LastChangedAt
FROM dbo.Employees;
GO

CREATE OR ALTER VIEW fabric.EmployeeSpecialties AS
SELECT EmployeeId, Family, CreatedAt, LastChangedAt
FROM dbo.EmployeeSpecialties;
GO

CREATE OR ALTER VIEW fabric.Departments AS
SELECT Id, Name
FROM dbo.Departments;
GO

-- Names for the stored numbers (stage 9a), e.g. ClaimStatus 6 = "Settlement in progress".
CREATE OR ALTER VIEW fabric.ReferenceCodes AS
SELECT Kind, Code, Name, GroupCode
FROM dbo.ReferenceCodes;
GO

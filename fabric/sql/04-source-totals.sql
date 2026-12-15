-- Stage 9b (docs/STAGE9-FABRIC-PLAN.md): what Fabric should end up with, counted at the source.
-- Rows per view and the money totals, to compare with bronze after a copy (9c) and with silver and gold (9d).
-- Run as fabric_reader (it counts exactly what Fabric can see) or as the owner.

SET NOCOUNT ON;

SELECT v.[View], v.[Rows]
FROM (
              SELECT N'Customers' AS [View], COUNT_BIG(*) AS [Rows] FROM fabric.Customers
    UNION ALL SELECT N'Policies', COUNT_BIG(*) FROM fabric.Policies
    UNION ALL SELECT N'PolicyTerms', COUNT_BIG(*) FROM fabric.PolicyTerms
    UNION ALL SELECT N'PolicyCoverages', COUNT_BIG(*) FROM fabric.PolicyCoverages
    UNION ALL SELECT N'CoverageDefinitions', COUNT_BIG(*) FROM fabric.CoverageDefinitions
    UNION ALL SELECT N'InsuredBusinesses', COUNT_BIG(*) FROM fabric.InsuredBusinesses
    UNION ALL SELECT N'InsuredProperties', COUNT_BIG(*) FROM fabric.InsuredProperties
    UNION ALL SELECT N'Vehicles', COUNT_BIG(*) FROM fabric.Vehicles
    UNION ALL SELECT N'PolicyVehicles', COUNT_BIG(*) FROM fabric.PolicyVehicles
    UNION ALL SELECT N'Claims', COUNT_BIG(*) FROM fabric.Claims
    UNION ALL SELECT N'ClaimCoverages', COUNT_BIG(*) FROM fabric.ClaimCoverages
    UNION ALL SELECT N'ClaimStatusHistory', COUNT_BIG(*) FROM fabric.ClaimStatusHistory
    UNION ALL SELECT N'ClaimTransactions', COUNT_BIG(*) FROM fabric.ClaimTransactions
    UNION ALL SELECT N'ThirdPartyClaimants', COUNT_BIG(*) FROM fabric.ThirdPartyClaimants
    UNION ALL SELECT N'LiabilityClaimDetails', COUNT_BIG(*) FROM fabric.LiabilityClaimDetails
    UNION ALL SELECT N'WorkersCompClaimDetails', COUNT_BIG(*) FROM fabric.WorkersCompClaimDetails
    UNION ALL SELECT N'Employees', COUNT_BIG(*) FROM fabric.Employees
    UNION ALL SELECT N'EmployeeSpecialties', COUNT_BIG(*) FROM fabric.EmployeeSpecialties
    UNION ALL SELECT N'Departments', COUNT_BIG(*) FROM fabric.Departments
    UNION ALL SELECT N'ReferenceCodes', COUNT_BIG(*) FROM fabric.ReferenceCodes
) v
ORDER BY v.[View];

-- Money: the money record by kind of row, and the written premium of every term.
SELECT r.Name AS [Money record], COUNT_BIG(*) AS [Rows], SUM(t.Amount) AS Amount
FROM fabric.ClaimTransactions t
JOIN fabric.ReferenceCodes r ON r.Kind = N'TransactionType' AND r.Code = t.TransactionType
GROUP BY t.TransactionType, r.Name
UNION ALL
SELECT N'Written premium (all terms)', COUNT_BIG(WrittenPremium), SUM(WrittenPremium) FROM fabric.PolicyTerms
ORDER BY 1;

-- Claims by current status.
SELECT r.Name AS [Claim status], COUNT_BIG(*) AS Claims
FROM fabric.Claims c
JOIN fabric.ReferenceCodes r ON r.Kind = N'ClaimStatus' AND r.Code = c.Status
GROUP BY c.Status, r.Name
ORDER BY c.Status;

-- ClaimSphere: each claim's money position and status history (LOB Phase 3).
-- Run in the VS Code SQL extension on the ClaimSphere-Fabrics connection. Read-only.
--   Outstanding = reserves set/changed − payments;  Paid = payments − recoveries;  Incurred = Paid + Outstanding.
--   Status: 0 WaitingForDocuments, 1 New, 2 UnderReview, 3 MoreInfoRequired, 4 Approved, 5 Denied,
--           6 SettlementInProgress, 7 Closed.  The last two columns should all say "ok".
SET NOCOUNT ON;
WITH m AS (
  SELECT ClaimId,
    SUM(CASE WHEN TransactionType IN (0,1) THEN Amount ELSE 0 END) - SUM(CASE WHEN TransactionType = 2 THEN Amount ELSE 0 END) AS Outstanding,
    SUM(CASE WHEN TransactionType = 2 THEN Amount ELSE 0 END) - SUM(CASE WHEN TransactionType = 3 THEN Amount ELSE 0 END) AS Paid,
    COUNT(*) AS MoneyRows
  FROM ClaimTransactions GROUP BY ClaimId),
h AS (SELECT ClaimId, COUNT(*) AS StatusRows, MAX(ChangedAt) AS LastChange FROM ClaimStatusHistory GROUP BY ClaimId),
last AS (SELECT ClaimId, ToStatus FROM (SELECT ClaimId, ToStatus, ROW_NUMBER() OVER (PARTITION BY ClaimId ORDER BY ChangedAt DESC, Id DESC) rn FROM ClaimStatusHistory) x WHERE rn = 1)
SELECT c.ClaimNumber AS Claim, c.Status, c.ReportedLossAmount AS Reported, c.EstimatedLossAmount AS Est, c.PayableAmount AS Payable,
  s.SettlementAmount AS Settled, ISNULL(m.Outstanding,0) AS Outstanding, ISNULL(m.Paid,0) AS Paid, ISNULL(m.Outstanding,0)+ISNULL(m.Paid,0) AS Incurred,
  ISNULL(m.MoneyRows,0) AS MRows, h.StatusRows AS SRows,
  CASE WHEN l.ToStatus = c.Status THEN 'ok' ELSE 'MISMATCH' END AS LastStatus,
  CASE
    WHEN c.Status IN (5,7) AND ISNULL(m.Outstanding,0) <> 0 THEN 'CHECK: closed/denied with outstanding'
    WHEN s.Status = 1 AND ISNULL(m.Paid,0) <> s.SettlementAmount THEN 'CHECK: paid <> settlement'
    WHEN c.Status NOT IN (5,7) AND c.EvaluationCompletedAt IS NOT NULL AND c.PayableAmount IS NOT NULL AND s.Status IS NULL AND ISNULL(m.Outstanding,0) <> c.PayableAmount THEN 'CHECK: outstanding <> payable'
    ELSE 'ok' END AS Money
FROM Claims c LEFT JOIN m ON m.ClaimId = c.Id LEFT JOIN h ON h.ClaimId = c.Id LEFT JOIN last l ON l.ClaimId = c.Id
LEFT JOIN ClaimSettlements s ON s.ClaimId = c.Id
ORDER BY LEN(c.ClaimNumber), c.ClaimNumber;

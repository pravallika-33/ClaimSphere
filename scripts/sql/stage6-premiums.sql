-- ClaimSphere stage 6: realistic yearly premiums for the 9 policies on Azure that were issued before premiums were
-- recorded (stage 5). One-time data fix, run during the stage 6 rollout after the practice run.
-- Only fills a premium that is still empty, so running it twice changes nothing; every other value stays.
--   PA01 2024 Toyota Camry (no Roadside)                         $1,680
--   PA02 2023 Nissan Altima + 2025 BMW X5 (all five)            $3,420
--   PA03 2024 Tesla Model Y (no Bodily Injury)                   $2,150
--   PA04 2023 Honda Civic + 2025 Mercedes-Benz GLE (all five)   $3,560
--   PA05 2024 Hyundai Ioniq 5 (no Comprehensive or Roadside)     $1,540
--   PA06 2021 Honda Accord (all five)                            $1,610
--   PA07 2022 Ford Escape (all five)                             $1,580
--   PA08 2021 Subaru Outback + 2022 Ford Escape (all five)       $3,980
--   PH01 48 Maple Avenue, Edison ($385,000 rebuild cost)         $1,920
SET NOCOUNT ON;
UPDATE t SET WrittenPremium = v.Premium
FROM PolicyTerms t
JOIN Policies p ON p.Id = t.PolicyId
JOIN (VALUES ('PA01', 1680), ('PA02', 3420), ('PA03', 2150), ('PA04', 3560), ('PA05', 1540),
             ('PA06', 1610), ('PA07', 1580), ('PA08', 3980), ('PH01', 1920)) v(PolicyNumber, Premium)
  ON v.PolicyNumber = p.PolicyNumber
WHERE t.TermNumber = 1 AND t.WrittenPremium IS NULL;
SELECT CONCAT(@@ROWCOUNT, ' premium(s) filled') AS Result;

SELECT p.PolicyNumber, t.TermNumber, t.WrittenPremium
FROM PolicyTerms t JOIN Policies p ON p.Id = t.PolicyId
ORDER BY p.ProductLine, p.PolicyNumber, t.TermNumber;

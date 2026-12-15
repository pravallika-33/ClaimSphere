-- Stage 9b (docs/STAGE9-FABRIC-PLAN.md): proves fabric_reader sees only what it should.
-- Run signed in AS fabric_reader (not as the owner), connected to the ClaimSphere database.
-- Every line of the result should say PASS.

SET NOCOUNT ON;
DECLARE @results TABLE (Line int IDENTITY, [Check] nvarchar(200), Result nvarchar(400));

-- 1. Signed in as fabric_reader.
INSERT @results SELECT N'Signed in as fabric_reader', CASE WHEN USER_NAME() = N'fabric_reader' THEN N'PASS' ELSE N'FAIL: signed in as ' + USER_NAME() END;

-- 2. All 20 views are there and can be read.
DECLARE @views int = (SELECT COUNT(*) FROM INFORMATION_SCHEMA.VIEWS WHERE TABLE_SCHEMA = N'fabric');
INSERT @results SELECT N'20 fabric views visible', CASE WHEN @views = 20 THEN N'PASS' ELSE N'FAIL: ' + CAST(@views AS nvarchar) + N' visible' END;

DECLARE @view sysname, @sql nvarchar(400), @unreadable nvarchar(max) = N'';
DECLARE views CURSOR LOCAL FAST_FORWARD FOR SELECT TABLE_NAME FROM INFORMATION_SCHEMA.VIEWS WHERE TABLE_SCHEMA = N'fabric';
OPEN views;
FETCH NEXT FROM views INTO @view;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @sql = N'SELECT TOP (1) 1 AS One FROM fabric.' + QUOTENAME(@view) + N';';
    BEGIN TRY
        EXEC (@sql);
    END TRY
    BEGIN CATCH
        SET @unreadable += @view + N' (' + ERROR_MESSAGE() + N') ';
    END CATCH;
    FETCH NEXT FROM views INTO @view;
END;
CLOSE views;
DEALLOCATE views;
INSERT @results SELECT N'Every fabric view can be read', CASE WHEN @unreadable = N'' THEN N'PASS' ELSE N'FAIL: ' + @unreadable END;

-- 3. The real tables can't be read or even seen.
DECLARE @tableRead nvarchar(400) = N'FAIL: dbo.Customers could be read';
BEGIN TRY
    EXEC (N'SELECT TOP (1) Id FROM dbo.Customers;');
END TRY
BEGIN CATCH
    SET @tableRead = CASE WHEN ERROR_NUMBER() = 229 THEN N'PASS' ELSE N'FAIL: unexpected error ' + ERROR_MESSAGE() END;
END CATCH;
INSERT @results SELECT N'dbo.Customers refused', @tableRead;

DECLARE @tables int = (SELECT COUNT(*) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_SCHEMA = N'dbo');
INSERT @results SELECT N'No dbo table visible', CASE WHEN @tables = 0 THEN N'PASS' ELSE N'FAIL: ' + CAST(@tables AS nvarchar) + N' visible' END;

-- 4. No personal or typed-text column in any view.
DECLARE @leaks nvarchar(max) = (
    SELECT STRING_AGG(TABLE_NAME + N'.' + COLUMN_NAME, N', ')
    FROM INFORMATION_SCHEMA.COLUMNS
    WHERE TABLE_SCHEMA = N'fabric'
      AND (COLUMN_NAME IN (N'Email', N'DateOfBirth', N'VIN', N'LicensePlate', N'Street', N'Phone', N'Address',
                           N'AttorneyName', N'AttorneyContact', N'MortgageCompany', N'MortgageLoanNumber',
                           N'IncidentLocation', N'IncidentDescription', N'IncidentTime', N'DecisionReason', N'Reason',
                           N'ReductionReason', N'DefenseCounsel', N'InjuredEmployeeName', N'JobTitle', N'PasswordHash')
           OR COLUMN_NAME LIKE N'%Json'));
INSERT @results SELECT N'No personal or typed-text columns', CASE WHEN @leaks IS NULL THEN N'PASS' ELSE N'FAIL: ' + @leaks END;

SELECT [Check], Result FROM @results ORDER BY Line;

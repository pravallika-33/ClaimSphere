-- Stage 9b (docs/STAGE9-FABRIC-PLAN.md): the database user Fabric signs in as. It can read the fabric views and
-- nothing else. A database user with its own password (an Azure SQL "contained user"): no server login is needed.
--
-- How to run it:
--   1. Connected as the database owner to the ClaimSphere database itself (not master), after 01-fabric-views.sql.
--   2. Type the password in place of the placeholder below, run the script, then close the file WITHOUT saving.
--      The password goes only into Fabric's connection (step 9c); it is never saved in the repo.
--   3. Run 03-privacy-check.sql signed in as fabric_reader.
-- Re-runnable: an existing fabric_reader keeps its password. To change it:
--   ALTER USER fabric_reader WITH PASSWORD = N'<the new password>';
-- Local practice only (SQL Server in Docker, not Azure): contained users must first be switched on:
--   EXEC sp_configure 'contained database authentication', 1; RECONFIGURE;
--   ALTER DATABASE ClaimSphere_Rehearsal SET CONTAINMENT = PARTIAL;

DECLARE @password nvarchar(128) = N'<type the password here>';

IF DATABASE_PRINCIPAL_ID(N'fabric_reader') IS NULL
BEGIN
    IF @password LIKE N'<%' THROW 50000, N'Type the password in place of the placeholder first.', 1;
    DECLARE @create nvarchar(400) = N'CREATE USER fabric_reader WITH PASSWORD = ' + QUOTENAME(@password, N'''') + N';';
    EXEC (@create);
END;

-- Read the fabric views (the views read the tables on its behalf: both schemas belong to dbo).
GRANT SELECT ON SCHEMA::fabric TO fabric_reader;
-- And never the tables themselves, even if someone later grants rights to everyone.
DENY SELECT, INSERT, UPDATE, DELETE, EXECUTE, VIEW DEFINITION ON SCHEMA::dbo TO fabric_reader;

SELECT name AS [User], type_desc AS [Kind], authentication_type_desc AS [Signs in with]
FROM sys.database_principals WHERE name = N'fabric_reader';

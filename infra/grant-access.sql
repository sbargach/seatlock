-- Run once after the first deploy, as the SQL Entra admin, against the seatlock database:
--   sqlcmd -S <server> -d seatlock --authentication-method ActiveDirectoryDefault -i infra/grant-access.sql

:setvar ApiIdentity id-seatlock-api
:setvar MigratorIdentity id-seatlock-migrator

IF DATABASE_PRINCIPAL_ID(N'$(MigratorIdentity)') IS NULL
    CREATE USER [$(MigratorIdentity)] FROM EXTERNAL PROVIDER;
ALTER ROLE db_ddladmin ADD MEMBER [$(MigratorIdentity)];
ALTER ROLE db_datareader ADD MEMBER [$(MigratorIdentity)];
ALTER ROLE db_datawriter ADD MEMBER [$(MigratorIdentity)];

IF DATABASE_PRINCIPAL_ID(N'$(ApiIdentity)') IS NULL
    CREATE USER [$(ApiIdentity)] FROM EXTERNAL PROVIDER;
ALTER ROLE db_datareader ADD MEMBER [$(ApiIdentity)];
ALTER ROLE db_datawriter ADD MEMBER [$(ApiIdentity)];

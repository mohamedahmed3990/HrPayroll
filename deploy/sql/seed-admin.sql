/*
  Seeds the first administrator directly in SQL (use when the app cannot do it, e.g. Seed settings not applied).

    Email    : admin@hrpayroll.local
    Password : Admin@12345      <-- WELL-KNOWN development password. Sign in and CHANGE IT IMMEDIATELY
                                    (top bar > Change password, or Users > Reset password).

  Safe to run more than once: it does nothing if an Admin user already exists or the email is taken.
  Run it AFTER the tables exist (deploy\sql\HrPayroll-schema.sql, or the first app start). Needs QUOTED_IDENTIFIER ON
  (sqlcmd -I). The PasswordHash below is an ASP.NET Core Identity v3 (PBKDF2) hash created with the app's own hasher.
*/
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
GO

DECLARE @Email      nvarchar(256) = N'admin@hrpayroll.local';
DECLARE @Hash       nvarchar(max) = N'AQAAAAIAAYagAAAAEL/5wB0wNo0e7weIyFc+xhgKuieAmh8n7Fwwha3EHN+tQn5GSJ5+LSm/MCrrg5BMmA==';
DECLARE @RoleName   nvarchar(256) = N'Admin';
DECLARE @RoleId     nvarchar(450);
DECLARE @UserId     nvarchar(450) = LOWER(CONVERT(nvarchar(36), NEWID()));

BEGIN TRY
    BEGIN TRANSACTION;

    SELECT @RoleId = Id FROM AspNetRoles WHERE NormalizedName = UPPER(@RoleName);
    IF @RoleId IS NULL
    BEGIN
        SET @RoleId = LOWER(CONVERT(nvarchar(36), NEWID()));
        INSERT INTO AspNetRoles (Id, Name, NormalizedName, ConcurrencyStamp)
        VALUES (@RoleId, @RoleName, UPPER(@RoleName), LOWER(CONVERT(nvarchar(36), NEWID())));
    END

    IF EXISTS (SELECT 1 FROM AspNetUserRoles WHERE RoleId = @RoleId)
        PRINT 'An administrator already exists: nothing changed.';
    ELSE IF EXISTS (SELECT 1 FROM AspNetUsers WHERE NormalizedEmail = UPPER(@Email) OR NormalizedUserName = UPPER(@Email))
        PRINT 'That email already belongs to a non-admin user: nothing changed (it is never silently promoted).';
    ELSE
    BEGIN
        INSERT INTO AspNetUsers
            (Id, FullName, IsActive, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed,
             PasswordHash, SecurityStamp, ConcurrencyStamp, PhoneNumberConfirmed, TwoFactorEnabled,
             LockoutEnabled, AccessFailedCount)
        VALUES
            (@UserId, N'System Administrator', 1, @Email, UPPER(@Email), @Email, UPPER(@Email), 1,
             @Hash, UPPER(REPLACE(CONVERT(nvarchar(36), NEWID()), '-', '')), LOWER(CONVERT(nvarchar(36), NEWID())), 0, 0,
             1, 0);

        INSERT INTO AspNetUserRoles (UserId, RoleId) VALUES (@UserId, @RoleId);
        PRINT 'Administrator created: ' + @Email + '  (change the password at first sign-in).';
    END

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH
GO

# Deployment guide

Two supported ways to host the site on a Windows server: **IIS** (recommended if the server already runs IIS) or a **Windows service**
(no IIS needed). Both use the same package and the same database.

> **What has been tested.** The published package was run in `Production` mode over real HTTPS against a database created from the SQL
> script, and a full payroll month was processed (`tests/e2e/production-smoke.sh`). The IIS and Windows-service *installation steps below
> have not been executed* (they need administrator rights on a server); follow them, then run the **first-start checks** at the end.

## 0. Before you start

| You need | Notes |
|---|---|
| Windows Server (or Windows 10/11) with administrator rights | |
| SQL Server 2019+ or SQL Server Express 2019+ | A named instance such as `.\SQLEXPRESS` is fine |
| .NET 8 runtime | For IIS install the **ASP.NET Core Hosting Bundle 8.x**. For a service: ASP.NET Core Runtime 8.x, *or* publish self-contained and install nothing |
| A DNS name, e.g. `hr.company.com`, and an HTTPS certificate for it | The application forces HTTPS; cookies only work over HTTPS in production |
| A mail-free admin plan | The system sends no e-mail: an administrator resets forgotten passwords |

## 1. Build the package (on the developer machine)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\publish.ps1 -Output C:\Deploy\HrPayroll
# add -SelfContained if the server has no .NET installed
```

The result is one folder. It contains no passwords: `appsettings.Development.json` (which has a known admin password) is removed.
The database script is in `deploy\sql\HrPayroll-schema.sql`.

## 2. Create the database

Run once on the SQL Server (use *sqlcmd*, *SSMS* or *Azure Data Studio*):

```sql
CREATE DATABASE HrPayroll;
GO
ALTER DATABASE HrPayroll SET RECOVERY SIMPLE;   -- see docs/BACKUP-AND-RESTORE.md before choosing otherwise
GO
```

Then apply the script (it is **idempotent**: it only adds what is missing, so it is also the way to upgrade later):

```powershell
sqlcmd -S .\SQLEXPRESS -d HrPayroll -E -C -I -b -i deploy\sql\HrPayroll-schema.sql
```

> The application does **not** change the database structure by itself in production. Structure changes are applied deliberately, with this script.

### Database permissions (least privilege)

The site only needs to read and write data, never to change the structure:

```sql
-- IIS: the application pool identity.   Windows service: [NT SERVICE\HrPayroll] or your service account.
CREATE LOGIN [IIS APPPOOL\HrPayroll] FROM WINDOWS;
USE HrPayroll;
CREATE USER [IIS APPPOOL\HrPayroll] FOR LOGIN [IIS APPPOOL\HrPayroll];
ALTER ROLE db_datareader ADD MEMBER [IIS APPPOOL\HrPayroll];
ALTER ROLE db_datawriter ADD MEMBER [IIS APPPOOL\HrPayroll];
```

## 3. Configure

Copy `deploy\appsettings.Production.sample.json` to `appsettings.Production.json` **inside the application folder on the server** and edit it:

| Setting | Meaning |
|---|---|
| `ConnectionStrings:DefaultConnection` | Your SQL Server and database. Use Windows authentication as above; no password in the file |
| `AllowedHosts` | Your host name (`hr.company.com`). Requests for any other host are refused |
| `Logging:Directory` | Where log files go (default: `logs` next to the application). The site's account needs *Modify* permission there |
| `Hosting:BehindProxy` | `true` **only** if a reverse proxy in front of the app ends HTTPS and forwards `X-Forwarded-Proto`; the app must not be reachable except through it |

Restrict who can read the configuration file (Administrators and the site's account only).

### The first administrator

In production nobody exists yet. The first administrator is created from two settings **at the first start only**, and only while the system has no administrator:

```
Seed__AdminEmail    = it@company.com
Seed__AdminPassword = (a strong, temporary password: 8+ characters with upper, lower, digit and symbol)
```

Set them as environment variables of the site (IIS: in the `<environmentVariables>` of `web.config`; service: `setx /M` or the service's environment), start the site once, sign in,
**change the password** (top bar > Change password), then **remove both settings**. If you forget, the app ignores them from then on and writes a warning to the log; they can never re-create an account.
With no settings and no administrator nobody can sign in, and the log says so.

## 4A. Host on IIS

1. Install the **ASP.NET Core Hosting Bundle 8.x** (then run `iisreset`).
2. Copy the package to e.g. `C:\inetpub\HrPayroll`.
3. IIS Manager > *Application Pools* > **Add** `HrPayroll`, **.NET CLR version: No Managed Code**.
4. *Sites* > **Add Website**: name `HrPayroll`, application pool `HrPayroll`, physical path above, binding **https**, host name `hr.company.com`, choose the certificate.
   Add an `http` binding on port 80 too: the app redirects it to https.
5. Folder permissions: the pool identity `IIS APPPOOL\HrPayroll` needs **Read** on the application folder and **Modify** on the logs folder.
6. Make sure the environment is Production (it is when nothing says otherwise). Do **not** set `ASPNETCORE_ENVIRONMENT=Development`.
7. Browse to `https://hr.company.com` and run the **first-start checks** below.

IIS keeps the original scheme, so `Hosting:BehindProxy` stays `false`.

## 4B. Host as a Windows service

```powershell
# 1. copy the package to C:\HrPayroll\app, then:
New-Service -Name HrPayroll -DisplayName "HR Payroll" -BinaryPathName "C:\HrPayroll\app\HrPayroll.Web.exe" -StartupType Automatic
sc.exe config HrPayroll obj= "NT SERVICE\HrPayroll"                      # a virtual account, no password to manage
sc.exe failure HrPayroll reset= 86400 actions= restart/60000/restart/60000/restart/60000   # restart on crash

# 2. database access for it (section 2): [NT SERVICE\HrPayroll];  folder access: Read on app, Modify on logs
# 3. HTTPS: add to appsettings.Production.json  (certificate from the machine store, no password in a file)
```

```json
"Kestrel": {
  "Endpoints": {
    "Http":  { "Url": "http://*:80" },
    "Https": { "Url": "https://*:443",
               "Certificate": { "Subject": "hr.company.com", "Store": "My", "Location": "LocalMachine", "AllowInvalid": false } }
  }
}
```

The account running the service needs permission to read the certificate's private key (certlm.msc > the certificate > All Tasks > Manage Private Keys).
Open ports 80 and 443 in the Windows firewall, then `Start-Service HrPayroll`.
The application folder is always its own content root, so the working directory of a service (`C:\Windows\system32`) does not matter.

## 5. First-start checks (do these once, on the server)

1. `https://hr.company.com/health/db` shows **DB OK**.
2. `http://hr.company.com` redirects to https. The padlock is valid.
3. Sign in as the administrator, **change the password**, and remove the seed settings (section 3).
4. In your browser's developer tools (Network > any page > Response headers): `Strict-Transport-Security`, `Content-Security-Policy`, `Cache-Control: no-store` are present and there is **no** `Server` header. Cookies are marked *Secure* and *HttpOnly*.
5. **Administration > Roles & Permissions** and **Users**: create the real users, link each *Employee*-role user to their employee record.
6. **Employees > Import from Excel**: *Validate only* first, then import.
7. Take a first backup by hand (`docs/BACKUP-AND-RESTORE.md`) and schedule the daily one.
8. Check the log folder: a `hr-YYYYMMDD.log` file exists and contains no passwords.

## 6. Updating to a new version

1. Announce a short outage; **take a backup** (`deploy\backup-hrpayroll.ps1`).
2. Stop the site (IIS: stop the site; service: `Stop-Service HrPayroll`).
3. Apply the new `HrPayroll-schema.sql` (safe to run again; it adds only new changes).
4. Replace the application folder content with the new package, **keeping** your `appsettings.Production.json`, `web.config` environment settings and the `logs` folder.
5. Start the site, run checks 1 to 3 of section 5, and open one payroll sheet.

**Rollback**: stop the site, put the previous package back, and if step 3 changed the structure restore the backup from step 1 (`restore-hrpayroll.ps1 -Replace`). Restoring loses everything entered after the backup, so take the backup immediately before updating.

## 7. Operational notes

- **Time zone**: the server's local time zone is used for dates shown on screen; timestamps are stored in UTC.
- **Sessions**: 8 hours sliding. Disabling a user or changing a role takes effect within a minute.
- **Logs**: one file per day, 60 days kept, in `Logging:Directory`. Passwords and connection strings are never logged.
- **Health check**: `/health/db` (anonymous) answers 200 when the database is reachable, 503 otherwise. It reveals nothing else.
- **Capacity**: designed for hundreds of employees on a single small server. SQL Server Express (10 GB per database) is plenty for decades of payroll data at this size.
- **Antivirus**: exclude the application and log folders from real-time scanning if the site feels slow on first start.

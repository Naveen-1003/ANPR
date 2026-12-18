# No.plate backend

ASP.NET Core 10 Web API (MVC: controllers, services, models) for the SRM Trichy vehicle entry / exit system.
PostgreSQL stores everything, including the vehicle photos. A Python plate-reading service posts captures to it, and the Angular app in `../frontend` reads from it.

* Full endpoint reference, rules and database tables: [`../docs/backend-api.md`](../docs/backend-api.md)
* Folder map: `NoPlate.Api/Controllers` (HTTP endpoints) · `Services` (business logic, pairing rules, queries) · `Models` (database entities) · `DTOs` (JSON shapes) · `Data` (DbContext, seeder) · `Migrations` · `Middleware` (request logging, error handling) · `Auth` (API-key scheme) · `Hubs` (SignalR) · `tools` (smoke test, Python example)

## 1. Prerequisites
| Tool | Version | Check |
|---|---|---|
| .NET SDK | 10.x | `dotnet --list-sdks` |
| PostgreSQL | 15+ (tested with 17) running on `localhost:5432` | `psql --version` |

## 2. One-time setup
```powershell
# 1. create the empty database (use your own postgres password)
psql -U postgres -h localhost -c "CREATE DATABASE noplate ENCODING 'UTF8' TEMPLATE template0;"

# 2. create your local settings file (it is git-ignored, so it never leaves your machine)
cd backend/NoPlate.Api
copy appsettings.Development.example.json appsettings.Development.json
#    then edit appsettings.Development.json and set the real postgres password in ConnectionStrings:Default

# 3. restore packages and the EF tool
cd ..
dotnet restore
dotnet tool restore
```
The tables, the first users and (in Development) demo data are created automatically the first time the API starts.

## 3. Run
```powershell
cd backend/NoPlate.Api
dotnet run                      # http://localhost:5080
```
* API explorer: http://localhost:5080/scalar · health check: http://localhost:5080/health
* Development logins: `admin / admin123` (full control) and `security / security123` (guard)
* Logs: console and `NoPlate.Api/logs/noplate-YYYYMMDD.log`
* Hot reload while coding: `dotnet watch run`

## 4. Configuration (`appsettings.json`, overridden by `appsettings.Development.json` or environment variables such as `Jwt__Key`)
| Key | Meaning |
|---|---|
| `ConnectionStrings:Default` | PostgreSQL connection string |
| `Jwt:Key` | Token signing secret, at least 32 random characters. The app refuses to start with the placeholder. |
| `Jwt:ExpiryMinutes` | Login lifetime (default 600 = one shift) |
| `Ingest:ApiKey` | Secret the Python service sends in the `X-Api-Key` header |
| `Seed:AdminPassword`, `Seed:SecurityPassword` | Passwords for the first two users, used only while the users table is empty |
| `Seed:DemoData` | `true` loads demo gates, cameras and ~470 visits (Development only; keep `false` in production) |
| `Cors:AllowedOrigins` | Browser origins allowed to call the API |

For a real deployment set strong values for `Jwt:Key`, `Ingest:ApiKey` and the seed passwords through environment variables, and set `ASPNETCORE_ENVIRONMENT=Production`.

## 5. Database changes
```powershell
cd backend
dotnet tool run dotnet-ef migrations add <Name> --project NoPlate.Api --output-dir Migrations
```
Migrations are applied automatically at startup. To start again from empty: drop the `noplate` database, create it again and run the API.

## 6. Test
```powershell
python backend/tools/smoke_test.py          # needs the API running; 60+ end-to-end checks, safe to repeat
python backend/tools/ingest_example.py car.jpg "TN 09 AB 5678" 93 CAM-G1-ENT-01     # what the Python service must send
```
The smoke test adds a few test plates (`TN 99 ZZ ...`); reset the database afterwards if you want a clean demo.

## 7. Troubleshooting
* `No .NET SDKs were found` when running `dotnet run` : the `dotnet` on PATH has only runtimes (for example `C:\Program Files\dotnet`). Install the .NET 10 SDK system-wide (`winget install Microsoft.DotNet.SDK.10`). Without an installer, add `$env:PATH = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"` to your PowerShell profile (`$PROFILE`) so the user-folder SDK is found first. A User-level PATH entry alone does not work, because Windows searches the system PATH first.
* `Jwt:Key must be a random secret...` : `appsettings.Development.json` is missing, or `ASPNETCORE_ENVIRONMENT` is not `Development`.
* `password authentication failed` : wrong password in the connection string.
* `database "noplate" does not exist` : run step 1 of the setup.
* Port 5080 busy : another copy is still running (close it) or start with `dotnet run --urls http://localhost:5090` (then update `frontend/proxy.conf.json`).

## 8. Deployment (Windows server at the client)

**Rule: no real secrets in any file that is committed to git.** In production the secrets come from environment variables; `appsettings.json` only holds defaults and `CHANGE_ME` placeholders (the app refuses to start with them).

### 8.1 Server prerequisites
* PostgreSQL 15+ running on the server. Only the **ASP.NET Core 10 Hosting Bundle / runtime** is needed to run the published app (the SDK is needed only on the build machine).
* A UPS for the server, correct Windows time (NTP), and an automatic Windows start-up. All timestamps depend on the server clock.

### 8.2 Database (once)
```sql
-- in psql as the postgres superuser
CREATE USER noplate_app WITH PASSWORD '<strong password>';
CREATE DATABASE noplate OWNER noplate_app ENCODING 'UTF8' TEMPLATE template0;
```
The API creates its tables on first start (so `noplate_app` must own the database). Do not use the `postgres` superuser in production.

### 8.3 Build the package (on your PC)
```powershell
cd backend
dotnet publish NoPlate.Api -c Release -o publish          # self-contained folder with NoPlate.Api.exe
cd ..\frontend
npx ng build                                               # Angular production build
xcopy /E /I dist\vehicle-anpr-system\browser ..\backend\publish\wwwroot   # optional: the API then also serves the website
```
`appsettings.Development.json` is never copied into the publish folder. Copy the `publish` folder to the server, for example to `C:\NoPlate\api`.

### 8.4 Settings: environment variables
Set them once, machine-wide, in an **administrator** PowerShell on the server (nested keys use a double underscore):
```powershell
[Environment]::SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT","Production","Machine")
[Environment]::SetEnvironmentVariable("ASPNETCORE_URLS","http://0.0.0.0:5080","Machine")
[Environment]::SetEnvironmentVariable("ConnectionStrings__Default","Host=localhost;Port=5432;Database=noplate;Username=noplate_app;Password=<db password>","Machine")
[Environment]::SetEnvironmentVariable("Jwt__Key","<random secret, 32+ characters>","Machine")
[Environment]::SetEnvironmentVariable("Ingest__ApiKey","<random key; give the same value to the Python team>","Machine")
[Environment]::SetEnvironmentVariable("Seed__AdminPassword","<strong admin password>","Machine")
[Environment]::SetEnvironmentVariable("Cors__AllowedOrigins__0","http://<server-name-or-ip>:5080","Machine")   # only needed if the website is served from another address
```
* Leave `Seed__DemoData` unset (no demo data). `Seed__SecurityPassword` is optional; without it no guard account is created.
* The seed passwords are used only while the users table is empty (first start). Change them later from the app.
* Generate secrets, for example: `[Convert]::ToBase64String((1..48 | % { Get-Random -Max 256 }))`
* Alternative to machine-wide variables: a file `appsettings.Production.json` next to the exe **for non-secret settings only** (e.g. `Cors`).

### 8.5 Run as a Windows service (starts with the server, restarts on failure)
```powershell
sc.exe create NoPlateApi binPath= "C:\NoPlate\api\NoPlate.Api.exe" start= auto DisplayName= "No.plate API"
sc.exe failure NoPlateApi reset= 86400 actions= restart/5000/restart/5000/restart/30000
New-NetFirewallRule -DisplayName "No.plate API" -Direction Inbound -Protocol TCP -LocalPort 5080 -Action Allow
sc.exe start NoPlateApi
```
Check: `http://<server>:5080/health` returns `{"status":"ok"}`. Environment variables are read when the service starts, so restart it after changing them (`sc.exe stop NoPlateApi` then `sc.exe start NoPlateApi`). To remove: `sc.exe delete NoPlateApi`.
Logs: `C:\NoPlate\api\logs\noplate-YYYYMMDD.log` (30 days kept). The API explorer (`/scalar`) is disabled outside Development.

### 8.6 Updating to a new version
1. `sc.exe stop NoPlateApi`
2. Copy the new publish folder over `C:\NoPlate\api` (keep the `logs` folder).
3. `sc.exe start NoPlateApi` (new database migrations are applied automatically at start-up).
Take a database backup first (see 8.7).

### 8.7 Backups
```powershell
$env:PGPASSWORD = "<db password>"
& "C:\Program Files\PostgreSQL\17\bin\pg_dump.exe" -U noplate_app -h localhost -Fc noplate -f "D:\Backups\noplate_$(Get-Date -Format yyyyMMdd).dump"
```
Schedule it nightly with Windows Task Scheduler and copy the dumps to another disk. The photos are inside the database, so the dump contains them (it grows by roughly 35 GB a year at 1,000 photos a day; agree on the move to disk storage and on retention with the mentors). Restore with `pg_restore -U noplate_app -h localhost -d noplate --clean <file>`.

### 8.8 Before going live: checklist
* [ ] Strong, unique `Jwt__Key`, `Ingest__ApiKey`, DB password and admin password set; default demo passwords (`admin123`, `security123`) do not exist on this server.
* [ ] HTTPS in front of the API (a reverse proxy such as IIS/Caddy/nginx with a certificate, or a Kestrel certificate). Passwords and tokens must not travel over plain HTTP outside the server room.
* [ ] Only the ports you need are open: 5080 (or 443) for the website, PostgreSQL 5432 **not** reachable from the network.
* [ ] The Python service uses the production `Ingest__ApiKey` and the server's address.
* [ ] Cameras are registered under Camera Management, and their ids match what the Python service sends.
* [ ] A backup was taken and a restore was tried once.

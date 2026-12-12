# Deploy pup-tiangge.com with IIS

The production site uses `https://pup-tiangge.com`. The app runs in IIS and connects to PostgreSQL as `tiangge_app`.

## Publish

Install the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) on the build machine. From the project directory, run:

```powershell
dotnet publish -c Release -o .local/pup-tiangge.com
```

Keep the generated `web.config` with `Tiangge.dll`, `appsettings.Production.json`, and `wwwroot`. IIS uses that configuration to load the ASP.NET Core Module and run Tiangge in-process. The PostgreSQL setup scripts and migrations run separately from the source checkout.

## Initialize PostgreSQL

On the server, install PostgreSQL and add its `bin` directory to `PATH`. From the source checkout, run:

```powershell
createdb -h localhost -U postgres pup_tiangge
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Initialize-Database.ps1 -Database pup_tiangge -Production
psql -h localhost -U postgres -d pup_tiangge -c '\password tiangge_app'
```

Use a fresh database. The production switch records the demo seed as skipped. On a dedicated server with PostgreSQL on the same machine as IIS, keep PostgreSQL accessible only locally. Back up the database, which contains photo, permit, and QR uploads as well as the marketplace records.

## Configure IIS

1. Enable IIS, then install the .NET 10 Hosting Bundle. Create a site and a dedicated 64-bit application pool named `pup-tiangge.com`. Set the IIS site path to the published folder and give the pool identity read access to the published files and the PostgreSQL client library.
2. Set these values in IIS server configuration for the application. Store the PostgreSQL password in restricted server configuration and keep it out of the published package.

   | Setting | Value |
   | --- | --- |
   | `ASPNETCORE_ENVIRONMENT` | `Production` |
   | `ConnectionStrings__Tiangge` | `host=127.0.0.1 port=5432 dbname=pup_tiangge user=tiangge_app password=YOUR_SERVER_PASSWORD connect_timeout=5` |
   | `Postgres__Library` | Full path to PostgreSQL's `libpq.dll` |

3. Provision persistent ASP.NET Core Data Protection keys for the pool. Enable IIS Application Initialization, set the pool to `AlwaysRunning` with idle timeout `0`, and enable preload on the site so in-app schedule reminders can run while the site has no visitors.
4. Create the DNS record for `pup-tiangge.com` at the domain's DNS provider. Point it to the server's public IP. Configure an IIS HTTPS binding and certificate for `pup-tiangge.com`. The production host filter accepts that domain.

See the [IIS publish guide](https://learn.microsoft.com/en-us/aspnet/core/tutorials/publish-to-iis) and [IIS advanced configuration](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/iis/advanced).

## Create the first administrator

While access is limited to the deployment team, register the intended account in the app. Replace the example email with that exact registration address and run the script as the database owner:

```powershell
psql -X -h localhost -U postgres -d pup_tiangge -v "admin_email=admin@pup-tiangge.com" -f scripts/Promote-Admin.sql
```

Sign in to the Admin Console and add the approved categories and selling areas. Check the Welcome page, account sign-in, and seller application flow over HTTPS before opening the site to the public.

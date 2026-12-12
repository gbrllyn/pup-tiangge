# PUP Tiangge

ASP.NET Core MVC marketplace for discovering campus sellers at PUP. The app uses Razor views, cookie authentication, PostgreSQL, and the exports in [assets](assets). Core workflows are described in [the requirements](docs/REQS.pdf).

## Local setup

Install the .NET 8 SDK, PostgreSQL 14 or later, and its libpq client library. On Windows, add PostgreSQL’s `bin` directory to `PATH` so PowerShell can find `psql`, `createdb`, and libpq’s dependencies. On Linux, use your distribution’s libpq runtime package. The app uses libpq through a local native binding.

From the project root in PowerShell, run these commands against a **new development database**:

```powershell
createdb -h localhost -U postgres pup_tiangge
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Initialize-Database.ps1 -Database pup_tiangge
psql -h localhost -U postgres -d pup_tiangge -c '\password tiangge_app'
```

PostgreSQL prompts for the database owner’s password and for the new application-role password. The migrations install the sample marketplace and development accounts from `002_seed.sql`. The setup script tracks applied migrations and can be rerun against databases initialized by that script.

Start the app:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__Tiangge = 'host=localhost port=5432 dbname=pup_tiangge user=tiangge_app password=YOUR_LOCAL_PASSWORD'
# Set this on Windows if libpq.dll is outside the normal DLL search path.
$env:Postgres__Library = 'C:\Postgre\bin\libpq.dll'
dotnet build
dotnet run --no-build --urls http://localhost:5010
```

Open [http://localhost:5010](http://localhost:5010). On Windows, update the libpq path to match your installation. Use libpq connection-string syntax and quote a password with special characters according to libpq rules. For HTTPS locally, trust the development certificate with `dotnet dev-certs https --trust` and use `--urls https://localhost:7010`. The application redirects to HTTPS outside Development.

Press **Ctrl+C** in the running app's terminal before rebuilding or starting another instance. On Windows, the running app holds the build output open and occupies port 5010.

For settings that persist across terminals, the Development profile also reads `.local/appsettings.json`. It accepts the JSON settings `ConnectionStrings:Tiangge` and `Postgres:Library`. The `.local` folder is excluded from Git and environment variables take precedence.

| Role | Seeded email | Development password |
| --- | --- | --- |
| Buyer | `marvin.bautista@pup-tiangge.test` | `Buyer@12345` |
| Seller | `nilo.santos@pup-tiangge.test` | `Seller@12345` |
| Admin | `admin@pup-tiangge.test` | `Admin@12345` |

## Workflow notes

- Guests can browse. Buyers and sellers use email accounts. A seller confirms a purchase using the buyer’s account email. The buyer receives an in-app notification and can review the purchase from the seller’s profile.
- PostgreSQL date and time rules use Asia/Manila. A valid permit enables public listings. Drafts, corrections, renewals, and moderation decisions are recorded in the database.
- Permits are private uploads served through authorized downloads. Uploaded payment QR codes appear only to signed-in users of the marketplace. The database seed uses example placeholders for historical permits and QR codes. Upload a real development fixture to exercise downloading or QR display.
- Followers receive in-app announcements and schedule changes based on their notification settings. The app checks for same-day reminders every five minutes while it is running.
- The buyer layout follows the provided wireframes and design system. Seller and admin pages follow the high-fidelity mobile exports. Wider layouts adapt those references. Plus Jakarta Sans loads through Google Fonts with a system fallback.
- Offline caching and push notifications are optional in the requirements and are outside this implementation. The built-in privacy notice is written for this local project and should be reviewed before public use.

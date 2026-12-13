# PUP Tiangge

PUP Tiangge is an ASP.NET Core MVC marketplace for discovering campus sellers at PUP. The app uses Razor views, cookie authentication, and PostgreSQL.

## Get your branch

Fork the [PUP Tiangge repository](https://github.com/gbrllyn/pup-tiangge) on GitHub if you need your own copy to push to. Install Git, then clone the repository that will host your branch. Replace `YOUR_GITHUB_USERNAME` with the owner of your fork or shared repository.

```powershell
git clone https://github.com/YOUR_GITHUB_USERNAME/pup-tiangge.git
cd pup-tiangge
git switch -c my-edits
```

If you already have a clone and an edited branch, work from that checkout and use `git switch my-edits` with your branch name. If the branch is already on GitHub but you need a new checkout, add `--branch my-edits` to `git clone` and skip the branch creation command.

## Local setup

Install the .NET 10 SDK and PostgreSQL 14 or later with the libpq client library, then start PostgreSQL. On Windows, add PostgreSQL’s `bin` directory to `PATH` so PowerShell can find `psql`, `createdb`, and libpq’s dependencies. On Linux, use your distribution’s libpq runtime package and run the PowerShell examples with PowerShell 7 (`pwsh` in place of `powershell`).

From the project root in PowerShell, run these commands against a **new development database**:

```powershell
createdb -h localhost -U postgres pup_tiangge
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Initialize-Database.ps1 -Database pup_tiangge
psql -h localhost -U postgres -d pup_tiangge -c '\password tiangge_app'
```

Use the PostgreSQL owner’s password when prompted, then choose a local password for `tiangge_app` when `\password` asks for it. If that role already has a password on your PostgreSQL server, reuse it and skip `\password`. The migrations install the sample marketplace and development accounts from `002_seed.sql`. After pulling branch changes that add migrations, rerun `Initialize-Database.ps1` against your existing development database to apply pending migrations.

Set `YOUR_LOCAL_PASSWORD` to the password for `tiangge_app`, then build and start the app.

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

Sign in as the seeded development admin to open the Admin Console. The **Queue** has pending seller permits and renewals. Open a submission to download its permit and approve it, request corrections, or reject it. Under **Users**, select **Manage** to edit account details, set a new password, suspend access, or delete an account. Password changes sign out existing Tiangge sessions. Deletion anonymizes the account and removes its private uploads while retaining marketplace records.

## Deploy your branch on Render

1. Commit the edits you tested locally and push the branch to the GitHub repository connected to your deployment. Replace `my-edits` with your branch name. `git remote -v` shows where `origin` points.

   ```powershell
   git status
   git add -p
   git commit -m "Describe your changes"
   git push -u origin my-edits
   git rev-parse --short HEAD
   ```

   Stage any new files with `git add` before committing. If your edits are already committed, start with `git push`.

2. Create a fresh Neon database for this deployment. From your edited checkout, use Node.js 22.20 or later and follow [the Neon database setup](docs/DEPLOY-FREE.md#1-set-up-neon) to apply the branch’s migrations, enable the `tiangge_app` role, and copy its pooled connection URL. This setup skips the local demo accounts.
3. In Render, choose **New → Web Service** and connect the GitHub repository you pushed to. Give the service its own name, select **`my-edits`** in **Branch**, choose **Docker**, and leave **Root Directory** blank to use the root `Dockerfile`. Add `TIANGGE_DATABASE_URL` with the pooled `tiangge_app` URL under **Environment Variables**, then deploy. [Render setup guide](https://render.com/docs/your-first-deploy)
4. Open the service’s `onrender.com` URL and verify that the live deploy shows the commit you pushed. Follow [the deployment guide](docs/DEPLOY-FREE.md#2-deploy-the-repository-on-render) to register and promote the first admin. If you enable Google sign-in, add this service’s HTTPS origin to your Google OAuth client.
5. To publish more changes, commit and push to the same branch. With **Auto-Deploy** set to **On Commit**, Render builds each push to that branch. With auto-deploy off, use **Manual Deploy → Deploy latest commit**. Apply any new database migrations to this service’s Neon database before deploying code that depends on them. [Render deploy options](https://render.com/docs/deploys)

### Run against Neon locally

After linking the Neon project and pulling the branch environment with the Neon CLI, initialize a fresh database using the [Neon database setup](docs/DEPLOY-FREE.md#1-set-up-neon). Use the CLI's direct `DATABASE_URL_UNPOOLED` for owner migrations and add a pooled `TIANGGE_DATABASE_URL` with the `tiangge_app` credentials to your local env file. Tiangge can also read `DATABASE_URL` directly when its login role is `tiangge_app`. ASP.NET Core uses libpq for the connection.

```powershell
npm run build
npm run start
```

The start command reads `.env` and `.env.local` with Node.js 22.20 or later. Shell environment variables take precedence. An explicit `ConnectionStrings__Tiangge` overrides the URL settings. Both env files are excluded from Git.

### Google sign-in

Create a **Web application** OAuth client in Google Auth Platform. Add the exact public app origin under **Authorized JavaScript origins**, and add `http://localhost:5010` if you use that local URL for development. Set `Authentication__Google__ClientId` to the web client ID and restart Tiangge. The app uses Google Identity Services with a same-origin form submission, so it only needs the client ID. [Google setup guide](https://developers.google.com/identity/gsi/web/guides/get-google-api-clientid)

On **Log in**, Google One Tap can automatically sign in eligible returning users with an active Google session. New users accept Tiangge's terms before creating an account. People with an existing Tiangge account can sign in with their password and connect a matching Google account from **Profile**. [Google's automatic sign-in requirements](https://developers.google.com/identity/gsi/web/guides/automatic-sign-in-sign-out)

## Workflow notes

- Guests can browse. Buyers and sellers use email accounts. A seller confirms a purchase using the buyer’s account email. The buyer receives an in-app notification and can review the purchase from the seller’s profile.
- PostgreSQL date and time rules use Asia/Manila. A valid permit enables public listings. Drafts, corrections, renewals, and moderation decisions are recorded in the database.
- Permits are private uploads served through authorized downloads. Uploaded payment QR codes appear only to signed-in users of the marketplace. The database seed uses example placeholders for historical permits and QR codes. Upload a real development fixture to exercise downloading or QR display.
- Followers receive in-app announcements and schedule changes based on their notification settings. The app checks for same-day reminders every five minutes while it is running.
- The buyer layout follows the provided wireframes and design system. Seller and admin pages follow the high-fidelity mobile exports. Wider layouts adapt those references. Plus Jakarta Sans loads through Google Fonts with a system fallback.
- Offline caching and push notifications are optional in the requirements and are outside this implementation. The built-in privacy notice is written for this local project and should be reviewed before public use.

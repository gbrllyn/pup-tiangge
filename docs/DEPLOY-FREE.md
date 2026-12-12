# Deploy pup-tiangge.com on Render and Neon

[Render's Free web service](https://render.com/docs/free) runs the .NET 10 Docker image. [Neon's Free plan](https://neon.com/docs/introduction/plans) stores the PostgreSQL records and uploads. The production domain is `pup-tiangge.com`, which requires control of that domain's DNS. The hosting, database, and HTTPS certificate can be free within the providers' allowances. Domain registration and renewal are separate.

## 1. Set up Neon

1. Create a Free Neon project with a fresh database. Copy the **direct** connection details for the owner role from the Neon connection dialog.
2. If the Neon CLI has pulled `DATABASE_URL_UNPOOLED` into your local env file, initialize the schema and set the application role's password:

   ```powershell
   npm run neon:migrate -- --set-app-password
   ```

   Omit `--set-app-password` on later runs to keep the role's existing password. If you have the connection details from the console instead of an env file, configure `psql` to use the owner's credentials and run:

   ```powershell
   $env:PGSSLMODE = 'verify-full'
   $env:PGSSLROOTCERT = 'system'
   powershell -NoProfile -ExecutionPolicy Bypass -File scripts/Initialize-Database.ps1 -Production -Database 'neondb' -DbHost 'YOUR_DIRECT_NEON_HOST' -Owner 'YOUR_NEON_OWNER_ROLE'
   psql -X -h YOUR_DIRECT_NEON_HOST -U YOUR_NEON_OWNER_ROLE -d neondb -c '\password tiangge_app'
   ```

   Use your actual database, direct hostname, and owner role. The migration creates `tiangge_app` through SQL so the application uses its existing row-level access rules. The production flag skips demo users. The `sslrootcert=system` setting requires libpq 16 or later. [Neon role management](https://neon.com/docs/manage/roles) · [PostgreSQL connection options](https://www.postgresql.org/docs/current/libpq-connect.html)

## 2. Deploy the repository on Render

1. Push the project to the Git repository you want Render to build. Connect it in Render and select **New → Web Service**, the **Docker** runtime, and a **Free** instance. Name the service `pup-tiangge`. The Dockerfile loads PostgreSQL's client library and listens internally on port `10000`.
2. Set `TIANGGE_DATABASE_URL` in Render's Environment settings. Use the password you set for `tiangge_app` as the URL-encoded password in the connection URL:

   ```text
   postgresql://tiangge_app:YOUR_ENCODED_PASSWORD@YOUR_POOLED_NEON_HOST/neondb?sslmode=verify-full&sslrootcert=system&connect_timeout=10
   ```

   Pick the pooled hostname for app traffic and use the direct endpoint for migrations.

   For temporary preview access, add `AllowedHosts` with both `pup-tiangge.com` and the exact `onrender.com` hostname assigned by Render, separated by a semicolon. The production default accepts `pup-tiangge.com`.
3. Deploy and open the Welcome page. Register your first administrator's account, then run `scripts/Promote-Admin.sql` against Neon as the owner with `-v "admin_email=YOUR_REGISTERED_EMAIL"`. In the Admin Console, create the approved categories and selling areas.

## 3. Connect pup-tiangge.com

In the Render service settings, add **pup-tiangge.com** under **Custom Domains**. Apply the DNS records Render shows at your domain registrar, then verify the domain in Render. Render handles HTTPS at its edge. Once the custom domain works, you can remove the temporary `AllowedHosts` override and disable the Render subdomain. [Render custom domains](https://render.com/docs/custom-domains)

Render Free sleeps after 15 idle minutes. The next visit can take time to start the app, in-app schedule reminders pause while it sleeps, and users may need to sign in again after a restart because the free instance's filesystem is ephemeral. PostgreSQL records and uploaded photos, permits, and QR images remain in Neon, within its storage allowance. [Render Free limits](https://render.com/docs/free) · [Neon plan allowances](https://neon.com/docs/introduction/plans)

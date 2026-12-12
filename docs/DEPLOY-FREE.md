# Deploy pup-tiangge.com on Render and Neon

[Render's Free web service](https://render.com/docs/free) runs the .NET 10 Docker image. [Neon's Free plan](https://neon.com/docs/introduction/plans) stores the PostgreSQL records and uploads. The production domain is `pup-tiangge.com`, which requires control of that domain's DNS. The hosting, database, and HTTPS certificate can be free within the providers' allowances. Domain registration and renewal are separate.

## 1. Set up Neon

1. Create a Free Neon project with a fresh database, or select Tiangge's existing project and intended branch. Generate a browser-ready copy of the production migrations:

   ```powershell
   npm run neon:export-schema
   ```

2. Open the [Neon SQL Editor](https://neon.com/docs/get-started/query-with-neon-sql-editor) as the database owner. Select the branch and database matching the app's connection string, paste all of `.local/neon-production-schema.sql`, and run it. The script uses the tracked migrations and skips demo users. On a fresh database, it creates the restricted `tiangge_app` role with login disabled and a temporary, server-generated password.
3. Under **Postgres database → Roles**, reset the password for `tiangge_app` to let Neon generate its runtime credential. Back in the SQL Editor, enable login:

   ```sql
   ALTER ROLE tiangge_app LOGIN;
   ```

   Copy the pooled connection URL for this role from **Connect**. Keep the real password out of SQL Editor queries. If the app role already has a working password, reuse its URL. [Neon role management](https://neon.com/docs/manage/roles)

For later migrations, `npm run neon:migrate` reads the direct owner URL from `DATABASE_URL_UNPOOLED` and applies the production migration history. It requires TCP connectivity to PostgreSQL. You can also regenerate the browser script for new migrations.

## 2. Deploy the repository on Render

1. Push the project to the Git repository you want Render to build. Connect it in Render and select **New → Web Service**, the **Docker** runtime, and a **Free** instance. Name the service `pup-tiangge`. The Dockerfile loads PostgreSQL's client library and listens internally on port `10000`.
2. Set `TIANGGE_DATABASE_URL` in Render's Environment settings. Use the password you set for `tiangge_app` as the URL-encoded password in the connection URL:

   ```text
   postgresql://tiangge_app:YOUR_ENCODED_PASSWORD@YOUR_POOLED_NEON_HOST/neondb?sslmode=verify-full&sslrootcert=system&connect_timeout=10
   ```

   Pick the pooled hostname for app traffic and use the direct endpoint for migrations.

   For temporary preview access, add `AllowedHosts` with both `pup-tiangge.com` and the exact `onrender.com` hostname assigned by Render, separated by a semicolon. The production default accepts `pup-tiangge.com`.
3. Deploy and open the Welcome page. Register your first administrator's account, then run this in the SQL Editor as the owner, substituting the exact registered email:

   ```sql
   UPDATE users SET role = 'admin'
   WHERE email = lower('YOUR_REGISTERED_EMAIL') AND status = 'active' AND role = 'buyer'
   RETURNING id;
   ```

   In the Admin Console, create the approved categories and selling areas.

## 3. Connect pup-tiangge.com

In the Render service settings, add **pup-tiangge.com** under **Custom Domains**. Apply the DNS records Render shows at your domain registrar, then verify the domain in Render. Render handles HTTPS at its edge. Once the custom domain works, you can remove the temporary `AllowedHosts` override and disable the Render subdomain. [Render custom domains](https://render.com/docs/custom-domains)

Render Free sleeps after 15 idle minutes. The next visit can take time to start the app, in-app schedule reminders pause while it sleeps, and users may need to sign in again after a restart because the free instance's filesystem is ephemeral. PostgreSQL records and uploaded photos, permits, and QR images remain in Neon, within its storage allowance. [Render Free limits](https://render.com/docs/free) · [Neon plan allowances](https://neon.com/docs/introduction/plans)

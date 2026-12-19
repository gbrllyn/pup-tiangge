# Deploy PUP Tiangge on Render and Neon

[Render's Free web service](https://render.com/docs/free) runs the .NET 10 Docker image and gives the app an HTTPS address ending in `onrender.com`. [Neon's Free plan](https://neon.com/docs/introduction/plans) stores the PostgreSQL records and uploads.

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

   Render sets `RENDER_EXTERNAL_HOSTNAME` automatically. Tiangge accepts that exact hostname, so you can use the free URL shown on the service page. [Render default environment variables](https://render.com/docs/environment-variables#render_external_hostname)
3. Deploy and open the Welcome page. Register your first administrator's account, then run this in the SQL Editor as the owner, substituting the exact registered email:

   ```sql
   UPDATE users SET role = 'admin'
   WHERE email = lower('YOUR_REGISTERED_EMAIL') AND status = 'active' AND role = 'buyer'
   RETURNING id;
   ```

   Sign in with that account to open the Admin Console. The production migrations install the default categories. Use **Catalog** to manage categories. Migration 015 assigns schedules to the Lagoon. Keep the development demo account out of production.

4. For Google sign-in, add the Render HTTPS origin and any custom Tiangge domain to the web client's authorized JavaScript origins. Set `Authentication__Google__ClientId` in Render's Environment settings. [Google sign-in setup](../README.md#google-sign-in)

Render Free sleeps after 15 idle minutes. The next visit can take time to start the app, in-app schedule reminders pause while it sleeps, and users may need to sign in again after a restart because the free instance's filesystem is ephemeral. PostgreSQL records and uploaded photos, permits, and QR images remain in Neon, within its storage allowance. [Render Free limits](https://render.com/docs/free) · [Neon plan allowances](https://neon.com/docs/introduction/plans)

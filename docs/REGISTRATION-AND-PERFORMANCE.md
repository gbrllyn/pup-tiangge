# Registration, request performance, and Render rollout

## Findings and diff groups

| Area | Root cause and original location | Changes |
| --- | --- | --- |
| Seller registration | `Controllers/AccountController.cs:36` allowed repeat posts. `Services/Marketplace.cs:58` inserted only the account and mapped every PostgreSQL unique violation to an email error. The category was carried to `Controllers/SellerController.cs:17` through a redirect. `db/migrations/001_create_schema.sql:28` enforced uniqueness on the original email text. | `Services/Registration.cs` checks the normalized email asynchronously and uses a targeted conflict clause for concurrent inserts. The same form key and password can replay a completed buyer registration. Seller signup writes a private starter profile in the same transaction. Permit review still controls seller privileges and visibility. |
| Slow requests | `Data/Database.cs:56` opened a blocking libpq connection and issued several setup calls for each database operation. `Program.cs:49` used this path for every authenticated request. `Services/Discovery.cs:23` repeatedly loaded reference tables, and `Controllers/HomeController.cs:62` loaded an entire seller page to show one product. `Services/Media.cs:8` buffered uploads and materialized downloads as hexadecimal text. | The app uses pooled Npgsql and async I/O with request cancellation, including streaming media. Reference data is cached for five minutes and invalidated after catalog writes. Marketplace fragments read current listing visibility and ratings on each request. Public and management lists use stable SQL ordering and bounded pages. The product page queries only its own details, gallery, and relevant seller fields. |
| Loading states | `Controllers/HomeController.cs:37` waited for the marketplace listings before sending the view, and `Views/Home/Index.cshtml` combined the search shell and listings. The registration submit control had no pending state. | `Views/Home/Index.cshtml` sends an interactive marketplace shell and fetches `_BrowseResults.cshtml`. It shows a loading state, retry button, and a full-page link for browsers with JavaScript disabled. The submit button shows progress while the rest of the page stays interactive. |
| Batch and background work | `Services/Selling.cs:233` and `:261` validated and inserted schedule products individually. `Services/Marketplace.cs:140` inserted every follower notification before returning to the seller, while the periodic reminders job used the same blocking driver. | Schedule associations use set-based SQL. Follower jobs are stored in the same transaction as the seller change. `Services/NotificationWorker.cs` receives a bounded channel signal after commit, polls for missed signals, and delivers notifications in 500-row transactions using scopes created by the worker. Reminder writes also run in bounded batches. |

The application uses custom cookie authentication, PostgreSQL access rules, tracked SQL migrations, and ASP.NET Core's password hasher. The normalized email is global across account roles and statuses. Suspended accounts keep their email. Account deletion replaces the email with an anonymized address, which releases the previous address. The schema has no email-confirmation status. The registration tests exercise PostgreSQL through the MVC form, including antiforgery and sign-in cookies.

## Existing Render deployment

1. With the direct Neon database owner connection, check whether the migration would find conflicts. Review any returned IDs before rollout. The query reports IDs without exposing account email addresses.

   ```sql
   SELECT array_agg(id ORDER BY id) AS conflicting_user_ids
   FROM users
   GROUP BY lower(regexp_replace(email, '^[[:space:]]+|[[:space:]]+$', '', 'g'))
   HAVING count(*) > 1;
   ```

2. Apply migrations 008 and 009 using `npm run neon:migrate` with `DATABASE_URL_UNPOOLED` set to the direct owner URL. Migration 008 checks again inside its transaction and fails without changing accounts if it finds a conflict. Resolve collisions with the affected users before retrying. It takes a write-conflicting lock while adding the generated column and indexes, so use a low-traffic window.
3. Keep `TIANGGE_DATABASE_URL` set to the pooled `tiangge_app` URL in Render. Deploy the Docker build after the migrations. Set the Render health check path to `/health`. This is a process liveness check and performs no database work. The worker connects asynchronously and retries pending jobs after a restart.
4. Verify `/health`, the marketplace shell and results, seller registration, and a signed-in page. Render Free web services sleep after 15 minutes without inbound traffic. Check the service's compute plan in its dashboard to interpret cold-start measurements.

## Local verification

Build with `dotnet build`. For production assets outside Docker, run `npm ci` and `npm run build:assets` before publishing. Docker builds the assets in its Node stage. Development uses the source files. The app enables Brotli and gzip compression and gives versioned static assets an immutable cache lifetime.

For registration tests, initialize and start the app against a disposable PostgreSQL database with a name ending in `_test`. Set the usual `PGHOST`, `PGPORT`, `PGDATABASE`, and `PGUSER` variables for the test owner, then run `python tests/registration.py http://127.0.0.1:5010`. The test creates separate accounts and temporarily installs a trigger to force a seller-profile insert failure.

## Timing sample

The before/after comparison used sequential loopback HTTP requests, seeded PostgreSQL data, and the median time to first byte of five requests after one initial request per route. The two app builds used the same demo catalog. These measurements include MVC and database time on the local machine.

| Request | Before | After |
| --- | ---: | ---: |
| Welcome | 56 ms | 4 ms |
| Marketplace | 85 ms | 4 ms for the shell |
| Marketplace products | 82 ms | 4 ms for the shell |
| Categories | 54 ms | 3 ms |
| Seller registration form | 57 ms | 4 ms |
| Product detail | 240 ms | 7 ms |

The first marketplace fragment took about 20 ms locally. Cached requests took about 3 ms. The original full marketplace HTML was about 23 KB and the updated initial shell was about 10 KB before compression. The fragment adds the listing markup after the shell loads.

Before the changes, individual public Render samples took 3.27 s for the welcome route, 3.47 s for the marketplace, and 8.95 s for product detail. Those are external observations without a controlled production load or cold-start classification. The revised code needs a Render deployment to measure production improvements.

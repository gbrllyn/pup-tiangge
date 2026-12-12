import { spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";

try {
    if (process.argv.slice(2).includes("--set-app-password")) {
        throw new Error("Neon does not accept the password hash produced by psql's password command. See docs/DEPLOY-FREE.md for the Neon SQL Editor and role password steps.");
    }
    const connection = new URL(process.env.DATABASE_URL_UNPOOLED ?? "");
    const database = decodeURIComponent(connection.pathname.slice(1));
    const owner = decodeURIComponent(connection.username);
    if (!["postgres:", "postgresql:"].includes(connection.protocol) ||
        connection.hostname.includes("-pooler") || !database || !owner || owner === "tiangge_app") {
        throw new Error("Set DATABASE_URL_UNPOOLED to the direct PostgreSQL URL for the database owner.");
    }

    const env = {
        ...process.env,
        PGHOST: connection.hostname,
        PGPORT: connection.port || "5432",
        PGDATABASE: database,
        PGUSER: owner,
        PGPASSWORD: decodeURIComponent(connection.password),
        PGSSLMODE: connection.searchParams.get("sslmode") || "require",
        PGCHANNELBINDING: connection.searchParams.get("channel_binding") || "prefer",
        PGCONNECT_TIMEOUT: connection.searchParams.get("connect_timeout") || "8"
    };
    const rootCertificate = connection.searchParams.get("sslrootcert");
    if (rootCertificate) {
        env.PGSSLROOTCERT = rootCertificate;
    }

    const windows = process.platform === "win32";
    const shell = windows ? "powershell.exe" : "pwsh";
    const migrationScript = fileURLToPath(new URL("./Initialize-Database.ps1", import.meta.url));
    run(shell, [
        "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", migrationScript, "-Production",
        "-Database", database, "-DbHost", env.PGHOST, "-Port", env.PGPORT, "-Owner", owner
    ], env);
} catch (error) {
    console.error(error.code === "ERR_INVALID_URL"
        ? "Set DATABASE_URL_UNPOOLED to the direct PostgreSQL URL for the database owner."
        : error.message);
    process.exitCode = 1;
}

function run(command, args, env) {
    const result = spawnSync(command, args, { env, stdio: "inherit" });
    if (result.error) {
        throw result.error;
    }
    if (result.status !== 0) {
        throw new Error(command + " failed. See the output above.");
    }
}

import { mkdirSync, readFileSync, readdirSync, writeFileSync } from "node:fs";

const migrations = new URL("../db/migrations/", import.meta.url);
const output = new URL("../.local/neon-production-schema.sql", import.meta.url);
const seed = "002_seed.sql";
const names = readdirSync(migrations).filter(name => /^[0-9]+_[a-z_]+\.sql$/.test(name)).sort();
const sections = names.map(name => {
    if (name === seed) {
        return `    INSERT INTO tiangge_migrations(name, skipped) VALUES ('${seed}', TRUE)
    ON CONFLICT (name) DO NOTHING;`;
    }

    const source = readFileSync(new URL(name, migrations), "utf8").trim();
    const roleBootstrap = name === "003_access_rules.sql" ? `
        -- Bootstrap a restricted role without exposing a usable password in query history.
        IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'tiangge_app') THEN
            EXECUTE format('CREATE ROLE tiangge_app NOLOGIN PASSWORD %L',
                gen_random_uuid()::text || gen_random_uuid()::text);
        END IF;
` : "";
    return `    IF NOT EXISTS (SELECT FROM tiangge_migrations WHERE name = '${name}') THEN${roleBootstrap}
        EXECUTE $tiangge_migration$
${source}
$tiangge_migration$;
        INSERT INTO tiangge_migrations(name) VALUES ('${name}');
    END IF;`;
});

mkdirSync(new URL("./", output), { recursive: true });
writeFileSync(output, `-- Run the whole script in the Neon SQL Editor for Tiangge's production database.
DO $tiangge_setup$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('pup-tiangge-migrations'));
    PERFORM set_config('search_path', 'public', TRUE);

    CREATE TABLE IF NOT EXISTS tiangge_migrations (
        name TEXT PRIMARY KEY,
        applied_at TIMESTAMPTZ NOT NULL DEFAULT now(),
        skipped BOOLEAN NOT NULL DEFAULT FALSE
    );
    ALTER TABLE tiangge_migrations ADD COLUMN IF NOT EXISTS skipped BOOLEAN NOT NULL DEFAULT FALSE;
    IF EXISTS (SELECT FROM tiangge_migrations WHERE name = '${seed}' AND NOT skipped) THEN
        RAISE EXCEPTION 'The database has demo seed data. Use a fresh production database.';
    END IF;

${sections.join("\n\n")}
END;
$tiangge_setup$;

SELECT name, skipped FROM public.tiangge_migrations ORDER BY name;
`);
console.log("Created .local/neon-production-schema.sql");

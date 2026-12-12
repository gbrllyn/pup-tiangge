param(
    [string]$Database = 'pup_tiangge',
    [string]$DbHost = 'localhost',
    [int]$Port = 5432,
    [string]$Owner = 'postgres',
    [switch]$Production
)
$ErrorActionPreference = 'Stop'
$client = @('-X', '-h', $DbHost, '-p', $Port, '-U', $Owner, '-d', $Database, '-v', 'ON_ERROR_STOP=1')
$files = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot '../db/migrations') -Filter '*.sql' | Sort-Object Name
& psql @client -c 'CREATE TABLE IF NOT EXISTS tiangge_migrations (name TEXT PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now(), skipped BOOLEAN NOT NULL DEFAULT FALSE)'
if ($LASTEXITCODE -ne 0) { throw 'Connect to an existing database as its owner before applying migrations.' }
& psql @client -c 'ALTER TABLE tiangge_migrations ADD COLUMN IF NOT EXISTS skipped BOOLEAN NOT NULL DEFAULT FALSE'
if ($LASTEXITCODE -ne 0) { throw 'Could not update migration history.' }
if ($Production) {
    $demoAccounts = & psql @client -Atc "SELECT EXISTS (SELECT FROM tiangge_migrations WHERE name='002_seed.sql' AND NOT skipped)"
    if ($LASTEXITCODE -ne 0) { throw 'Could not check whether demo data was loaded.' }
    if ($demoAccounts -eq 't') { throw 'The database has demo seed data. Use a fresh production database.' }
}
$applied = & psql @client -Atc 'SELECT name FROM tiangge_migrations'
if ($LASTEXITCODE -ne 0) { throw 'Could not read migration history.' }
foreach ($migration in $files) {
    if ($migration.Name -in $applied) { continue }
    if ($migration.Name -notmatch '^[0-9]+_[a-z_]+[.]sql$') { throw "Unexpected migration name $($migration.Name)" }
    if ($Production -and $migration.Name -eq '002_seed.sql') {
        & psql @client -c "INSERT INTO tiangge_migrations(name, skipped) VALUES ('002_seed.sql', true)"
        if ($LASTEXITCODE -ne 0) { throw 'Could not record the skipped demo seed.' }
        continue
    }
    Write-Host "Applying $($migration.Name)"
    & psql @client --single-transaction -f $migration.FullName -c "INSERT INTO tiangge_migrations(name) VALUES('$($migration.Name)')"
    if ($LASTEXITCODE -ne 0) { throw "Migration failed $($migration.Name)" }
}
Write-Host 'Database migrations applied.'

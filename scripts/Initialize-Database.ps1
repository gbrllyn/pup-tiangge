param(
    [string]$Database = 'pup_tiangge',
    [string]$DbHost = 'localhost',
    [int]$Port = 5432,
    [string]$Owner = 'postgres'
)
$ErrorActionPreference = 'Stop'
$client = @('-X', '-h', $DbHost, '-p', $Port, '-U', $Owner, '-d', $Database, '-v', 'ON_ERROR_STOP=1')
$files = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot '../db/migrations') -Filter '*.sql' | Sort-Object Name
& psql @client -c 'CREATE TABLE IF NOT EXISTS tiangge_migrations (name TEXT PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now())'
if ($LASTEXITCODE -ne 0) { throw 'Connect to an existing database as its owner before applying migrations.' }
$applied = & psql @client -Atc 'SELECT name FROM tiangge_migrations'
if ($LASTEXITCODE -ne 0) { throw 'Could not read migration history.' }
foreach ($migration in $files) {
    if ($migration.Name -in $applied) { continue }
    if ($migration.Name -notmatch '^[0-9]+_[a-z_]+[.]sql$') { throw "Unexpected migration name $($migration.Name)" }
    Write-Host "Applying $($migration.Name)"
    & psql @client --single-transaction -f $migration.FullName -c "INSERT INTO tiangge_migrations(name) VALUES('$($migration.Name)')"
    if ($LASTEXITCODE -ne 0) { throw "Migration failed $($migration.Name)" }
}
Write-Host 'Database migrations applied.'

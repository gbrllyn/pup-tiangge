using System.Globalization;
using Npgsql;
using NpgsqlTypes;

namespace Tiangge.Data;

public sealed class Row(Dictionary<string, string> values)
{
    public string this[string name] => values.GetValueOrDefault(name, "");
    public int Id => Int("id");
    public int Int(string name) => int.Parse(this[name], CultureInfo.InvariantCulture);
    public bool True(string name) => this[name] == "t";
    public decimal Money(string name) => decimal.Parse(this[name], CultureInfo.InvariantCulture);
}

public sealed class Database : IAsyncDisposable
{
    private readonly NpgsqlDataSource source;

    public Database(IConfiguration config)
    {
        var settings = config.GetConnectionString("Tiangge");
        var usesDatabaseUrl = string.IsNullOrWhiteSpace(settings);
        if (usesDatabaseUrl)
        {
            settings = config["TIANGGE_DATABASE_URL"];
            if (string.IsNullOrWhiteSpace(settings))
                settings = config["DATABASE_URL"];
        }

        if (string.IsNullOrWhiteSpace(settings))
            throw new InvalidOperationException("Set TIANGGE_DATABASE_URL, DATABASE_URL, or ConnectionStrings__Tiangge.");

        var connection = Uri.TryCreate(settings, UriKind.Absolute, out var uri) && uri.Scheme is "postgres" or "postgresql"
            ? FromUrl(uri) : FromSettings(settings);
        if (usesDatabaseUrl && connection.Username != "tiangge_app")
            throw new InvalidOperationException("Configure the application URL with the tiangge_app database role.");
        source = new NpgsqlDataSourceBuilder(connection.ConnectionString).EnableUnmappedTypes().Build();
    }

    private static NpgsqlConnectionStringBuilder FromUrl(Uri url)
    {
        var credentials = url.UserInfo.Split(':', 2);
        var options = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(url.Query);
        var settings = new NpgsqlConnectionStringBuilder
        {
            Host = url.Host,
            Port = url.Port < 0 ? 5432 : url.Port,
            Database = Uri.UnescapeDataString(url.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(credentials[0]),
            Password = credentials.Length > 1 ? Uri.UnescapeDataString(credentials[1]) : "",
            SslMode = SslMode.VerifyFull,
            Timeout = 8
        };
        if (options.TryGetValue("sslmode", out var ssl))
            settings.SslMode = Enum.Parse<SslMode>(ssl.ToString().Replace("-", ""), ignoreCase: true);
        if (options.TryGetValue("channel_binding", out var binding))
            settings["Channel Binding"] = binding.ToString();
        if (options.TryGetValue("sslrootcert", out var rootCertificate))
            settings.RootCertificate = rootCertificate.ToString();
        if (options.TryGetValue("connect_timeout", out var timeout) && int.TryParse(timeout, out var seconds))
            settings.Timeout = seconds;
        return settings;
    }

    private static NpgsqlConnectionStringBuilder FromSettings(string settings)
    {
        if (settings.Contains(';'))
            return new NpgsqlConnectionStringBuilder(settings);

        // Development also accepts the existing libpq key=value configuration.
        var connection = new NpgsqlConnectionStringBuilder();
        foreach (System.Text.RegularExpressions.Match option in System.Text.RegularExpressions.Regex.Matches(settings,
            """(?<key>\w+)\s*=\s*(?:'(?<value>(?:\\.|[^'])*)'|(?<value>(?:\\.|\S)+))"""))
        {
            var value = System.Text.RegularExpressions.Regex.Replace(option.Groups["value"].Value, """\\(.)""", "$1");
            connection[option.Groups["key"].Value.ToLowerInvariant() switch
            {
                "dbname" => "Database", "user" => "Username", "sslmode" => "SSL Mode",
                "connect_timeout" => "Timeout", "channel_binding" => "Channel Binding",
                "sslrootcert" => "Root Certificate", var key => key
            }] = option.Groups["key"].Value.Equals("sslmode", StringComparison.OrdinalIgnoreCase) ? value.Replace("-", "") : value;
        }
        return connection;
    }

    public async Task<T> Run<T>(int userId, string role, Func<Session, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var session = new Session(connection, transaction, cancellationToken);
        await session.Execute("""
            SELECT set_config('TimeZone', 'Asia/Manila', true) AS timezone,
                   set_config('app.user_id', $1, true) AS request_user,
                   set_config('app.role', $2, true) AS request_role
            """, userId == 0 ? "" : userId.ToString(CultureInfo.InvariantCulture), role);
        var result = await work(session);
        await transaction.CommitAsync(cancellationToken);
        session.NotifyCommitted();
        return result;
    }

    public async Task<Row?> ActiveSession(int id, CancellationToken cancellationToken)
    {
        await using var connection = await source.OpenConnectionAsync(cancellationToken);
        var session = new Session(connection, null, cancellationToken);
        return await session.One("SELECT id,first_name,role,session_version FROM users WHERE id=$1 AND status='active'", id);
    }

    public ValueTask DisposeAsync() => source.DisposeAsync();
}

public sealed class Session(NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken)
{
    internal event Action? Committed;
    internal void NotifyCommitted() => Committed?.Invoke();

    private NpgsqlCommand Command(string sql, object?[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var value in parameters)
        {
            command.Parameters.Add(value switch
            {
                null => new NpgsqlParameter { Value = DBNull.Value, NpgsqlDbType = NpgsqlDbType.Unknown },
                byte[] bytes => new NpgsqlParameter<byte[]> { TypedValue = bytes },
                int[] ids => new NpgsqlParameter<int[]> { TypedValue = ids },
                Guid[] ids => new NpgsqlParameter<Guid[]> { TypedValue = ids },
                Stream stream => new NpgsqlParameter { Value = stream, NpgsqlDbType = NpgsqlDbType.Bytea },
                _ => new NpgsqlParameter
                {
                    Value = value switch
                    {
                        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        TimeOnly time => time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!
                    },
                    NpgsqlDbType = NpgsqlDbType.Unknown
                }
            });
        }
        return command;
    }

    public async Task<bool> StreamContent(string sql, Func<string, long, Stream> openResponse, params object?[] args)
    {
        await using var command = Command(sql, args);
        await using var reader = await command.ExecuteReaderAsync(System.Data.CommandBehavior.SequentialAccess, cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return false;

        var type = await reader.GetFieldValueAsync<string>(0, cancellationToken);
        var length = await reader.GetFieldValueAsync<int>(1, cancellationToken);
        await using var content = await reader.GetStreamAsync(2, cancellationToken);
        await content.CopyToAsync(openResponse(type, length), cancellationToken);
        return true;
    }

    public async Task<List<Row>> Query(string sql, params object?[] parameters)
    {
        await using var command = Command(sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<Row>();
        var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
        while (await reader.ReadAsync(cancellationToken))
        {
            var values = new Dictionary<string, string>(columns.Length);
            for (var i = 0; i < columns.Length; i++)
                values.Add(columns[i], reader.GetValue(i) switch
                {
                    DBNull => "",
                    bool flag => flag ? "t" : "f",
                    DateTime date => date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    TimeOnly time => time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    TimeSpan time => time.ToString("c", CultureInfo.InvariantCulture),
                    var value => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
                });
            rows.Add(new Row(values));
        }
        return rows;
    }

    public async Task<Row?> One(string sql, params object?[] args) =>
        (await Query(sql, args)).FirstOrDefault();

    public async Task Execute(string sql, params object?[] args)
    {
        await using var command = Command(sql, args);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

using System.Globalization;
using System.Runtime.InteropServices;

namespace Tiangge.Data;

public sealed class Row(Dictionary<string, string> values)
{
    public string this[string name] => values.GetValueOrDefault(name, "");
    public int Id => Int("id");
    public int Int(string name) => int.Parse(this[name], CultureInfo.InvariantCulture);
    public bool True(string name) => this[name] == "t";
    public decimal Money(string name) => decimal.Parse(this[name], CultureInfo.InvariantCulture);
}

public sealed class Database
{
    private readonly string connectionString;
    private readonly bool usesDatabaseUrl;

    public Database(IConfiguration config)
    {
        connectionString = config.GetConnectionString("Tiangge") ?? "";
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = config["TIANGGE_DATABASE_URL"] ?? "";
            if (string.IsNullOrWhiteSpace(connectionString))
                connectionString = config["DATABASE_URL"] ?? "";
            usesDatabaseUrl = true;
        }
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException(
                "The PostgreSQL connection is missing. Set TIANGGE_DATABASE_URL, DATABASE_URL, or ConnectionStrings__Tiangge.");
        Pg.Load(config["Postgres:Library"]);
    }

    public void CheckReady()
    {
        try
        {
            using var session = new Session(connectionString);
            if (usesDatabaseUrl && session.One("SELECT current_user = 'tiangge_app' AS app_role")?.True("app_role") != true)
                throw new InvalidOperationException(
                    "Configure TIANGGE_DATABASE_URL with the tiangge_app role. Use the database owner only to apply migrations.");
            if (session.One("""
                SELECT to_regclass('public.public_products') IS NOT NULL
                   AND to_regclass('public.product_images') IS NOT NULL
                   AND EXISTS (SELECT FROM information_schema.columns
                       WHERE table_schema='public' AND table_name='users' AND column_name='session_version') AS ready
                """)?.True("ready") != true)
                throw new InvalidOperationException(
                    "The PostgreSQL schema is incomplete. Apply db/migrations with scripts/Initialize-Database.ps1.");
        }
        catch (DllNotFoundException error)
        {
            throw new InvalidOperationException(
                "The PostgreSQL client library could not load. Install libpq and set Postgres__Library to its full path.",
                error);
        }
    }

    public T Run<T>(int userId, string role, Func<Session, T> work)
    {
        using var session = new Session(connectionString);
        session.Execute("BEGIN");
        session.Execute("SET LOCAL TIME ZONE 'Asia/Manila'");
        session.Execute("SELECT set_config('app.user_id', $1, true) AS request_user, set_config('app.role', $2, true) AS request_role",
            userId == 0 ? "" : userId.ToString(CultureInfo.InvariantCulture), role);
        var result = work(session);
        session.Execute("COMMIT");
        return result;
    }
}

public sealed class DatabaseException(string code, string message) : Exception(message)
{
    public string Code => code;
}

public sealed class Session : IDisposable
{
    private IntPtr connection;

    internal Session(string connectionString)
    {
        connection = Pg.PQconnectdb(connectionString);
        if (connection == IntPtr.Zero || Pg.PQstatus(connection) != 0 || Pg.PQsetClientEncoding(connection, "UTF8") != 0)
        {
            Dispose();
            throw new InvalidOperationException("Could not connect to PostgreSQL. Check the connection settings and server.");
        }
    }

    public List<Row> Query(string sql, params object?[] parameters)
    {
        var pointers = new IntPtr[parameters.Length];
        IntPtr result = IntPtr.Zero;
        try
        {
            for (var i = 0; i < parameters.Length; i++)
            {
                var value = parameters[i] switch
                {
                    null => null,
                    DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    TimeOnly time => time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                    byte[] bytes => "\\x" + Convert.ToHexString(bytes),
                    _ => Convert.ToString(parameters[i], CultureInfo.InvariantCulture)
                };
                if (value is not null)
                    pointers[i] = Marshal.StringToCoTaskMemUTF8(value);
            }

            result = Pg.PQexecParams(connection, sql, pointers.Length, IntPtr.Zero, pointers,
                IntPtr.Zero, IntPtr.Zero, 0);
            if (result == IntPtr.Zero)
                throw new DatabaseException("", "PostgreSQL returned no result.");
            if (Pg.PQresultStatus(result) is not (1 or 2))
                throw new DatabaseException(Read(Pg.PQresultErrorField(result, 'C')),
                    Read(Pg.PQresultErrorField(result, 'M')));
            var rows = new List<Row>();
            var columnCount = Pg.PQnfields(result);
            var names = Enumerable.Range(0, columnCount).Select(i => Read(Pg.PQfname(result, i))).ToArray();
            var count = Pg.PQntuples(result);
            for (var row = 0; row < count; row++)
            {
                var values = new Dictionary<string, string>(columnCount);
                for (var column = 0; column < columnCount; column++)
                    values.Add(names[column], Read(Pg.PQgetvalue(result, row, column)));
                rows.Add(new Row(values));
            }
            return rows;
        }
        finally
        {
            if (result != IntPtr.Zero)
                Pg.PQclear(result);
            foreach (var pointer in pointers)
                Marshal.FreeCoTaskMem(pointer);
        }
    }

    public Row? One(string sql, params object?[] args) => Query(sql, args).FirstOrDefault();
    public void Execute(string sql, params object?[] args) => Query(sql, args);
    private static string Read(IntPtr value) => Marshal.PtrToStringUTF8(value) ?? "";

    public void Dispose()
    {
        if (connection == IntPtr.Zero)
            return;
        Pg.PQfinish(connection);
        connection = IntPtr.Zero;
    }
}

internal static class Pg
{
    internal static void Load(string? path) =>
        NativeLibrary.SetDllImportResolver(typeof(Pg).Assembly, (name, assembly, _) =>
        {
            if (name != "tiangge_libpq")
                return IntPtr.Zero;
            if (!string.IsNullOrWhiteSpace(path))
                return NativeLibrary.Load(Path.GetFullPath(path), assembly,
                    DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.SafeDirectories);
            var library = OperatingSystem.IsWindows() ? "libpq.dll" :
                OperatingSystem.IsMacOS() ? "libpq.5.dylib" : "libpq.so.5";
            return NativeLibrary.Load(library, assembly, null);
        });

    private const string Library = "tiangge_libpq";

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr PQconnectdb([MarshalAs(UnmanagedType.LPUTF8Str)] string settings);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int PQstatus(IntPtr connection);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int PQsetClientEncoding(IntPtr connection, [MarshalAs(UnmanagedType.LPUTF8Str)] string encoding);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void PQfinish(IntPtr connection);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr PQexecParams(IntPtr connection, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql,
        int count, IntPtr types, [In] IntPtr[] values, IntPtr lengths, IntPtr formats, int resultFormat);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int PQresultStatus(IntPtr result);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr PQresultErrorField(IntPtr result, int field);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int PQnfields(IntPtr result);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int PQntuples(IntPtr result);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr PQfname(IntPtr result, int column);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr PQgetvalue(IntPtr result, int row, int column);
    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void PQclear(IntPtr result);
}

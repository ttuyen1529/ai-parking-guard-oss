using System.Data;
using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;

namespace Apg.Edge.Db;

/// <summary>SQLite WAL, một file. Mỗi thao tác mở kết nối mới (pool của Microsoft.Data.Sqlite lo phần tái dùng).</summary>
public sealed class Database
{
    private readonly string _connectionString;

    static Database()
    {
        SqlMapper.AddTypeHandler(new DateTimeOffsetHandler());
        SqlMapper.AddTypeHandler(new NullableDateTimeOffsetHandler());
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public Database(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (dir is not null)
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
        }.ToString();
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        c.Execute("PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;");
        return c;
    }

    /// <summary>Chạy các file Migrations/NNNN_*.sql chưa chạy, theo <c>PRAGMA user_version</c>.</summary>
    public void Migrate()
    {
        using var c = Open();
        c.Execute("PRAGMA journal_mode = WAL;");
        var current = c.ExecuteScalar<long>("PRAGMA user_version;");
        var asm = typeof(Database).Assembly;
        var scripts = asm.GetManifestResourceNames()
            .Where(n => n.Contains(".Db.Migrations.", StringComparison.Ordinal) && n.EndsWith(".sql", StringComparison.Ordinal))
            .Select(n => (Name: n, Version: int.Parse(n.Split(".Db.Migrations.")[1][..4], CultureInfo.InvariantCulture)))
            .Where(s => s.Version > current)
            .OrderBy(s => s.Version);

        foreach (var (name, version) in scripts)
        {
            using var stream = asm.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            var sql = reader.ReadToEnd();
            using var tx = c.BeginTransaction();
            c.Execute(sql, transaction: tx);
            c.Execute($"PRAGMA user_version = {version.ToString(CultureInfo.InvariantCulture)};", transaction: tx);
            tx.Commit();
        }
    }

    /// <summary>Thời gian lưu dạng ISO 8601 có múi giờ (06 mục 6.1).</summary>
    public static string Iso(DateTimeOffset t) => t.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);

    public static string? Iso(DateTimeOffset? t) => t is { } v ? Iso(v) : null;

    private sealed class DateTimeOffsetHandler : SqlMapper.TypeHandler<DateTimeOffset>
    {
        public override DateTimeOffset Parse(object value) => DateTimeOffset.Parse((string)value, CultureInfo.InvariantCulture);

        public override void SetValue(IDbDataParameter parameter, DateTimeOffset value) => parameter.Value = Iso(value);
    }

    private sealed class NullableDateTimeOffsetHandler : SqlMapper.TypeHandler<DateTimeOffset?>
    {
        public override DateTimeOffset? Parse(object value) =>
            value is string s ? DateTimeOffset.Parse(s, CultureInfo.InvariantCulture) : null;

        public override void SetValue(IDbDataParameter parameter, DateTimeOffset? value) =>
            parameter.Value = value is { } v ? Iso(v) : DBNull.Value;
    }
}

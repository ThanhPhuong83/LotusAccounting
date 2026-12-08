using System.Reflection;
using Dapper;
using Npgsql;

namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>Nguồn kết nối Postgres dùng chung (pool của Npgsql).</summary>
public sealed class Db : IDisposable
{
    private readonly NpgsqlDataSource _source;

    public Db(string connectionString)
    {
        _source = NpgsqlDataSource.Create(connectionString);
    }

    public async Task<NpgsqlConnection> OpenAsync(CancellationToken ct = default)
        => await _source.OpenConnectionAsync(ct);

    public void Dispose() => _source.Dispose();

    static Db()
    {
        // Cột snake_case → thuộc tính PascalCase (company_id → CompanyId).
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }
}

/// <summary>
/// Chạy các tệp Sql/*.sql nhúng trong dll theo thứ tự tên, mỗi tệp một transaction,
/// ghi lại vào schema_migrations. Khoá advisory để hai tiến trình không chạy chồng nhau.
/// </summary>
public static class Migrator
{
    private const long LockKey = 7_428_001;

    public static async Task RunAsync(Db db, ILogger logger)
    {
        await using var conn = await db.OpenAsync();
        await conn.ExecuteAsync("select pg_advisory_lock(@k)", new { k = LockKey });
        try
        {
            await conn.ExecuteAsync("""
                create table if not exists schema_migrations (
                    version    text primary key,
                    applied_at timestamptz not null default now())
                """);
            var applied = (await conn.QueryAsync<string>("select version from schema_migrations")).ToHashSet();

            var asm = Assembly.GetExecutingAssembly();
            var scripts = asm.GetManifestResourceNames()
                .Where(n => n.StartsWith("sql.", StringComparison.Ordinal))
                .OrderBy(n => n, StringComparer.Ordinal);

            foreach (var res in scripts)
            {
                var version = res["sql.".Length..^".sql".Length];
                if (applied.Contains(version)) continue;

                await using var stream = asm.GetManifestResourceStream(res)!;
                using var reader = new StreamReader(stream);
                var sql = await reader.ReadToEndAsync();

                await using var tx = await conn.BeginTransactionAsync();
                await conn.ExecuteAsync(sql, transaction: tx);
                await conn.ExecuteAsync("insert into schema_migrations(version) values (@version)", new { version }, tx);
                await tx.CommitAsync();
                logger.LogInformation("Đã chạy migration {Version}", version);
            }
        }
        finally
        {
            await conn.ExecuteAsync("select pg_advisory_unlock(@k)", new { k = LockKey });
        }
    }
}

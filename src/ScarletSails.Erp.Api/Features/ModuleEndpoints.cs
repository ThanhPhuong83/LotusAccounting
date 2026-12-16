using System.Data;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <param name="Modules">Mã các phân hệ bật; null = dùng tất cả, kể cả phân hệ làm thêm sau này.</param>
public sealed record ModulesInput(string[]? Modules);

/// <summary>Phân hệ sử dụng của đơn vị (262): xem, bật / tắt. Chặn ở CompanyScope, ReportGate; ẩn màn theo danh sách trả ở /data-scope/me.</summary>
public static class ModuleEndpoints
{
    public static Task<string[]?> OfAsync(IDbConnection conn, int companyId, IDbTransaction? tx = null)
        => conn.ExecuteScalarAsync<string[]?>("select modules from companies where id = @companyId", new { companyId }, tx);

    /// <summary>Chặn ở lớp nghiệp vụ, cho đường ghi không đi qua API của chính phân hệ đó (agent, hoạch định, HRM đẩy sang).</summary>
    public static async Task EnsureOnAsync(IDbConnection conn, int companyId, string code, IDbTransaction? tx = null)
    {
        if (!AppModules.IsOn(await OfAsync(conn, companyId, tx), code)) throw new ErpException(AppModules.OffMessage(AppModules.Get(code)), 403);
    }

    private static Task<bool> HasDataAsync(IDbConnection conn, int companyId, AppModule m, IDbTransaction? tx = null)
        => m.DataSql is null ? Task.FromResult(false) : conn.ExecuteScalarAsync<bool>($"select {m.DataSql}", new { companyId }, tx);

    public static void Map(RouteGroupBuilder api)
    {
        var g = api.MapGroup("/system/modules").RequireAuthorization().CompanyScope().RequirePerm(Perm.SysAdmin);

        g.MapGet("", async (HttpContext ctx, Db db) =>
        {
            var companyId = ctx.CompanyId();
            await using var conn = await db.OpenAsync();
            var on = await OfAsync(conn, companyId);
            var list = new List<object>();
            foreach (var m in AppModules.All)
                list.Add(new { code = m.Code, name = m.Name, hint = m.Hint, requires = m.Requires, enabled = AppModules.IsOn(on, m.Code), has_data = await HasDataAsync(conn, companyId, m), data = m.Data });
            return Results.Ok(new { all = on is null, modules = list, packages = AppModules.Packages.Select(p => new { code = p.Code, name = p.Name, modules = p.Modules }) });
        });

        g.MapPut("", async (HttpContext ctx, Db db, AgentService agents, ModulesInput i) =>
        {
            var companyId = ctx.CompanyId();
            var next = AppModules.Normalize(i.Modules);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("select 1 from companies where id = @companyId for update", new { companyId }, tx);
            var old = await OfAsync(conn, companyId, tx);
            var off = AppModules.All.Where(m => AppModules.IsOn(old, m.Code) && !AppModules.IsOn(next, m.Code)).ToList();
            // Đã có số liệu mà ẩn đi thì kế toán thấy số trong sổ nhưng không mở được nơi sinh ra nó.
            foreach (var m in off)
                if (await HasDataAsync(conn, companyId, m, tx)) throw new ErpException($"Không tắt được {m.Name}: đơn vị đã có {m.Data}.", 409);
            await conn.ExecuteAsync("update companies set modules = @next where id = @companyId", new { next, companyId }, tx);
            if (off.Any(m => m.Code == AppModules.Ai))
                await conn.ExecuteAsync("""
                    update agent_settings set enabled = false, updated_by = @userId, updated_at = now() where company_id = @companyId and enabled;
                    update ai_schedules set active = false where company_id = @companyId and active;
                    """, new { companyId, userId = ctx.UserId() }, tx);
            var added = AppModules.All.Where(m => !AppModules.IsOn(old, m.Code) && AppModules.IsOn(next, m.Code)).ToList();
            await Audit.WriteAsync(conn, tx, companyId, ctx.UserId(), "update", "company_modules", companyId,
                $"{(next is null ? "Dùng tất cả phân hệ" : $"Dùng {next.Length} / {AppModules.All.Length} phân hệ")}{(added.Count > 0 ? $"; bật: {string.Join(", ", added.Select(m => m.Name))}" : "")}{(off.Count > 0 ? $"; tắt: {string.Join(", ", off.Select(m => m.Name))}" : "")}");
            await tx.CommitAsync();
            if (off.Any(m => m.Code == AppModules.Ai)) agents.Stop(companyId, null);
            return Results.Ok();
        });
    }
}

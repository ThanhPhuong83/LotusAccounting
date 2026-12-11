using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record SupportInput(string? Hotline, string? HotlineNote, string? GuideUrl, string? GuideLabel, string? SupportEmail = null);

/// <summary>
/// Thông tin hỗ trợ dùng chung (136): GET không cần đăng nhập (trang đăng nhập hiện hotline cho người không vào được); PUT chỉ quản trị hệ thống.
/// </summary>
public static class SupportEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/support", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var r = await conn.QuerySingleOrDefaultAsync<(string? Hotline, string? Note, string? Url, string? Label, string? Email)>(
                "select hotline, hotline_note, guide_url, guide_label, support_email from support_settings where id = 1");
            return Results.Ok(new
            {
                hotline = r.Hotline, hotline_dial = r.Hotline is null ? null : SupportInfo.Dial(r.Hotline), hotline_note = r.Note,
                guide_url = r.Url, guide_label = r.Label ?? (r.Url is null ? null : "Hướng dẫn sử dụng"), support_email = r.Email,
            });
        });

        api.MapPut("/support", async (HttpContext ctx, Db db, SupportInput i) =>
        {
            if (!ctx.User.IsAdmin()) throw new ErpException("Chỉ quản trị hệ thống sửa được thông tin hỗ trợ (dùng chung mọi đơn vị).", 403);
            static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > max ? s.Trim()[..max] : s.Trim();
            if (SupportInfo.Error(i.Hotline, i.GuideUrl, i.SupportEmail) is string err) throw new ErpException(err);
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into support_settings(id, hotline, hotline_note, guide_url, guide_label, support_email, updated_by, updated_at)
                values (1, @hotline, @note, @url, @label, @email, @userId, now())
                on conflict (id) do update set hotline = excluded.hotline, hotline_note = excluded.hotline_note, guide_url = excluded.guide_url,
                    guide_label = excluded.guide_label, support_email = excluded.support_email, updated_by = excluded.updated_by, updated_at = now()
                """, new { hotline = Clean(i.Hotline, 30), note = Clean(i.HotlineNote, 100), url = Clean(i.GuideUrl, 500), label = Clean(i.GuideLabel, 100),
                    email = Clean(i.SupportEmail, 150)?.ToLowerInvariant(), userId = ctx.UserId() });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "support_settings", 1, i.Hotline);
            return Results.Ok();
        }).RequireAuthorization();
    }
}

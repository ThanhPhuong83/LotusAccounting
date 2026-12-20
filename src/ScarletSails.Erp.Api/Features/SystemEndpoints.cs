using System.Collections.Concurrent;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

public sealed record LoginInput(string Username, string Password, string? DeviceToken = null);
public sealed record ChangePasswordInput(string CurrentPassword, string NewPassword);
public sealed record MyPreferencesInput(bool TodoDigest);
/// <param name="Package">Gói phân hệ khi tạo đơn vị (AppModules.Packages); trống = dùng tất cả. Sửa đơn vị thì bỏ qua: đổi ở Phân hệ sử dụng.</param>
public sealed record CompanyInput(string Code, string Name, string? TaxCode, string? Address, string? Phone, string? Email,
    string? Director, string? ChiefAccountant, string? Cashier, DateTime StartDate, bool IsActive = true, bool CostByWarehouse = false, string? Package = null);
/// <summary>MustChangePassword (184): null = theo chính sách (pw_force_change) khi có đặt mật khẩu; không đặt mật khẩu thì null = giữ nguyên.</summary>
public sealed record UserInput(string Username, string FullName, string? Email, string? Password, int? RoleId,
    bool IsAdmin, bool IsActive, int[]? CompanyIds, bool? MustChangePassword = null);
public sealed record RoleInput(string Code, string Name, string[] Permissions);
/// <summary>Khoá / mở khoá sổ. Reason: lý do khoá vượt khi danh mục khoá sổ còn việc bắt buộc chưa xong (chỉ quản trị hệ thống).</summary>
public sealed record PeriodInput(bool Locked, string? Reason = null);
public sealed record SavedFilterInput(string ScreenKey, string Name, string Payload);

public static class SystemEndpoints
{
    // Chặn dò tên đăng nhập không tồn tại: N lần sai (chính sách) trong 10 phút / (tên đăng nhập + IP) → chặn 10 phút. Tài khoản có thật khoá theo users.locked_* (181).
    private static readonly ConcurrentDictionary<string, (int count, DateTime first)> Failures = new();

    public static readonly Dictionary<string, string> PermissionLabels = new()
    {
        [Perm.SysAdmin] = "Quản trị hệ thống (người dùng, vai trò, đơn vị)",
        [Perm.CatView] = "Xem danh mục",
        [Perm.CatEdit] = "Thêm/sửa/xoá danh mục, số dư đầu kỳ",
        [Perm.VoucherView] = "Xem chứng từ",
        [Perm.VoucherEdit] = "Lập/sửa/xoá chứng từ",
        [Perm.VoucherPost] = "Ghi sổ / bỏ ghi sổ chứng từ",
        [Perm.ReportView] = "Xem sổ sách, báo cáo",
        [Perm.ReportDesign] = "Thiết kế báo cáo tự định nghĩa trên nguồn số liệu có sẵn (nhóm, lọc, cột, cột tự tính) — số liệu vẫn theo quyền báo cáo nguồn",
        [Perm.PeriodLock] = "Khoá / mở khoá sổ kỳ kế toán",
        [Perm.BudgetEdit] = "Lập/sửa ngân sách, thông tin dự án",
        [Perm.CrmView] = "Xem cơ hội bán hàng, lịch chăm sóc khách (CRM)",
        [Perm.CrmEdit] = "Thêm/sửa cơ hội bán hàng, hoạt động CRM",
        [Perm.CrmAll] = "Xem / sửa mọi dữ liệu CRM của đơn vị (không có: chỉ của mình và thành viên nhóm mình làm trưởng nhóm); quản lý nhóm bán hàng, chuyển giao khách",
        [Perm.EInvoiceIssue] = "Lập, phát hành, huỷ hoá đơn điện tử",
        [Perm.AiUse] = "Dùng trợ lý AI hỏi đáp số liệu (gửi câu hỏi và số liệu tra được tới nhà cung cấp AI)",
        [Perm.AiInsights] = "Dùng AI viết nhận xét tình hình tài chính (gửi số liệu tổng hợp tới nhà cung cấp AI)",
        [Perm.AiAdmin] = "Quản trị AI (nhà cung cấp, khoá, hạn mức, nhật ký sử dụng, quyền AI theo vai trò)",
        [Perm.AiAgent] = "Cho trợ lý AI đề xuất lập chứng từ nháp — người dùng duyệt từng đề xuất (cần cả quyền lập chứng từ; đơn vị phải bật ở Quản trị AI)",
        [Perm.CreditOverride] = "Duyệt bán vượt hạn mức nợ / khi khách còn nợ quá hạn",
        [Perm.CashApprove] = "Duyệt / từ chối đề nghị thu, chi tiền",
        [Perm.PaymentRelease] = "Gỡ chặn thanh toán hoá đơn mua lệch đơn mua (giá / số lượng vượt dung sai)",
        [Perm.RebateEdit] = "Lập / sửa thoả thuận chiết khấu thương mại theo doanh số",
        [Perm.RebateApprove] = "Duyệt thoả thuận chiết khấu thương mại, quyết toán / huỷ quyết toán chiết khấu",
        [Perm.BomApprove] = "Duyệt định mức nguyên vật liệu, đổi bộ mặc định khi đơn vị bật duyệt định mức",
        [Perm.PlanApprove] = "Duyệt, ngừng dùng kế hoạch sản xuất khi đơn vị bật duyệt kế hoạch sản xuất",
        [Perm.QcEdit] = "Kế hoạch kiểm, ghi kết quả kiểm tra chất lượng hàng nhập",
        [Perm.QcApprove] = "Kết luận kiểm tra chất lượng (giải phóng hàng), xử lý hàng không đạt (trả NCC, giảm giá, xuất huỷ, chuyển kho hàng lỗi)",
        [Perm.RecallEdit] = "Lập / cập nhật hồ sơ thu hồi sản phẩm (phạm vi lô, chặn lô, tiến độ liên hệ, thu hồi từng khách hàng)",
        [Perm.RecallApprove] = "Đóng / mở lại / xoá hồ sơ thu hồi sản phẩm (giải phóng lô)",
        [Perm.MaintenanceEdit] = "Lập / sửa kế hoạch bảo trì, chỉ số sử dụng, lệnh bảo trì thiết bị (chi phí, dừng máy), huỷ lệnh",
        [Perm.MaintenanceApprove] = "Hoàn thành / huỷ hoàn thành lệnh bảo trì (kết chuyển chi phí, chi phí trả trước, tăng nguyên giá do nâng cấp)",
        [Perm.SubcontractEdit] = "Lập / sửa lệnh gia công ngoài, giao / nhận lại NVL, nhận thành phẩm gia công (tiêu hao NVL, phí gia công, chi phí khác)",
        [Perm.SubcontractApprove] = "Quyết toán / huỷ quyết toán lệnh gia công (NVL còn lại: nhận lại kho, bắt bồi thường, tính vào giá thành)",
        [Perm.CloseManage] = "Quản lý danh mục việc khoá sổ: mẫu việc, sinh danh mục kỳ, phân công / hạn / phụ thuộc, đánh dấu không áp dụng",
        [Perm.BudgetOverride] = "Lưu đề nghị mua / đơn mua / đề nghị chi vượt ngân sách khi đơn vị chọn chặn (ghi lý do, nhật ký)",
        [Perm.PromoOverride] = "Lưu đơn bán, hoá đơn bán vượt ngân sách chương trình khuyến mại (ghi nhật ký)",
        [Perm.DmsField] = "Bán hàng hiện trường trên điện thoại (/#/ban): ghé điểm bán trong tuyến của mình, chụp ảnh, kiểm hàng trên kệ, đặt hàng (giá, khuyến mại theo bảng), thu tiền (phiếu thu nháp), đề xuất điểm bán mới",
        [Perm.DmsView] = "Xem điểm bán, tuyến, lần ghé, đơn và tiền thu hiện trường; duyệt điểm bán mới / đổi toạ độ ở khu vực mình phụ trách (không có quyền thiết lập: chỉ khu vực mình phụ trách)",
        [Perm.DmsManage] = "Thiết lập bán hàng hiện trường: tuỳ chọn, khu vực, loại điểm bán, tuyến và lịch ghé, lý do không đặt hàng, thông tin điểm bán; xem và duyệt mọi khu vực",
        [Perm.DmsNpp] = "Người của nhà phân phối: chỉ thấy dữ liệu nhà phân phối mình (gán ở màn Nhà phân phối) — đơn của điểm bán (xác nhận, giao, số hoá đơn), nhận hàng, tồn và kiểm kê, gợi ý đặt hàng",
        [Perm.DmsDeliver] = "Giao hàng trên điện thoại (/#/ban): chỉ thấy phiếu giao, hoá đơn văn phòng giao cho mình; xác nhận số khách nhận, lý do giao thiếu, người nhận, ảnh",
    };

    public static void Map(RouteGroupBuilder api)
    {
        // ---------------- Đăng nhập ----------------
        api.MapPost("/auth/login", async (HttpContext ctx, Db db, TokenService tokens, SessionGuard guard, LoginInput input) =>
        {
            var username = input.Username?.Trim().ToLowerInvariant() ?? "";
            var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
            var ua = ctx.Request.Headers.UserAgent.ToString() is { Length: > 0 } a ? a[..Math.Min(a.Length, 400)] : null;
            var key = $"{username}|{ip}";
            await using var conn = await db.OpenAsync();
            var policy = await guard.PolicyAsync(conn);
            await LoginSecurityEndpoints.PurgeAsync(conn, policy);
            // Tên đăng nhập không tồn tại không có tài khoản để khoá — chặn theo (tên + IP) trong bộ nhớ, cùng ngưỡng của chính sách, 10 phút.
            if (Failures.TryGetValue(key, out var f) && f.count >= policy.MaxFailed && DateTime.UtcNow - f.first < TimeSpan.FromMinutes(10))
                throw new ErpException("Đăng nhập sai quá nhiều lần. Vui lòng thử lại sau 10 phút.", 429);

            async Task Fail(string reason, int? userId)
            {
                await conn.ExecuteAsync("insert into login_failures(username, user_id, reason, ip, user_agent) values (@u, @userId, @reason, @ip, @ua)",
                    new { u = username.Length > 100 ? username[..100] : username, userId, reason, ip, ua });
                await Audit.WriteAsync(conn, null, null, userId, reason is "disabled" or "ldap_disabled" or "ldap_unlinked" ? "login_blocked" : "login_failed",
                    "auth", null, $"{username} — {ip} — {reason}");
            }
            void CountUnknown() => Failures.AddOrUpdate(key, _ => (1, DateTime.UtcNow),
                (_, old) => DateTime.UtcNow - old.first > TimeSpan.FromMinutes(10) ? (1, DateTime.UtcNow) : (old.count + 1, old.first));

            // LDAP / Active Directory (189): người có trên thư mục đăng nhập bằng mật khẩu công ty; không có → mật khẩu ERP như dưới.
            var ldapSvc = ctx.RequestServices.GetRequiredService<LdapService>();
            var lr = await ldapSvc.TryLoginAsync(conn, username, input.Password, async id =>
            {
                // Kiểm khoá ERP trước khi gửi mật khẩu lên máy chủ thư mục.
                var lu = await conn.QuerySingleAsync<LoginUser>(LoginUser.Select + " where u.id = @id", new { id });
                if (LoginRules.IsLocked(lu.LockedAt, lu.LockedUntil, DateTime.UtcNow))
                {
                    await Fail("locked", id);
                    throw new ErpException(LoginRules.LockedMessage(lu.LockedUntil?.ToLocalTime()), 423);
                }
            });
            switch (lr.Outcome)
            {
                case LdapOutcome.Unreachable:
                    // Lối thoát khẩn cấp: máy chủ thư mục sập thì tài khoản quản trị vẫn đăng nhập bằng mật khẩu ERP (để sửa cấu hình / bật dự phòng).
                    if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from users where lower(username) = @username and is_admin and is_active)", new { username }))
                    {
                        await Fail("ldap_down", null);
                        throw new ErpException(lr.Message!, 503);
                    }
                    break;
                case LdapOutcome.NotLinked:
                    await Fail("ldap_unlinked", null);
                    throw new ErpException(lr.Message!, 403);
                case LdapOutcome.Disabled:
                    await Fail("ldap_disabled", lr.UserId);
                    throw new ErpException(lr.Message!, 403);
                case LdapOutcome.InvalidPassword:
                    if (lr.UserId is int bad)
                    {
                        var lu = await conn.QuerySingleAsync<LoginUser>(LoginUser.Select + " where u.id = @bad", new { bad });
                        var (cnt, lAt, lUntil, isLocked) = LoginRules.AfterFailure(lu.LockedAt is null ? lu.FailedCount : 0, policy, DateTime.UtcNow);
                        await conn.ExecuteAsync("update users set failed_count = @cnt, locked_at = @lAt, locked_until = @lUntil where id = @bad",
                            new { cnt, lAt, lUntil, bad });
                        await Fail("password", bad);
                        if (isLocked)
                        {
                            await Audit.WriteAsync(conn, null, null, bad, "account_locked", "user", bad, $"sai {cnt} lần liên tiếp (mật khẩu LDAP)");
                            throw new ErpException(LoginRules.LockedMessage(lUntil?.ToLocalTime()), 423);
                        }
                    }
                    else
                    {
                        await Fail("password", null);
                        CountUnknown();
                    }
                    throw new ErpException("Tên đăng nhập hoặc mật khẩu không đúng.", 401);
                case LdapOutcome.Ok:
                {
                    var lu = await conn.QuerySingleAsync<LoginUser>(LoginUser.Select + " where u.id = @id", new { id = lr.UserId });
                    if (!lu.IsActive)
                    {
                        await Fail("disabled", lu.Id);
                        throw new ErpException("Tài khoản đã bị khoá.", 403);
                    }
                    await SsoOnlyCheckAsync(ctx, conn, lu);
                    await IpCheckAsync(ctx, conn, lu, async () => await Fail("ip", lu.Id));
                    Failures.TryRemove(key, out _);
                    var mp = await guard.MfaPolicyAsync(conn);
                    var ms = await MfaService.StateAsync(conn, lu.Id);
                    if (MfaRules.Required(mp, ms.Enrolled, lu.IsAdmin, lu.RoleId))
                    {
                        if (await MfaService.TrustedDeviceAsync(conn, lu.Id, input.DeviceToken, mp))
                            return await IssueSessionAsync(ctx, conn, tokens, guard, policy, lu, "ldap-trusted-device", 0, null);
                        await conn.ExecuteAsync("update users set failed_count = 0, locked_at = null, locked_until = null where id = @Id", new { lu.Id });
                        var ch = await MfaService.StartChallengeAsync(conn, lu, mp, ms, ip, ua, "ldap");
                        await Audit.WriteAsync(conn, null, null, lu.Id, "login_mfa_challenge", "auth", null, $"{username} — {ip} — ldap");
                        return Results.Ok(new { mfa = ch });
                    }
                    return await IssueSessionAsync(ctx, conn, tokens, guard, policy, lu, "ldap", 0, null);
                }
            }

            var user = await conn.QuerySingleOrDefaultAsync<LoginUser>(LoginUser.Select + " where lower(u.username) = @username", new { username });
            var now = DateTime.UtcNow;
            if (user is null)
            {
                PasswordHasher.VerifyDecoy(input.Password ?? "");
                await Fail("unknown", null);
                CountUnknown();
                throw new ErpException("Tên đăng nhập hoặc mật khẩu không đúng.", 401);
            }
            // Khoá do đăng nhập sai (181): kiểm trước mật khẩu — đang khoá thì mật khẩu đúng cũng không vào được.
            if (LoginRules.IsLocked(user.LockedAt, user.LockedUntil, now))
            {
                await Fail("locked", user.Id);
                throw new ErpException(LoginRules.LockedMessage(user.LockedUntil?.ToLocalTime()), 423);
            }
            var failedBefore = user.LockedAt is null ? user.FailedCount : 0;   // khoá đã hết hạn: đếm lại từ đầu
            if (!PasswordHasher.Verify(input.Password ?? "", user.PasswordHash))
            {
                var (count, lockedAt, lockedUntil, locked) = LoginRules.AfterFailure(failedBefore, policy, now);
                await conn.ExecuteAsync("update users set failed_count = @count, locked_at = @lockedAt, locked_until = @lockedUntil where id = @Id",
                    new { count, lockedAt, lockedUntil, user.Id });
                await Fail("password", user.Id);
                if (locked)
                {
                    await Audit.WriteAsync(conn, null, null, user.Id, "account_locked", "user", user.Id, $"sai {count} lần liên tiếp");
                    throw new ErpException(LoginRules.LockedMessage(lockedUntil?.ToLocalTime()), 423);
                }
                throw new ErpException("Tên đăng nhập hoặc mật khẩu không đúng.", 401);
            }
            if (!user.IsActive)
            {
                await Fail("disabled", user.Id);
                throw new ErpException("Tài khoản đã bị khoá.", 403);
            }
            // SSO bắt buộc (214): mật khẩu đúng nhưng tài khoản phải đăng nhập SSO — báo trước khi hỏi lớp 2.
            await SsoOnlyCheckAsync(ctx, conn, user);
            // Giới hạn IP (188): mật khẩu đúng nhưng ngoài dải được phép — không tính là sai mật khẩu, không cấp phiên.
            await IpCheckAsync(ctx, conn, user, async () => await Fail("ip", user.Id));
            Failures.TryRemove(key, out _);
            // Chính sách mật khẩu (184): ghi mật khẩu hiện tại có đạt chính sách không — chỉ để nhắc, không chặn đăng nhập.
            var pwPolicy = await guard.PasswordPolicyAsync(conn);
            await conn.ExecuteAsync("update users set password_policy_ok = @ok where id = @Id",
                new { ok = PasswordRules.Check(input.Password, pwPolicy).Count == 0, user.Id });

            // Xác thực 2 lớp (182): mật khẩu đúng nhưng phải qua lớp 2 → trả thử thách, chưa cấp phiên. Thiết bị tin cậy còn hạn thì bỏ qua.
            var mfaPolicy = await guard.MfaPolicyAsync(conn);
            var mfaState = await MfaService.StateAsync(conn, user.Id);
            if (MfaRules.Required(mfaPolicy, mfaState.Enrolled, user.IsAdmin, user.RoleId))
            {
                if (await MfaService.TrustedDeviceAsync(conn, user.Id, input.DeviceToken, mfaPolicy))
                    return await IssueSessionAsync(ctx, conn, tokens, guard, policy, user, "trusted-device", 0, null);
                // Mật khẩu đúng: xoá đếm sai của mật khẩu; mã lớp 2 sai đếm tiếp từ đây (cùng ngưỡng khoá).
                await conn.ExecuteAsync("update users set failed_count = 0, locked_at = null, locked_until = null where id = @Id", new { user.Id });
                var challenge = await MfaService.StartChallengeAsync(conn, user, mfaPolicy, mfaState, ip, ua);
                await Audit.WriteAsync(conn, null, null, user.Id, "login_mfa_challenge", "auth", null, $"{username} — {ip}");
                return Results.Ok(new { mfa = challenge });
            }
            return await IssueSessionAsync(ctx, conn, tokens, guard, policy, user, "password", 0, null);
        });

        // SSO OpenID Connect (190): danh sách nút, bắt đầu, trang quay về, đổi mã lấy phiên.
        SsoEndpoints.MapPublic(api);

        var auth = api.MapGroup("").RequireAuthorization();

        auth.MapGet("/auth/me", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var id = ctx.UserId();
            var admin = ctx.User.IsAdmin();
            return Results.Ok(new
            {
                user = new
                {
                    id, username = ctx.User.FindFirst("name")?.Value, full_name = ctx.User.FindFirst("full_name")?.Value,
                    is_admin = admin, permissions = ctx.User.FindAll("perm").Select(c => c.Value),
                },
                companies = await MyCompanies(conn, id, admin),
            });
        });

        // Tuỳ chọn cá nhân: nhận email việc cần làm mỗi sáng.
        auth.MapGet("/auth/me/preferences", async (HttpContext ctx, Db db) =>
        {
            await using var conn = await db.OpenAsync();
            var u = await conn.QuerySingleAsync<(bool TodoDigest, string? Email)>("select todo_digest, email from users where id = @id", new { id = ctx.UserId() });
            return Results.Ok(new { todo_digest = u.TodoDigest, email = u.Email });
        });

        auth.MapPut("/auth/me/preferences", async (HttpContext ctx, Db db, MyPreferencesInput input) =>
        {
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("update users set todo_digest = @t where id = @id", new { t = input.TodoDigest, id = ctx.UserId() });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "user-preferences", ctx.UserId(), input.TodoDigest ? "todo_digest on" : "todo_digest off");
            return Results.Ok();
        });

        auth.MapPost("/auth/change-password", async (HttpContext ctx, Db db, SessionGuard guard, ChangePasswordInput input) =>
        {
            await using var conn = await db.OpenAsync();
            var hash = await conn.ExecuteScalarAsync<string>("select password_hash from users where id = @id", new { id = ctx.UserId() });
            if (hash is null || !PasswordHasher.Verify(input.CurrentPassword ?? "", hash))
                throw new ErpException("Mật khẩu hiện tại không đúng.");
            // Chính sách mật khẩu (184). Có hết hạn thì mật khẩu mới phải khác mật khẩu hiện tại (đổi lại như cũ không gia hạn).
            var pwPolicy = await guard.PasswordPolicyAsync(conn);
            await PasswordPolicyEndpoints.EnsureNewAsync(conn, null, pwPolicy, ctx.UserId(), input.NewPassword, mustDiffer: pwPolicy.ExpireDays > 0);
            await PasswordPolicyEndpoints.SetAsync(conn, null, ctx.UserId(), input.NewPassword, mustChange: false);
            // Đổi mật khẩu: kết thúc các phiên khác của tài khoản, giữ phiên đang dùng.
            await guard.RevokeUserAsync(conn, null, ctx.UserId(), "password-change", ctx.UserId(), ctx.Sid());
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "change_password", "user", ctx.UserId());
            return Results.Ok();
        });

        // ---------------- Đơn vị ----------------
        var admin = api.MapGroup("").RequireAuthorization().RequirePerm(Perm.SysAdmin);

        admin.MapGet("/companies", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select id, code, name, tax_code, address, phone, email, director, chief_accountant, cashier,
                       base_currency, start_date, is_active, cost_by_warehouse from companies order by code
                """));
        });

        admin.MapPost("/companies", async (HttpContext ctx, Db db, CompanyInput input) =>
        {
            ValidateCompany(input);
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var id = await CreateCompanyAsync(conn, tx, input);
            await Audit.WriteAsync(conn, tx, id, ctx.UserId(), "create", "company", id, input.Code);
            await tx.CommitAsync();
            return Results.Ok(new { id });
        });

        admin.MapPut("/companies/{id:int}", async (HttpContext ctx, Db db, int id, CompanyInput input) =>
        {
            ValidateCompany(input);
            await using var conn = await db.OpenAsync();
            var oldStart = await conn.ExecuteScalarAsync<DateTime?>("select start_date::timestamp from companies where id = @id", new { id })
                ?? throw new ErpException("Không tìm thấy đơn vị.", 404);
            if (oldStart.Date != input.StartDate.Date && await conn.ExecuteScalarAsync<bool>(
                    "select exists(select 1 from vouchers where company_id = @id)", new { id }))
                throw new ErpException("Đơn vị đã có chứng từ, không thể đổi ngày bắt đầu sử dụng.");
            await conn.ExecuteAsync("""
                update companies set code = @Code, name = @Name, tax_code = @TaxCode, address = @Address, phone = @Phone,
                    email = @Email, director = @Director, chief_accountant = @ChiefAccountant, cashier = @Cashier,
                    start_date = @StartDate::date, is_active = @IsActive, cost_by_warehouse = @CostByWarehouse
                where id = @id
                """, new { id, input.Code, input.Name, input.TaxCode, input.Address, input.Phone, input.Email,
                    input.Director, input.ChiefAccountant, input.Cashier, StartDate = input.StartDate.Date, input.IsActive, input.CostByWarehouse });
            await Audit.WriteAsync(conn, null, id, ctx.UserId(), "update", "company", id, input.CostByWarehouse ? "giá xuất theo kho" : null);
            return Results.Ok(new { id });
        });

        // ---------------- Người dùng ----------------
        admin.MapGet("/users", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select u.id, u.username, u.full_name, u.email, u.is_admin, u.is_active, u.role_id, r.name as role_name,
                       u.last_login_at, u.created_at, u.must_change_password, u.password_changed_at,
                       (u.locked_at is not null and (u.locked_until is null or u.locked_until > now())) as locked, u.locked_until,
                       exists(select 1 from login_sessions s where s.user_id = u.id and s.logout_at is null and s.revoked_at is null
                              and s.expires_at > now() and s.last_seen_at > now() - interval '3 minutes') as online,
                       coalesce(array(select uc.company_id from user_companies uc where uc.user_id = u.id), '{}') as company_ids,
                       (select string_agg(c.code, ', ' order by c.code) from user_companies uc join companies c on c.id = uc.company_id
                        where uc.user_id = u.id) as company_codes
                from users u left join roles r on r.id = u.role_id order by u.username
                """));
        });

        admin.MapPost("/users", async (HttpContext ctx, Db db, SessionGuard guard, UserInput input) =>
        {
            await using var conn = await db.OpenAsync();
            var pwPolicy = await guard.PasswordPolicyAsync(conn);
            ValidateUser(input, creating: true, pwPolicy);
            await using var tx = await conn.BeginTransactionAsync();
            // Mật khẩu do quản trị đặt: mặc định (chính sách) bắt đổi ở lần đăng nhập đầu (184).
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into users(username, full_name, email, password_hash, is_admin, is_active, role_id, must_change_password, password_policy_ok)
                values (@username, @FullName, @Email, @hash, @IsAdmin, @IsActive, @RoleId, @must, true) returning id
                """, new { username = input.Username.Trim().ToLowerInvariant(), input.FullName, input.Email,
                    hash = PasswordHasher.Hash(input.Password!), input.IsAdmin, input.IsActive, input.RoleId,
                    must = input.MustChangePassword ?? pwPolicy.ForceChange }, tx);
            await SetUserCompanies(conn, tx, id, input.CompanyIds);
            await Audit.WriteAsync(conn, tx, null, ctx.UserId(), "create", "user", id, input.Username);
            await tx.CommitAsync();
            return Results.Ok(new { id, sod_conflicts = await SodAfterSaveAsync(conn, ctx.UserId(), id, input) });
        });

        admin.MapPut("/users/{id:int}", async (HttpContext ctx, Db db, SessionGuard guard, int id, UserInput input) =>
        {
            var pwPolicy = await guard.PasswordPolicyAsync();
            ValidateUser(input, creating: false, pwPolicy);
            if (id == ctx.UserId() && (!input.IsActive || !input.IsAdmin) && ctx.User.IsAdmin())
                throw new ErpException("Không thể tự khoá hoặc bỏ quyền quản trị của chính mình.");
            await using var conn = await db.OpenAsync();
            await using var tx = await conn.BeginTransactionAsync();
            var wasActive = await conn.ExecuteScalarAsync<bool?>("select is_active from users where id = @id for update", new { id }, tx)
                ?? throw new ErpException("Không tìm thấy người dùng.", 404);
            await conn.ExecuteAsync("""
                update users set username = @username, full_name = @FullName, email = @Email, is_admin = @IsAdmin,
                    is_active = @IsActive, role_id = @RoleId where id = @id
                """, new { id, username = input.Username.Trim().ToLowerInvariant(), input.FullName, input.Email,
                    input.IsAdmin, input.IsActive, input.RoleId }, tx);
            // Khoá tài khoản → kết thúc mọi phiên; quản trị đặt lại mật khẩu → kết thúc mọi phiên + mở khoá đăng nhập sai (181).
            if (wasActive && !input.IsActive) await guard.RevokeUserAsync(conn, tx, id, "disabled", ctx.UserId());
            if (!string.IsNullOrEmpty(input.Password))
            {
                // Chính sách mật khẩu (184): quản trị đặt → mặc định bắt đổi ở lần đăng nhập tới (tự đặt cho chính mình thì không).
                await PasswordPolicyEndpoints.SetAsync(conn, tx, id, input.Password,
                    input.MustChangePassword ?? (id != ctx.UserId() && pwPolicy.ForceChange));
                await conn.ExecuteAsync("update users set failed_count = 0, locked_at = null, locked_until = null where id = @id", new { id }, tx);
                if (input.IsActive) await guard.RevokeUserAsync(conn, tx, id, "password-reset", ctx.UserId(), id == ctx.UserId() ? ctx.Sid() : null);
                // Đặt lại mật khẩu (thường do lộ mật khẩu): thiết bị tin cậy phải qua lại lớp 2 (182).
                await conn.ExecuteAsync("update mfa_trusted_devices set revoked_at = now() where user_id = @id and revoked_at is null", new { id }, tx);
            }
            else if (input.MustChangePassword is { } mc)
                await conn.ExecuteAsync("update users set must_change_password = @mc where id = @id", new { mc, id }, tx);
            if (!await conn.ExecuteScalarAsync<bool>("select exists(select 1 from users where is_admin and is_active)", transaction: tx))
                throw new ErpException("Hệ thống phải còn ít nhất một quản trị đang hoạt động.");
            await SetUserCompanies(conn, tx, id, input.CompanyIds);
            await Audit.WriteAsync(conn, tx, null, ctx.UserId(), "update", "user", id);
            await tx.CommitAsync();
            guard.InvalidateAll();
            return Results.Ok(new { id, sod_conflicts = await SodAfterSaveAsync(conn, ctx.UserId(), id, input) });
        });

        // ---------------- Vai trò ----------------
        admin.MapGet("/permissions", () => Results.Ok(PermissionLabels.Select(p => new { code = p.Key, name = p.Value })));

        admin.MapGet("/roles", async (Db db) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select r.id, r.code, r.name, r.permissions, r.is_system,
                       (select count(*) from users u where u.role_id = r.id) as user_count
                from roles r order by r.code
                """));
        });

        admin.MapPost("/roles", async (HttpContext ctx, Db db, RoleInput input) =>
        {
            var perms = ValidateRole(input);
            await using var conn = await db.OpenAsync();
            var id = await conn.ExecuteScalarAsync<int>(
                "insert into roles(code, name, permissions) values (@code, @Name, @perms) returning id",
                new { code = input.Code.Trim().ToUpperInvariant(), input.Name, perms });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "create", "role", id, input.Code);
            return Results.Ok(new { id, sod_conflicts = await AccessControlEndpoints.PreviewAsync(conn, false, perms, null) });
        });

        admin.MapPut("/roles/{id:int}", async (HttpContext ctx, Db db, SessionGuard guard, int id, RoleInput input) =>
        {
            var perms = ValidateRole(input);
            await using var conn = await db.OpenAsync();
            var n = await conn.ExecuteAsync("update roles set name = @Name, permissions = @perms where id = @id",
                new { id, input.Name, perms });
            if (n == 0) throw new ErpException("Không tìm thấy vai trò.", 404);
            guard.InvalidateAll();
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "update", "role", id, string.Join(",", perms));
            return Results.Ok(new { id, sod_conflicts = await AccessControlEndpoints.PreviewAsync(conn, false, perms, null) });
        });

        admin.MapDelete("/roles/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            var role = await conn.QuerySingleOrDefaultAsync<(bool IsSystem, long Users)>(
                "select is_system, (select count(*) from users where role_id = @id) from roles where id = @id", new { id });
            if (role.IsSystem) throw new ErpException("Không xoá được vai trò mặc định của hệ thống.");
            if (role.Users > 0) throw new ErpException("Vai trò đang được gán cho người dùng.");
            await conn.ExecuteAsync("delete from roles where id = @id", new { id });
            await Audit.WriteAsync(conn, null, null, ctx.UserId(), "delete", "role", id);
            return Results.Ok();
        });

        // ---------------- Kỳ kế toán (theo đơn vị) ----------------
        var scoped = api.MapGroup("").RequireAuthorization().CompanyScope();

        scoped.MapGet("/periods", async (HttpContext ctx, Db db, int year) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select m as month, coalesce(f.is_locked, false) as is_locked, f.locked_at, u.full_name as locked_by_name,
                       (select count(*) from vouchers v where v.company_id = @companyId
                          and extract(year from v.posting_date) = @year and extract(month from v.posting_date) = m) as voucher_count
                from generate_series(1, 12) m
                left join fiscal_periods f on f.company_id = @companyId and f.year = @year and f.month = m
                left join users u on u.id = f.locked_by
                order by m
                """, new { companyId = ctx.CompanyId(), year }));
        }).RequirePerm(Perm.VoucherView).ScopeAware();

        scoped.MapPut("/periods/{year:int}/{month:int}", async (HttpContext ctx, Db db, PeriodEndService pe, int year, int month, PeriodInput input) =>
        {
            if (month is < 1 or > 12 || year is < 2000 or > 2100) throw new ErpException("Tháng / năm không hợp lệ.");
            var companyId = ctx.CompanyId();
            // Khoá sổ: ghi kèm kết quả kiểm tra trước khoá vào nhật ký (khoá khi còn mục chưa đạt thì người xem lại biết).
            string? check = null;
            string? overrideNote = null;
            if (input.Locked)
            {
                // Danh mục việc khoá sổ (163): còn việc bắt buộc chưa hoàn thành → chặn; quản trị hệ thống khoá vượt phải ghi lý do.
                var blockers = await CloseChecklistEndpoints.BlockersAsync(db, pe, companyId, year, month);
                if (blockers.Count > 0)
                {
                    var reason = input.Reason?.Trim();
                    var head = $"Danh mục khoá sổ tháng {month:00}/{year} còn {blockers.Count} việc bắt buộc chưa xong: "
                        + string.Join("; ", blockers.Take(10)) + (blockers.Count > 10 ? "…" : "") + ".";
                    if (!ctx.User.IsAdmin())
                        throw new ErpException(head + " Hoàn thành các việc này (hoặc đánh dấu không áp dụng) trước khi khoá sổ.", 409);
                    if (string.IsNullOrEmpty(reason) || reason.Length < 10)
                        throw new ErpException(head + " Quản trị hệ thống khoá vượt phải ghi lý do (ít nhất 10 ký tự).", 409);
                    if (reason.Length > 1000) throw new ErpException("Lý do khoá vượt tối đa 1000 ký tự.");
                    overrideNote = $"Khoá vượt danh mục khoá sổ ({blockers.Count} việc chưa xong: {string.Join("; ", blockers.Take(20))}). Lý do: {reason}";
                }
                try { check = PeriodCloseCheckEndpoints.Summary((await PeriodCloseCheckEndpoints.RunAsync(db, pe, companyId, year, month)).Items); }
                catch (Exception ex) when (ex is not OperationCanceledException) { check = "Không chạy được kiểm tra trước khoá: " + ex.Message; }
            }
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("""
                insert into fiscal_periods(company_id, year, month, is_locked, locked_by, locked_at)
                values (@companyId, @year, @month, @Locked, @userId, now())
                on conflict (company_id, year, month) do update
                set is_locked = excluded.is_locked, locked_by = excluded.locked_by, locked_at = excluded.locked_at
                """, new { companyId, year, month, input.Locked, userId = ctx.UserId() });
            await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), input.Locked ? "lock" : "unlock", "period", $"{year}-{month:00}", check);
            if (overrideNote is not null)
                await Audit.WriteAsync(conn, null, companyId, ctx.UserId(), "lock-override", "period", $"{year}-{month:00}", overrideNote);
            return Results.Ok();
        }).RequirePerm(Perm.PeriodLock);

        // ---------------- Mẫu điều kiện lọc ----------------
        scoped.MapGet("/saved-filters", async (HttpContext ctx, Db db, string screen) =>
        {
            await using var conn = await db.OpenAsync();
            return Results.Ok(await conn.QueryAsync("""
                select id, name, payload, created_at from saved_filters
                where user_id = @userId and company_id = @companyId and screen_key = @screen order by name
                """, new { userId = ctx.UserId(), companyId = ctx.CompanyId(), screen }));
        }).ScopeAware();

        scoped.MapPost("/saved-filters", async (HttpContext ctx, Db db, SavedFilterInput input) =>
        {
            if (string.IsNullOrWhiteSpace(input.Name)) throw new ErpException("Chưa đặt tên mẫu.");
            if (input.Payload.Length > 20_000) throw new ErpException("Mẫu lọc quá lớn.");
            await using var conn = await db.OpenAsync();
            var id = await conn.ExecuteScalarAsync<int>("""
                insert into saved_filters(user_id, company_id, screen_key, name, payload)
                values (@userId, @companyId, @ScreenKey, @name, @Payload) returning id
                """, new { userId = ctx.UserId(), companyId = ctx.CompanyId(), input.ScreenKey, name = input.Name.Trim(), input.Payload });
            return Results.Ok(new { id });
        }).ScopeAware();

        scoped.MapDelete("/saved-filters/{id:int}", async (HttpContext ctx, Db db, int id) =>
        {
            await using var conn = await db.OpenAsync();
            await conn.ExecuteAsync("delete from saved_filters where id = @id and user_id = @userId", new { id, userId = ctx.UserId() });
            return Results.Ok();
        }).ScopeAware();
    }

    // ------------------------------------------------------------------

    public static async Task<int> CreateCompanyAsync(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, CompanyInput input)
    {
        var id = await conn.ExecuteScalarAsync<int>("""
            insert into companies(code, name, tax_code, address, phone, email, director, chief_accountant, cashier, start_date, is_active, cost_by_warehouse, modules)
            values (@Code, @Name, @TaxCode, @Address, @Phone, @Email, @Director, @ChiefAccountant, @Cashier, @StartDate::date, @IsActive, @CostByWarehouse, @modules)
            returning id
            """, new { input.Code, input.Name, input.TaxCode, input.Address, input.Phone, input.Email, input.Director,
                input.ChiefAccountant, input.Cashier, StartDate = input.StartDate.Date, input.IsActive, input.CostByWarehouse, modules = AppModules.OfPackage(input.Package) }, tx);

        // Sao hệ thống tài khoản mẫu; cấp TK tính theo chuỗi cấp trên.
        await conn.ExecuteAsync("""
            with recursive t as (
                select code, name, parent_code, nature, track_partner, 1 as level
                from account_templates where template = 'VN' and parent_code is null
                union all
                select c.code, c.name, c.parent_code, c.nature, c.track_partner, t.level + 1
                from account_templates c join t on c.parent_code = t.code where c.template = 'VN'
            )
            insert into accounts(company_id, code, name, parent_code, level, nature, track_partner)
            select @id, code, name, parent_code, level, nature, track_partner from t
            """, new { id }, tx);
        await conn.ExecuteAsync("insert into warehouses(company_id, code, name) values (@id, 'KHO1', 'Kho chính')", new { id }, tx);
        return id;
    }

    /// <summary>Sau khi lưu người dùng: quy tắc xung đột quyền vi phạm (theo đơn vị được vào) → ghi nhật ký cảnh báo, trả về cho màn hình.</summary>
    private static async Task<List<object>> SodAfterSaveAsync(System.Data.IDbConnection conn, int actor, int userId, UserInput input)
    {
        if (!input.IsActive) return [];
        var perms = input.RoleId is int rid ? await conn.ExecuteScalarAsync<string[]?>("select permissions from roles where id = @rid", new { rid }) ?? [] : [];
        var list = await AccessControlEndpoints.PreviewAsync(conn, input.IsAdmin, perms, input.IsAdmin ? null : input.CompanyIds ?? []);
        if (list.Count > 0)
            await Audit.WriteAsync(conn, null, null, actor, "sod-warning", "user", userId,
                string.Join("; ", list.Select(x => { dynamic d = x; return $"{d.company_code} {d.code}"; })));
        return list;
    }

    private static async Task<object> MyCompanies(System.Data.IDbConnection conn, int userId, bool admin)
        => await conn.QueryAsync("""
            select c.id, c.code, c.name, c.tax_code, c.address, c.start_date, c.director, c.chief_accountant, c.cashier from companies c
            where c.is_active and (@admin or exists(select 1 from user_companies uc where uc.company_id = c.id and uc.user_id = @userId))
            order by c.code
            """, new { userId, admin });

    private static async Task SetUserCompanies(System.Data.IDbConnection conn, System.Data.IDbTransaction tx, int userId, int[]? companyIds)
    {
        await conn.ExecuteAsync("delete from user_companies where user_id = @userId", new { userId }, tx);
        if (companyIds is { Length: > 0 })
            await conn.ExecuteAsync("""
                insert into user_companies(user_id, company_id) select @userId, id from companies where id = any(@companyIds)
                """, new { userId, companyIds }, tx);
    }

    private static void ValidateCompany(CompanyInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code) || i.Code.Length > 20) throw new ErpException("Mã đơn vị gồm 1–20 ký tự.");
        if (string.IsNullOrWhiteSpace(i.Name)) throw new ErpException("Chưa nhập tên đơn vị.");
        if (i.StartDate.Year < 2000) throw new ErpException("Chưa nhập ngày bắt đầu sử dụng.");
    }

    private static void ValidateUser(UserInput i, bool creating, PasswordPolicy pwPolicy)
    {
        if (string.IsNullOrWhiteSpace(i.Username) || i.Username.Trim().Length < 3 || i.Username.Any(char.IsWhiteSpace))
            throw new ErpException("Tên đăng nhập tối thiểu 3 ký tự, không dấu cách.");
        if (string.IsNullOrWhiteSpace(i.FullName)) throw new ErpException("Chưa nhập họ tên.");
        if (creating || !string.IsNullOrEmpty(i.Password))
        {
            var errs = PasswordRules.Check(i.Password, pwPolicy);
            if (errs.Count > 0) throw new ErpException(string.Join(" ", errs));
        }
        if (!i.IsAdmin && i.RoleId is null) throw new ErpException("Chọn vai trò cho người dùng.");
    }

    private static string[] ValidateRole(RoleInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Code)) throw new ErpException("Chưa nhập mã vai trò.");
        if (string.IsNullOrWhiteSpace(i.Name)) throw new ErpException("Chưa nhập tên vai trò.");
        var perms = (i.Permissions ?? []).Distinct().ToArray();
        var bad = perms.FirstOrDefault(p => !Perm.All.Contains(p));
        if (bad != null) throw new ErpException($"Mã quyền '{bad}' không hợp lệ.");
        return perms;
    }

    /// <summary>
    /// Cấp phiên sau khi đã xác thực đủ (mật khẩu, và lớp 2 nếu bắt buộc): xoá đếm sai, một phiên mỗi tài khoản (chính sách), ghi phiên + token mang sid.
    /// <paramref name="trustDays"/> &gt; 0: ghi nhớ thiết bị này, trả device_token cho trình duyệt giữ. <paramref name="recoveryCodes"/>: vừa cài ứng dụng xác thực.
    /// </summary>
    /// <summary>Ngoài dải IP được phép (188) → ghi lần đăng nhập bị chặn rồi báo 403.</summary>
    internal static async Task IpCheckAsync(HttpContext ctx, System.Data.Common.DbConnection conn, LoginUser user, Func<Task> logFailure)
    {
        var ipGuard = ctx.RequestServices.GetRequiredService<IpAccessGuard>();
        var remote = ctx.Connection.RemoteIpAddress;
        if (await ipGuard.AllowedAsync(conn, user.IsAdmin, user.RoleId, remote)) return;
        await logFailure();
        throw new ErpException(string.Format(IpAccessRules.BlockedLogin, remote is null ? "?" : IpRule.Normalize(remote).ToString()), 403);
    }

    /// <summary>SSO bắt buộc (214): tài khoản gắn với nhà cung cấp SSO đang bật → không vào bằng mật khẩu / LDAP (ghi đăng nhập sai lý do sso_only).</summary>
    internal static async Task SsoOnlyCheckAsync(HttpContext ctx, System.Data.Common.DbConnection conn, LoginUser user)
    {
        var pol = await conn.QuerySingleAsync<(bool SsoOnly, bool Admins)>("select sso_only, sso_only_admins from login_policy where id = 1");
        if (!pol.SsoOnly) return;
        var providers = (await conn.QueryAsync<string>("""
            select p.name from sso_links l join sso_providers p on p.id = l.provider_id where l.user_id = @Id and p.enabled order by p.sort_order, p.name
            """, new { user.Id })).ToList();
        if (!SsoOnlyRules.Blocks(pol.SsoOnly, pol.Admins, user.IsAdmin, providers.Count > 0)) return;
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
        var ua = ctx.Request.Headers.UserAgent.ToString() is { Length: > 0 } a ? a[..Math.Min(a.Length, 400)] : null;
        await conn.ExecuteAsync("insert into login_failures(username, user_id, reason, ip, user_agent) values (@u, @Id, 'sso_only', @ip, @ua)",
            new { u = user.Username, user.Id, ip, ua });
        throw new ErpException(SsoOnlyRules.Message(providers), 403);
    }

    internal static async Task<IResult> IssueSessionAsync(HttpContext ctx, System.Data.Common.DbConnection conn, TokenService tokens, SessionGuard guard,
        LoginPolicy policy, LoginUser user, string method, int trustDays, List<string>? recoveryCodes, int? ssoProviderId = null)
    {
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
        var ua = ctx.Request.Headers.UserAgent.ToString() is { Length: > 0 } a ? a[..Math.Min(a.Length, 400)] : null;
        // Phải đổi mật khẩu (184 — quản trị đặt / yêu cầu): đã xác thực đủ nhưng chưa cấp phiên tới khi đặt mật khẩu mới.
        // Đăng nhập bằng thư mục công ty / SSO: mật khẩu do hệ thống ngoài quản lý — không bắt đổi mật khẩu ERP.
        if (user.MustChangePassword && !method.StartsWith("ldap") && !method.StartsWith("sso"))
        {
            var pw = await guard.PasswordPolicyAsync(conn);
            return Results.Ok(await PasswordPolicyEndpoints.StartChangeAsync(conn, pw, user, method, trustDays, recoveryCodes, ip, ua));
        }
        // SSO bắt buộc (214): chốt chặn cuối cho mọi đường không phải SSO (mật khẩu, 2 lớp, thiết bị tin cậy, LDAP).
        if (!method.StartsWith("sso")) await SsoOnlyCheckAsync(ctx, conn, user);
        // Mọi đường cấp phiên (mật khẩu, 2 lớp, đổi mật khẩu bắt buộc, LDAP / SSO) đều kiểm IP lại ở đây.
        await IpCheckAsync(ctx, conn, user, () => conn.ExecuteAsync(
            "insert into login_failures(username, user_id, reason, ip, user_agent) values (@u, @Id, 'ip', @ip, @ua)", new { u = user.Username, user.Id, ip, ua }));
        var now = DateTime.UtcNow;
        string? deviceToken = null;
        await using var tx = await conn.BeginTransactionAsync();
        await conn.ExecuteAsync("update users set last_login_at = now(), failed_count = 0, locked_at = null, locked_until = null where id = @Id", new { user.Id }, tx);
        // Một phiên mỗi tài khoản (chính sách): đăng nhập mới kết thúc các phiên khác.
        if (policy.SingleSession) await guard.RevokeUserAsync(conn, tx, user.Id, "new-login", null);
        var sid = Guid.NewGuid();
        var expires = now.AddHours(policy.SessionHours);
        await conn.ExecuteAsync("""
            insert into login_sessions(sid, user_id, method, expires_at, ip, user_agent, sso_provider_id) values (@sid, @Id, @method, @expires, @ip, @ua, @ssoProviderId)
            """, new { sid, user.Id, method, expires, ip, ua, ssoProviderId }, tx);
        if (trustDays > 0)
        {
            deviceToken = MfaRules.NewToken();
            await conn.ExecuteAsync("""
                insert into mfa_trusted_devices(token_hash, user_id, expires_at, last_used_at, ip, user_agent) values (@h, @Id, @exp, now(), @ip, @ua)
                """, new { h = MfaRules.Hash(deviceToken), user.Id, exp = now.AddDays(trustDays), ip, ua }, tx);
        }
        await Audit.WriteAsync(conn, tx, null, user.Id, "login", "auth", null, $"{user.Username} — {ip}{(method == "password" ? "" : " — " + method)}");
        // Thiết bị đăng nhập (212): ghi nhận; thiết bị mới của tài khoản đã có thiết bị khác → báo email (nếu chính sách bật).
        var deviceHash = DeviceRules.Hash(ctx.Request.Headers[DeviceRules.Header].ToString(), ua);
        var known = await conn.ExecuteScalarAsync<bool>("select exists(select 1 from login_devices where user_id = @Id and device_hash = @deviceHash)",
            new { user.Id, deviceHash }, tx);
        var knownCount = known ? 1 : await conn.ExecuteScalarAsync<int>("select count(*)::int from login_devices where user_id = @Id", new { user.Id }, tx);
        await conn.ExecuteAsync("""
            insert into login_devices(user_id, device_hash, last_ip, user_agent) values (@Id, @deviceHash, @ip, @ua)
            on conflict (user_id, device_hash) do update set last_at = now(), last_ip = excluded.last_ip, user_agent = excluded.user_agent
            """, new { user.Id, deviceHash, ip, ua }, tx);
        await tx.CommitAsync();
        if (DeviceRules.ShouldAlert(policy.NewDeviceAlert, known, knownCount) && policy.DeviceAlertCompanyId is int mailCompany && MfaRules.IsEmail(user.Email))
            NewDeviceMail(ctx.RequestServices, mailCompany, user, method, ip, ua, now);
        var perms = user.IsAdmin ? Perm.All : user.Permissions;
        var (token, _) = tokens.Create(user.Id, user.Username, user.FullName, user.IsAdmin, perms, sid, expires);
        return Results.Ok(new
        {
            token, expires,
            user = new { id = user.Id, username = user.Username, full_name = user.FullName, is_admin = user.IsAdmin, permissions = perms },
            companies = await MyCompanies(conn, user.Id, user.IsAdmin),
            device_token = deviceToken, recovery_codes = recoveryCodes,
        });
    }

    /// <summary>Gửi thư báo đăng nhập từ thiết bị mới — chạy nền, không làm chậm / hỏng đăng nhập; lỗi gửi ghi ở nhật ký thư.</summary>
    private static void NewDeviceMail(IServiceProvider sp, int companyId, LoginUser user, string method, string ip, string? ua, DateTime utc)
    {
        var db = sp.GetRequiredService<Db>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("NewDeviceAlert");
        var to = user.Email!.Trim();
        var name = user.FullName;
        _ = Task.Run(async () =>
        {
            try
            {
                await using var conn = await db.OpenAsync();
                var s = await Mailer.LoadAsync(conn, companyId);
                var at = TodoDigest.VnNow(utc);
                await Mailer.SendAsync(conn, companyId, s!, "new-device", to, "Cảnh báo: tài khoản vừa đăng nhập từ thiết bị mới",
                    $"<p>Chào {Mailer.Esc(name)},</p><p>Tài khoản phần mềm của bạn vừa đăng nhập từ một thiết bị / trình duyệt chưa từng dùng:</p><ul>"
                    + $"<li>Thời gian: {at.ToString("HH:mm dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}</li><li>Địa chỉ IP: {Mailer.Esc(ip)}</li>"
                    + $"<li>Trình duyệt: {Mailer.Esc(DeviceRules.Describe(ua))}</li><li>Cách đăng nhập: {Mailer.Esc(DeviceRules.MethodLabel(method))}</li></ul>"
                    + "<p>Nếu đây là bạn, không cần làm gì thêm.</p>"
                    + "<p>Nếu không phải bạn: đổi mật khẩu ngay và báo quản trị hệ thống để kết thúc các phiên đăng nhập lạ.</p>");
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Không gửi được thư báo thiết bị mới cho tài khoản {UserId}", user.Id);
            }
        });
    }
}

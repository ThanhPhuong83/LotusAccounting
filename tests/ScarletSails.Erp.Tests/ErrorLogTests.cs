using Microsoft.AspNetCore.Http;
using Npgsql;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Features;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

/// <summary>Nhật ký lỗi hệ thống (192): mã lỗi, chuẩn hoá để gom, che query nhạy cảm, vị trí trong stack, phân tích nhanh, cấu hình.</summary>
public class ErrorLogTests
{
    [Fact]
    public void Ref_format_readable_and_unique()
    {
        var refs = Enumerable.Range(0, 2000).Select(_ => ErrorRules.NewRef()).ToList();
        Assert.All(refs, r => Assert.True(ErrorRules.IsRef(r), r));
        Assert.All(refs, r => Assert.DoesNotContain(r, c => c is '0' or 'O' or '1' or 'I'));
        Assert.Equal(refs.Count, refs.Distinct().Count());
        Assert.True(ErrorRules.IsRef(" abcde-fghjk "));
        Assert.False(ErrorRules.IsRef("ABCDE-FGHJ"));
        Assert.False(ErrorRules.IsRef("ABCDEFGHJKL"));
        Assert.False(ErrorRules.IsRef(null));
    }

    [Fact]
    public void Normalize_message_groups_variable_values_keeps_names()
    {
        var a = ErrorRules.NormalizeMessage("Không tìm thấy chứng từ 25139 của đơn vị 3, khoá 0f8e2c1a-1b2c-4d5e-8f90-a1b2c3d4e5f6");
        var b = ErrorRules.NormalizeMessage("Không tìm thấy chứng từ 7 của đơn vị 12,  khoá 11111111-2222-3333-4444-555555555555");
        Assert.Equal(a, b);
        Assert.Equal("column \"tax_rate\" does not exist", ErrorRules.NormalizeMessage("column \"tax_rate\" does not exist"));
        Assert.Equal("số tiền # vượt hạn mức #", ErrorRules.NormalizeMessage("số tiền 1.250.000,50 vượt hạn mức 1000000"));
        Assert.Equal(ErrorRules.NormalizeMessage("hash 9f86d081884c7d659a2feaa0c55ad015"), ErrorRules.NormalizeMessage("hash 0123456789abcdef0123456789abcdef"));
        Assert.Equal(500, ErrorRules.NormalizeMessage(new string('x', 900)).Length);
    }

    [Theory]
    [InlineData("/api/vouchers/25139", "/api/vouchers/{id}")]
    [InlineData("/api/vouchers/25139/lines/3?x=1", "/api/vouchers/{id}/lines/{id}")]
    [InlineData("/api/files/0f8e2c1a-1b2c-4d5e-8f90-a1b2c3d4e5f6", "/api/files/{id}")]
    [InlineData("/api/att/9f86d081884c7d659a2feaa0c55ad015", "/api/att/{id}")]
    [InlineData("/api/partners/KH001", "/api/partners/KH001")]
    [InlineData("/#/sys/change-log?ticket=abc", "/#/sys/change-log")]
    [InlineData("/index.html#/vouchers/12", "/index.html#/vouchers/{id}")]
    public void Normalize_path(string input, string expected) => Assert.Equal(expected, ErrorRules.NormalizePath(input));

    [Fact]
    public void Normalize_path_empty() => Assert.Null(ErrorRules.NormalizePath("  "));

    [Fact]
    public void Sanitize_query_hides_sensitive_values()
    {
        Assert.Equal("?code=***&state=***&from=2026-01-01", ErrorRules.SanitizeQuery("?code=abc&state=xyz&from=2026-01-01"));
        Assert.Equal("?access_token=***&api_key=***&apikey=***&reset_token=***&page=2", ErrorRules.SanitizeQuery("?access_token=t&api_key=k&apikey=k2&reset_token=r&page=2"));
        Assert.Equal("?status=draft&table=partners", ErrorRules.SanitizeQuery("status=draft&table=partners"));
        Assert.Equal("?Password=***", ErrorRules.SanitizeQuery("?Password=Secret1"));
        Assert.Equal("", ErrorRules.SanitizeQuery(null));
        Assert.Equal("", ErrorRules.SanitizeQuery("?"));
        Assert.Equal("http://h/#/sso?ticket=***", ErrorRules.SanitizeUrl("http://h/#/sso?ticket=abcdef"));
        Assert.Equal("http://h/api/x?token=***#/a?code=***&q=1", ErrorRules.SanitizeUrl("http://h/api/x?token=1#/a?code=2&q=1"));
    }

    [Fact]
    public void App_frame_dotnet()
    {
        var stack = """
            System.InvalidOperationException: boom
               at Npgsql.NpgsqlConnector.ReadMessage()
               at ScarletSails.Erp.Api.Features.VoucherService.PostAsync(Int32 companyId, Int64 id) in D:\src\ScarletSails.Erp.Api\Features\VoucherService.cs:line 412
               at ScarletSails.Erp.Api.Features.VoucherEndpoints.<>c.<Map>b__0_3(HttpContext ctx) in D:\src\Features\VoucherEndpoints.cs:line 88
            """;
        var (loc, key) = ErrorRules.AppFrame(stack);
        Assert.Equal("Features.VoucherService.PostAsync() (VoucherService.cs:412)", loc);
        Assert.Equal("VoucherService.cs", key);
        // Khoá gom không có số dòng: bản build khác (dòng lệch) vẫn cùng nhóm.
        Assert.Equal(key, ErrorRules.AppFrame(stack.Replace("line 412", "line 430")).FileKey);
        Assert.Equal((null, null), ErrorRules.AppFrame("   at System.Threading.Tasks.Task.Run()"));
        Assert.Equal((null, null), ErrorRules.AppFrame(null));
    }

    [Fact]
    public void App_frame_javascript()
    {
        var chrome = "TypeError: Cannot read properties of undefined (reading 'x')\n    at VoucherEditor (http://localhost:5180/src/screens/VoucherEditor.tsx?t=1712:120:15)\n    at renderWithHooks (http://localhost:5180/node_modules/.vite/deps/react-dom.js?v=1:11548:26)";
        Assert.Equal(("VoucherEditor (VoucherEditor.tsx:120)", "VoucherEditor.tsx|VoucherEditor"), ErrorRules.AppFrame(chrome));
        var build1 = "TypeError: x\n    at https://erp.congty.vn/assets/index-AbC123xy.js:1:4567";
        var build2 = "TypeError: x\n    at https://erp.congty.vn/assets/index-ZZq9w8e7.js:1:4999";
        Assert.Equal("index.js", ErrorRules.AppFrame(build1).FileKey);
        Assert.Equal(ErrorRules.AppFrame(build1).FileKey, ErrorRules.AppFrame(build2).FileKey);
        var firefox = "load@https://erp.congty.vn/assets/main-Qw12Er34.js:2:300";
        Assert.Equal(("load (main-Qw12Er34.js:2)", "main.js|load"), ErrorRules.AppFrame(firefox));
    }

    [Fact]
    public void Fingerprint_depends_on_kind_type_message_location_path()
    {
        var f = ErrorRules.Fingerprint("api", "NullReferenceException", "x #", "A.cs", "/api/a/{id}", null);
        Assert.Equal(64, f.Length);
        Assert.Equal(f, ErrorRules.Fingerprint("api", "NullReferenceException", "x #", "A.cs", "/api/a/{id}", null));
        Assert.NotEqual(f, ErrorRules.Fingerprint("job", "NullReferenceException", "x #", "A.cs", "/api/a/{id}", null));
        Assert.NotEqual(f, ErrorRules.Fingerprint("api", "InvalidOperationException", "x #", "A.cs", "/api/a/{id}", null));
        Assert.NotEqual(f, ErrorRules.Fingerprint("api", "NullReferenceException", "y #", "A.cs", "/api/a/{id}", null));
        Assert.NotEqual(f, ErrorRules.Fingerprint("api", "NullReferenceException", "x #", "B.cs", "/api/a/{id}", null));
        Assert.NotEqual(f, ErrorRules.Fingerprint("api", "NullReferenceException", "x #", "A.cs", "/api/b/{id}", null));
        Assert.NotEqual(f, ErrorRules.Fingerprint("api", "NullReferenceException", "x #", "A.cs", "/api/a/{id}", "23505"));
    }

    [Theory]
    [InlineData("42703", "migration")]
    [InlineData("42P01", "migration")]
    [InlineData("23502", "NOT NULL")]
    [InlineData("23514", "CHECK")]
    [InlineData("22001", "độ dài")]
    [InlineData("40P01", "đồng thời")]
    [InlineData("53300", "kết nối")]
    [InlineData("57014", "thời gian chờ")]
    [InlineData("53100", "đĩa")]
    public void Diagnose_by_sql_state(string state, string expect)
        => Assert.Contains(expect, ErrorRules.Diagnose("api", "PostgresException", "x", state, null).Cause + ErrorRules.Diagnose("api", "PostgresException", "x", state, null).Fix);

    [Fact]
    public void Diagnose_by_type_and_message()
    {
        Assert.Contains("null", ErrorRules.Diagnose("api", "NullReferenceException", "Object reference not set", null, null).Cause);
        Assert.Contains("dịch vụ bên ngoài", ErrorRules.Diagnose("job", "HttpRequestException", "No such host", null, null).Cause);
        Assert.Contains("thời gian chờ", ErrorRules.Diagnose("job", "TaskCanceledException", "The request was canceled due to HttpClient.Timeout", null, null).Cause);
        Assert.Contains("Data Protection", ErrorRules.Diagnose("api", "CryptographicException", "The key was not found", null, null).Cause);
        Assert.Contains("Dapper", ErrorRules.Diagnose("api", "DataException", "Error parsing column 3 (amount=1.5 - Decimal)", null, null).Cause);
        Assert.Contains("PostgreSQL", ErrorRules.Diagnose("api", "NpgsqlException", "Failed to connect to 127.0.0.1:5432", null, null).Cause);
        Assert.Contains("đĩa", ErrorRules.Diagnose("api", "IOException", "There is not enough space on the disk.", null, null).Cause);
        Assert.Contains("bản web cũ", ErrorRules.Diagnose("web", "TypeError", "Failed to fetch dynamically imported module: /assets/x.js", null, null).Cause);
        Assert.Contains("Bỏ qua", ErrorRules.Diagnose("web", "Error", "ResizeObserver loop completed with undelivered notifications.", null, null).Fix);
        Assert.Contains("undefined", ErrorRules.Diagnose("web", "TypeError", "Cannot read properties of undefined (reading 'x')", null, null).Cause);
        Assert.Contains("Chưa đủ căn cứ", ErrorRules.Diagnose("api", "ArgumentException", "Value does not fall within the expected range.", null, null).Cause);
    }

    [Fact]
    public void Parse_emails_and_validate_settings()
    {
        Assert.Equal(["a@congty.vn", "b@congty.vn"], ErrorRules.ParseEmails("a@congty.vn; b@congty.vn,\nA@congty.vn", out var e1));
        Assert.Null(e1);
        Assert.Empty(ErrorRules.ParseEmails("", out var e2));
        Assert.Null(e2);
        ErrorRules.ParseEmails("a@congty.vn, khong-hop-le", out var e3);
        Assert.Equal("Email không hợp lệ: khong-hop-le", e3);
        ErrorRules.ParseEmails(string.Join(",", Enumerable.Range(1, 21).Select(i => $"u{i}@congty.vn")), out var e4);
        Assert.Equal("Tối đa 20 email nhận báo lỗi.", e4);
        Assert.Null(ErrorRules.Validate(new ErrorLogSettingsInput(180, true, "", null, 15)));
        Assert.Null(ErrorRules.Validate(new ErrorLogSettingsInput(0, false, null, null, 1)));
        Assert.NotNull(ErrorRules.Validate(new ErrorLogSettingsInput(-1, true, "", null, 15)));
        Assert.NotNull(ErrorRules.Validate(new ErrorLogSettingsInput(3651, true, "", null, 15)));
        Assert.NotNull(ErrorRules.Validate(new ErrorLogSettingsInput(180, true, "", null, 0)));
        Assert.NotNull(ErrorRules.Validate(new ErrorLogSettingsInput(180, true, "x", null, 15)));
    }

    [Fact]
    public void Capture_postgres_error_with_context()
    {
        var pg = new PostgresException("column \"tax_rate\" does not exist", "ERROR", "ERROR", "42703");
        var wrapped = new InvalidOperationException("Lỗi tính thuế", pg);
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = "POST";
        ctx.Request.Path = "/api/vouchers/25139/post";
        ctx.Request.QueryString = new QueryString("?token=abc&x=1");
        ctx.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim("sub", "7")], "t"));
        ctx.Items["company_id"] = 3;
        var r = ErrorCapture.FromException(ErrorRules.KindApi, wrapped, ctx, statusCode: 500);
        Assert.Equal("42703", r.SqlState);
        Assert.Equal("InvalidOperationException", r.ExceptionType);
        Assert.Equal("Lỗi tính thuế → column \"tax_rate\" does not exist", r.Message);
        Assert.Equal("/api/vouchers/25139/post?token=***&x=1", r.Path);
        Assert.Equal("/api/vouchers/{id}/post", r.PathKey);
        Assert.Equal((7, 3, 500), (r.UserId, r.CompanyId, r.StatusCode));
        Assert.True(ErrorRules.IsRef(r.Ref));
        // Cùng lỗi ở chứng từ khác → cùng nhóm.
        ctx.Request.Path = "/api/vouchers/7/post";
        Assert.Equal(r.Fingerprint, ErrorCapture.FromException(ErrorRules.KindApi, wrapped, ctx).Fingerprint);
        Assert.Same(pg, ErrorCapture.Postgres(new AggregateException(new Exception("a"), wrapped)));
    }

    [Fact]
    public void Capture_job_uses_logger_name()
    {
        var r = ErrorCapture.FromException(ErrorRules.KindJob, new TimeoutException("hết giờ"), null, "ScarletSails.Erp.Api.Features.EInvoiceSyncWorker", "HĐĐT đơn vị 3: lỗi đồng bộ.");
        Assert.Equal("EInvoiceSyncWorker", r.PathKey);
        Assert.Equal("HĐĐT đơn vị 3: lỗi đồng bộ.", r.Context);
        Assert.Null(r.Path);
        Assert.Equal("ExternalLib", ErrorCapture.ShortSource("ExternalLib"));
    }

    [Fact]
    public void Ignorable_errors()
    {
        var ctx = new DefaultHttpContext();
        Assert.True(ErrorCapture.Ignorable(new ErpException("Thiếu mã"), ctx));
        Assert.False(ErrorCapture.Ignorable(new ErpException("Máy chủ chưa cấu hình", 500), ctx));
        Assert.False(ErrorCapture.Ignorable(new OperationCanceledException(), ctx));
        var cts = new CancellationTokenSource();
        cts.Cancel();
        ctx.RequestAborted = cts.Token;
        Assert.True(ErrorCapture.Ignorable(new OperationCanceledException(), ctx));
        Assert.False(ErrorCapture.Ignorable(new InvalidOperationException(), null));
    }

    [Fact]
    public void Client_error_record()
    {
        var i = new ClientErrorInput("Cannot read properties of undefined (reading 'x')", "TypeError: x\n    at Foo (http://h/src/screens/Foo.tsx?t=1:10:5)",
            "http://h/#/vouchers/25?ticket=abc", null, null, null, "\n    at Foo\n    at Shell", "TypeError");
        var r = ErrorLogEndpoints.FromClient(i, "1.2.3.4", "UA", 5, 1);
        Assert.Equal(("web", "TypeError", "/#/vouchers/25?ticket=***", "/#/vouchers/{id}"), (r.Kind, r.ExceptionType, r.Path, r.PathKey));
        Assert.Equal("Foo (Foo.tsx:10)", r.Location);
        Assert.Contains("Thành phần React", r.Detail);
        var r2 = ErrorLogEndpoints.FromClient(i with { Url = "http://h/#/vouchers/99" }, "1.2.3.4", "UA", null, null);
        Assert.Equal(r.Fingerprint, r2.Fingerprint);
        // Loại do trình duyệt gửi không hợp lệ → "Error"; không có stack thì lấy tệp + dòng.
        var r3 = ErrorLogEndpoints.FromClient(new ClientErrorInput("Script error.", null, "http://h/", "http://h/assets/index-AbC123xy.js?v=2", 1, 2, null, "<script>"), "ip", null, null, null);
        Assert.Equal(("Error", "(index-AbC123xy.js:1)"), (r3.ExceptionType, r3.Location));
    }

    [Fact]
    public void Client_limiter_per_ip()
    {
        var now = new DateTime(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);
        var ip = "test-" + Guid.NewGuid();
        Assert.All(Enumerable.Range(0, 30), _ => Assert.True(ClientErrorLimiter.Allow(ip, now)));
        Assert.False(ClientErrorLimiter.Allow(ip, now));
        Assert.True(ClientErrorLimiter.Allow(ip, now.AddMinutes(1)));
    }
}

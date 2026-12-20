namespace ScarletSails.Erp.Api.Infrastructure;

/// <summary>
/// Header bảo vệ trình duyệt cho mọi phản hồi của API (kể cả phản hồi lỗi): không đoán loại tệp, không nhúng vào khung, mở thẳng địa chỉ API thì không chạy được mã nào.
/// Phần giao diện web do nginx gửi (deploy/nginx-security-headers.conf) và CSP trong index.html.
/// </summary>
public static class SecurityHeaders
{
    /// <summary>Trang HTML duy nhất API tự trả là trang ngừng nhận thư (CRM): chỉ có kiểu viết thẳng và một biểu mẫu gửi về chính nó.</summary>
    public const string Csp = "default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; base-uri 'none'; frame-ancestors 'none'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use((ctx, next) =>
    {
        // Ghi lúc bắt đầu gửi: ErrorMiddleware xoá header khi dựng lại phản hồi lỗi thì vẫn còn.
        ctx.Response.OnStarting(static state =>
        {
            var h = ((HttpContext)state).Response.Headers;
            h.XContentTypeOptions = "nosniff";
            h.XFrameOptions = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h.TryAdd("Content-Security-Policy", Csp);
            return Task.CompletedTask;
        }, ctx);
        return next(ctx);
    });
}

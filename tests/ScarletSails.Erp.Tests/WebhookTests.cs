using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ScarletSails.Erp.Api.Domain;

namespace ScarletSails.Erp.Tests;

public class WebhookTests
{
    private static JsonElement J(string s) => JsonDocument.Parse(s).RootElement;

    [Theory]
    [InlineData("vouchers", 'I', "{}", "voucher.created")]
    [InlineData("vouchers", 'D', "{}", "voucher.deleted")]
    [InlineData("vouchers", 'U', "{\"description\":[\"a\",\"b\"]}", "voucher.updated")]
    [InlineData("vouchers", 'U', "{\"status\":[\"draft\",\"posted\"]}", "voucher.posted")]
    [InlineData("vouchers", 'U', "{\"status\":[\"posted\",\"draft\"],\"total_amount_vnd\":[1,2]}", "voucher.unposted")]
    [InlineData("vouchers", 'U', "{\"status\":[\"draft\",\"cancelled\"]}", "voucher.updated")]
    [InlineData("orders", 'U', "{\"status\":[\"open\",\"done\"]}", "order.updated")]
    [InlineData("partners", 'I', "{}", "partner.created")]
    [InlineData("items", 'D', "{}", "item.deleted")]
    [InlineData("voucher_lines", 'I', "{}", null)]
    [InlineData("users", 'U', "{}", null)]
    public void Event_of_change(string table, char op, string changes, string? expected)
        => Assert.Equal(expected, WebhookRules.EventOf(table, op, J(changes)));

    [Fact]
    public void Every_table_event_in_catalog()
    {
        foreach (var p in WebhookRules.Tables.Values)
            foreach (var s in new[] { "created", "updated", "deleted" })
                Assert.True(WebhookRules.Known($"{p}.{s}"), $"{p}.{s}");
        Assert.True(WebhookRules.Known("voucher.posted") && WebhookRules.Known("voucher.unposted"));
        Assert.False(WebhookRules.Known("ping"));
    }

    [Fact]
    public void Signature_is_hmac_of_timestamp_and_body()
    {
        var body = "{\"event\":\"ping\"}";
        var expected = Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes("k3y"), Encoding.UTF8.GetBytes("1700000000." + body))).ToLowerInvariant();
        Assert.Equal(expected, WebhookRules.Sign("k3y", 1700000000, body));
        Assert.NotEqual(expected, WebhookRules.Sign("k3y", 1700000001, body));
    }

    [Fact]
    public void Retry_ladder_then_give_up()
    {
        Assert.Equal(TimeSpan.FromMinutes(1), WebhookRules.RetryAfter(1));
        Assert.Equal(TimeSpan.FromHours(6), WebhookRules.RetryAfter(5));
        Assert.Null(WebhookRules.RetryAfter(WebhookRules.MaxAttempts));
    }

    [Theory]
    [InlineData("A", "https://x.vn/hook", "voucher.posted", null, null)]
    [InlineData("", "https://x.vn/hook", "voucher.posted", null, "Nhập tên")]
    [InlineData("A", "ftp://x.vn", "voucher.posted", null, "http / https")]
    [InlineData("A", "x.vn/hook", "voucher.posted", null, "http / https")]
    [InlineData("A", "https://u:p@x.vn/hook", "voucher.posted", null, "http / https")]
    [InlineData("A", "https://x.vn/hook", "", null, "ít nhất một sự kiện")]
    [InlineData("A", "https://x.vn/hook", "voucher.flying", null, "Sự kiện không có")]
    [InlineData("A", "https://x.vn/hook", "voucher.posted", "BAD NAME", "biến môi trường")]
    [InlineData("A", "https://x.vn/hook", "voucher.posted", "HOOK_SECRET", null)]
    public void Validate(string name, string url, string events, string? secretEnv, string? error)
    {
        var e = WebhookRules.Validate(name, url, events.Length == 0 ? [] : events.Split(','), secretEnv);
        if (error is null) Assert.Empty(e); else Assert.Contains(e, x => x.Contains(error));
    }
}

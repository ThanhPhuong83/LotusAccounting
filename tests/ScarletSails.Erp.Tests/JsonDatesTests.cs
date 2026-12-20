using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Tests;

public class JsonDatesTests
{
    public sealed record Doc(DateTime Date, DateTime? Due, DateTime Auto = default, List<Line>? Lines = null);
    public sealed record Line(DateOnly Day);

    private static readonly JsonSerializerOptions O = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { JsonDates.Check } },
    };

    [Fact]
    public void Valid_dates_and_empty_optional_pass()
    {
        var d = JsonSerializer.Deserialize<Doc>("""{"date":"2026-12-20","due":null,"lines":[{"day":"2026-01-01"}]}""", O)!;
        Assert.Equal(new DateTime(2026, 12, 20), d.Date);
        Assert.Null(d.Due);
        Assert.Equal(default, d.Auto);   // "= default": nơi nhận tự điền
    }

    [Theory]
    [InlineData("""{"due":"2026-12-20"}""")]                              // thiếu ngày bắt buộc → 01/01/0001
    [InlineData("""{"date":"0026-12-20"}""")]                             // gõ dở năm
    [InlineData("""{"date":"2026-12-20","due":"0202-01-01"}""")]          // ngày không bắt buộc nhưng sai
    [InlineData("""{"date":"2026-12-20","lines":[{"day":"0001-01-01"}]}""")]  // trong dòng
    public void Missing_or_bad_year_is_rejected(string json)
    {
        var e = Assert.Throws<ErpException>(() => JsonSerializer.Deserialize<Doc>(json, O));
        Assert.Contains("ngày", e.Message);
    }
}

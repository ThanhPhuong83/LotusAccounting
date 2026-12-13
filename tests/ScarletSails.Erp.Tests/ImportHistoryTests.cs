using System.Text.Json;
using ScarletSails.Erp.Api.Domain;
using Xunit;

namespace ScarletSails.Erp.Tests;

public class ImportHistoryTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Catalog_preview_counts_and_row_errors()
    {
        var s = ImportHistoryRules.Summarize(ImportShape.Catalog, J("""
            {"applied":false,"total":3,"created":2,"updated":0,"errors":1,
             "rows":[{"row":2,"key":"KH01","action":"create"},{"row":3,"key":"KH02","action":"error","message":"Thiếu tên"},{"row":4,"key":"KH03","action":"create"}]}
            """), applyRequested: false, null);
        Assert.Equal(("preview", "error", 3, 2, 1), (s.Mode, s.Status, s.Total, s.Created, s.Errors));
        var i = Assert.Single(s.Issues);
        Assert.Equal(("3", "KH02", "Thiếu tên", "error"), (i.Row, i.Key, i.Message, i.Level));
        Assert.Contains("1 dòng lỗi", s.Message);
        Assert.Empty(s.Docs);
    }

    [Fact]
    public void Catalog_apply_with_errors_is_error_nothing_written()
    {
        var s = ImportHistoryRules.Summarize(ImportShape.Catalog, J("""{"applied":false,"total":1,"created":0,"updated":0,"errors":1,"rows":[{"row":2,"action":"error","message":"x"}]}"""),
            applyRequested: true, null);
        Assert.Equal(("apply", "error"), (s.Mode, s.Status));
        Assert.Contains("chưa ghi", s.Message);
    }

    [Fact]
    public void VoucherSet_applied_lists_created_vouchers_and_warnings()
    {
        var s = ImportHistoryRules.Summarize(ImportShape.VoucherSet, J("""
            {"applied":true,"posted":true,"rows":5,"vouchers":2,"errors":0,"warnings":1,
             "items":[{"rows":"2-3","voucher_no":"PT0001","action":"create","message":null,"voucher_id":11},
                      {"rows":"4","voucher_no":"PC0001","action":"create","message":"Có thể trùng","voucher_id":12}]}
            """), applyRequested: true, ImportHistoryRules.KindTrade);
        Assert.Equal(("apply", "ok", 5, 2, 1), (s.Mode, s.Status, s.Total, s.Created, s.Warnings));
        Assert.Equal([new ImportDoc("trade", 11, "PT0001"), new ImportDoc("trade", 12, "PC0001")], s.Docs);
        Assert.Equal("warn", Assert.Single(s.Issues).Level);
        Assert.Contains("ghi sổ", s.Message);
    }

    [Fact]
    public void VoucherSet_preview_has_no_docs_even_with_ids()
    {
        var s = ImportHistoryRules.Summarize(ImportShape.VoucherSet, J("""
            {"applied":false,"rows":2,"vouchers":1,"errors":1,"items":[{"rows":"2","action":"create","voucher_id":null},{"rows":"3","action":"error","message":"Sai TK"}]}
            """), applyRequested: false, null);
        Assert.Equal(("preview", "error", 0, 1), (s.Mode, s.Status, s.Created, s.Errors));
        Assert.Empty(s.Docs);
        Assert.Equal("3", s.Issues[0].Row);
    }

    [Fact]
    public void FileResults_partial_and_duplicates()
    {
        var s = ImportHistoryRules.Summarize(ImportShape.FileResults, J("""
            {"results":[{"file":"a.xml","ok":true,"added":true,"id":5,"invoice":"C26T-1"},
                        {"file":"b.xml","ok":true,"added":false,"id":null,"message":"Đã có trong hộp."},
                        {"file":"c.xml","ok":false,"message":"Không đọc được"}]}
            """), applyRequested: true, ImportHistoryRules.KindInputInvoice);
        Assert.Equal(("apply", "partial", 3, 1, 1, 1), (s.Mode, s.Status, s.Total, s.Created, s.Errors, s.Warnings));
        Assert.Equal(new ImportDoc("input_invoice", 5, "C26T-1"), Assert.Single(s.Docs));
    }

    [Fact]
    public void FileResults_all_failed_is_error()
    {
        var s = ImportHistoryRules.Summarize(ImportShape.FileResults, J("""{"results":[{"file":"c.xml","ok":false,"message":"x"}]}"""), false, null);
        Assert.Equal(("preview", "error"), (s.Mode, s.Status));
    }

    [Fact]
    public void BankStatement_records_statement_doc_and_warnings()
    {
        var s = ImportHistoryRules.Summarize(ImportShape.BankStatement, J("""{"id":7,"lines":12,"matched":4,"duplicates":2,"warnings":["Số dư lệch"]}"""), true, null);
        Assert.Equal(("apply", "ok", 12, 1), (s.Mode, s.Status, s.Total, s.Warnings));
        Assert.Equal(new ImportDoc("statement", 7, null), Assert.Single(s.Docs));
        Assert.Contains("tự khớp 4", s.Message);
        Assert.Contains("2 dòng có thể trùng", s.Message);
    }

    [Fact]
    public void XmlBatch_counts_failed_and_skipped()
    {
        var s = ImportHistoryRules.Summarize(ImportShape.XmlBatch, J("""
            {"invoices":[{},{}],"unmatched":[{}],"failed":[{"file":"x.xml","message":"Hỏng"}],"skipped":[{"path":"a.exe","reason":"chỉ nhận ZIP"}]}
            """), false, null);
        Assert.Equal(("preview", "partial", 3, 1, 1), (s.Mode, s.Status, s.Total, s.Errors, s.Warnings));
    }

    [Fact]
    public void XmlCreate_doc_defaults_to_trade()
    {
        var s = ImportHistoryRules.Summarize(ImportShape.XmlCreate, J("""{"voucher_id":9,"voucher_no":"MH0009","warnings":["Lệch tiền"]}"""), true, null);
        Assert.Equal(new ImportDoc("trade", 9, "MH0009"), Assert.Single(s.Docs));
        Assert.Equal(1, s.Warnings);
    }

    [Fact]
    public void Issues_capped()
    {
        var rows = string.Join(",", Enumerable.Range(1, 700).Select(i => $$"""{"row":{{i}},"action":"error","message":"x"}"""));
        var s = ImportHistoryRules.Summarize(ImportShape.Catalog, J($$"""{"errors":700,"rows":[{{rows}}]}"""), false, null);
        Assert.Equal(ImportHistoryRules.MaxIssues, s.Issues.Count);
        Assert.Equal(700, s.Errors);
    }

    [Fact]
    public void Missing_fields_do_not_throw()
    {
        foreach (var shape in Enum.GetValues<ImportShape>())
            ImportHistoryRules.Summarize(shape, default, false, null);
    }

    [Theory]
    [InlineData("preview", "ok", "errors", false)]
    [InlineData("preview", "error", "errors", true)]
    [InlineData("preview", "failed", "errors", true)]
    [InlineData("preview", "partial", "errors", true)]
    [InlineData("preview", "error", "never", false)]
    [InlineData("preview", "ok", "always", true)]
    [InlineData("apply", "ok", "never", true)]
    [InlineData("apply", "failed", "errors", true)]
    public void ShouldStore_by_mode_status_and_setting(string mode, string status, string storePreview, bool expected)
    {
        var (store, note) = ImportHistoryRules.ShouldStore(mode, status, 1000, new ImportSettings { StorePreview = storePreview });
        Assert.Equal(expected, store);
        Assert.Equal(expected, note is null);
    }

    [Fact]
    public void ShouldStore_size_cap_and_forced_preview()
    {
        var s = new ImportSettings { MaxStoreMb = 1 };
        Assert.False(ImportHistoryRules.ShouldStore("apply", "ok", 2 * 1024 * 1024, s).Store);
        Assert.Contains("1 MB", ImportHistoryRules.ShouldStore("apply", "ok", 2 * 1024 * 1024, s).Note);
        Assert.True(ImportHistoryRules.ShouldStore("preview", "ok", 10, s, alwaysForPreview: true).Store);
        Assert.False(ImportHistoryRules.ShouldStore("apply", "ok", 0, s).Store);
    }

    [Theory]
    [InlineData(90, null, 50, "errors", null)]
    [InlineData(0, null, 50, "errors", "ngày giữ tệp")]
    [InlineData(90, 20, 50, "errors", "lịch sử từ 30")]
    [InlineData(90, 60, 50, "errors", "không được ít hơn")]
    [InlineData(90, null, 0, "errors", "Dung lượng")]
    [InlineData(90, null, 50, "x", "kiểm tra thử")]
    public void Validate_settings(int fileDays, int? runDays, int mb, string preview, string? error)
    {
        var r = ImportHistoryRules.Validate(new ImportSettingsInput(fileDays, runDays, mb, preview));
        if (error is null) Assert.Null(r);
        else Assert.Contains(error, r);
    }

    [Fact]
    public void Sources_and_undo()
    {
        Assert.True(ImportHistoryRules.Undoable("voucher-import"));
        Assert.True(ImportHistoryRules.Undoable("bank-statement"));
        Assert.False(ImportHistoryRules.Undoable("import:partners"));
        Assert.Equal("Nhập danh mục: Đối tượng", ImportHistoryRules.Source("import:partners", new Dictionary<string, string> { ["partners"] = "Đối tượng" }).Label);
        Assert.Equal("sys/import", ImportHistoryRules.Source("import:items").Screen);
        Assert.Equal("zzz", ImportHistoryRules.Source("zzz").Label);
    }

    [Fact]
    public void Failed_summary()
    {
        var s = ImportHistoryRules.Failed(true, "Tệp thiếu cột: Mã");
        Assert.Equal(("apply", "failed", "Tệp thiếu cột: Mã"), (s.Mode, s.Status, s.Message));
    }
}

using System.Data.Common;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Dapper;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Features;

/// <summary>
/// Xuất CSV báo cáo phân tích (198) — chỉ xuất nền. CSV theo RFC 4180: phân cách dấu phẩy, UTF-8 có BOM, số dạng 1234.5 (dấu chấm thập phân, không phân cách
/// nghìn), ngày yyyy-MM-dd; chỉ một dòng tiêu đề cột (không tiêu đề báo cáo) để đưa thẳng vào công cụ phân tích.
/// Liệt kê từng dòng (không cộng nhóm, không so sánh kỳ, không sắp theo chỉ tiêu, nguồn SQL) → đọc luồng từ CSDL, không giữ cả bảng trong bộ nhớ, tới
/// ReportExport:CsvMaxRows dòng. Trường hợp khác dựng bảng như Excel (giới hạn Excel.MaxRows) và thêm cột "Loại dòng".
/// </summary>
public static class ReportEngineCsv
{
    public const string ContentType = "text/csv; charset=utf-8";

    /// <summary>
    /// Kiểu CSV: "standard" — RFC 4180 (dấu phẩy, số 1234.5, ngày yyyy-MM-dd) cho công cụ phân tích; "excel-vn" — mở thẳng bằng Excel máy cài vùng Việt Nam
    /// (phân cách dấu chấm phẩy, số 1234,5, ngày dd/MM/yyyy).
    /// </summary>
    public sealed record CsvStyle(string Code, char Sep, bool DecimalComma, string DateFormat)
    {
        public static readonly CsvStyle Standard = new("standard", ',', false, "yyyy-MM-dd");
        public static readonly CsvStyle ExcelVn = new("excel-vn", ';', true, "dd/MM/yyyy");
        public static CsvStyle Parse(string? code) => code switch
        {
            null or "" or "standard" => Standard,
            "excel-vn" => ExcelVn,
            _ => throw new ErpException("Kiểu CSV chỉ là standard hoặc excel-vn."),
        };
    }
    public const string RowKindTitle = "Loại dòng";

    /// <summary>Đọc luồng được: kết quả là các dòng nguồn theo thứ tự SQL, tổng cộng cộng dồn được.</summary>
    public static bool Streamable(EngineReport r, EngineDim? g1, EngineCompare? cmp, EngineOrder order)
        => r.Loader is null && g1 is null && cmp is null && order.Sort is null;

    /// <summary>Ô CSV: số (bất biến), ngày (yyyy-MM-dd), chữ (chặn công thức bảng tính: =, +, -, @, tab, CR đầu ô → thêm dấu '; có dấu phẩy / nháy / xuống dòng → bọc nháy).</summary>
    public static string Field(object? v, string? type, CsvStyle? style = null)
    {
        var st = style ?? CsvStyle.Standard;
        switch (v)
        {
            case null: return "";
            case JsonElement e:
                return e.ValueKind switch
                {
                    JsonValueKind.Null or JsonValueKind.Undefined => "",
                    JsonValueKind.Number => e.TryGetDecimal(out var dm) ? Num(dm, st) : e.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    JsonValueKind.String => type == "date" && e.GetString() is { Length: >= 10 } d && DateTime.TryParse(d, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                        ? dt.ToString(st.DateFormat, CultureInfo.InvariantCulture) : Text(e.GetString(), st),
                    _ => Text(e.GetRawText(), st),
                };
            case DateTime dt: return dt.ToString(st.DateFormat, CultureInfo.InvariantCulture);
            case DateOnly d: return d.ToString(st.DateFormat, CultureInfo.InvariantCulture);
            case decimal m: return Num(m, st);
            case double or float or int or long or short: return Num(Convert.ToDecimal(v, CultureInfo.InvariantCulture), st);
            case bool b: return b ? "true" : "false";
            default: return Text(Convert.ToString(v, CultureInfo.InvariantCulture), st);
        }
    }

    /// <summary>Số không thừa số 0 sau dấu chấm (7050000.0000 → 7050000).</summary>
    public static string Num(decimal m, CsvStyle? style = null)
    {
        var t = m.ToString("0.############################", CultureInfo.InvariantCulture);
        return style?.DecimalComma == true ? t.Replace('.', ',') : t;
    }

    public static string Text(string? s, CsvStyle? style = null)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sep = (style ?? CsvStyle.Standard).Sep;
        if (s[0] is '=' or '+' or '-' or '@' or '\t' or '\r') s = "'" + s;
        return s.IndexOfAny([sep, '"', '\r', '\n']) >= 0 || s[0] == ' ' || s[^1] == ' ' ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    public static string KindLabel(string kind, int level) => kind switch
    {
        "group" => level == 2 ? "Nhóm cấp 2" : "Nhóm cấp 1",
        "detail" => "Chi tiết",
        "other" => "Nhóm còn lại",
        "total" => "Tổng cộng",
        _ => "Dòng",
    };

    /// <summary>Cột khi liệt kê từng dòng: theo mã web gửi (cột nhóm / so sánh bỏ qua, mã lạ → lỗi như Excel), rỗng = cột chi tiết rồi chỉ tiêu theo khai báo.</summary>
    public static List<(string Code, string Title, string? Type, bool Detail)> FlatColumns(EngineReport r, IReadOnlyList<string> codes)
    {
        var detail = r.Detail.ToDictionary(c => c.Code);
        var measures = r.Measures.ToDictionary(m => m.Code);
        var known = new HashSet<string>(detail.Keys.Concat(measures.Keys)
            .Concat([ReportEngineExport.LabelCode, EngineCompare.Value, EngineCompare.Diff, EngineCompare.Pct]));
        if (codes.Count > 200) throw new ErpException("Tối đa 200 cột.");
        if (codes.Distinct().Count() != codes.Count) throw new ErpException("Cột xuất bị trùng.");
        if (codes.FirstOrDefault(c => !known.Contains(c) && !IsCompareCode(c)) is { } bad) throw new ErpException($"Báo cáo không có cột \"{bad}\".");
        var list = codes.Count > 0 ? codes.Where(c => detail.ContainsKey(c) || measures.ContainsKey(c)).ToList() : [.. detail.Keys, .. measures.Keys];
        if (list.Count == 0) throw new ErpException("Không có cột để kết xuất.");
        return list.Select(c => detail.TryGetValue(c, out var d) ? (c, d.Label, Type(d.Type), true) : (c, measures[c].Label, Type(measures[c].Type), false)).ToList();
    }

    // Cột so sánh của chỉ tiêu thứ 2 trở đi: "cmp.<mã>", "cmp_diff.<mã>", "cmp_pct.<mã>" — chỉ có khi so sánh kỳ, liệt kê từng dòng thì bỏ qua.
    private static bool IsCompareCode(string c)
        => c.IndexOf('.') is > 0 and var i && c[..i] is EngineCompare.Value or EngineCompare.Diff or EngineCompare.Pct;

    private static string? Type(EngineType t) => t switch { EngineType.Money => "money", EngineType.Date => "date", EngineType.Text => null, _ => "number" };

    private static void Line(TextWriter w, IEnumerable<string> fields, CsvStyle st)
    {
        w.Write(string.Join(st.Sep, fields));
        w.Write("\r\n");
    }

    /// <summary>Ghi bảng đã dựng như Excel (cột "label" bỏ thụt lề) + cột "Loại dòng" khi có cộng nhóm.</summary>
    public static void WriteTable(TextWriter w, XlsxRequest t, IReadOnlyList<EngineRow> rows, bool hasLabel, CsvStyle? style = null)
    {
        var st = style ?? CsvStyle.Standard;
        Line(w, (hasLabel ? [Text(RowKindTitle, st)] : Array.Empty<string>()).Concat(t.Columns.Select(c => Text(c.Title, st))), st);
        for (var i = 0; i < t.Rows.Count; i++)
        {
            var cells = t.Rows[i].Select((v, j) => v.ValueKind == JsonValueKind.String && t.Columns[j].Type is null ? Text(v.GetString()!.Trim(), st) : Field(v, t.Columns[j].Type, st));
            Line(w, (hasLabel ? [Text(KindLabel(rows[i].Kind, rows[i].Level), st)] : Array.Empty<string>()).Concat(cells), st);
        }
    }

    /// <summary>Liệt kê từng dòng: đọc luồng câu lệnh của báo cáo, ghi từng dòng, cộng dồn TỔNG CỘNG. Trả số dòng (kể cả TỔNG CỘNG).</summary>
    public static async Task<int> StreamFlatAsync(DbConnection conn, TextWriter w, EngineReport r, int companyId, EngineRequest q,
        IReadOnlyDictionary<string, object?> fv, IReadOnlyList<string> codes, int maxRows, CancellationToken ct, CsvStyle? style = null)
    {
        var st = style ?? CsvStyle.Standard;
        var cols = FlatColumns(r, codes);
        Line(w, cols.Select(c => Text(c.Title, st)), st);
        var p = new DynamicParameters(new { companyId, from = q.From, to = q.To, draft = q.Draft });
        foreach (var (k, v) in fv) p.Add("f_" + k, v);
        var sums = r.Measures.Where(m => m.Sum is not null).ToList();
        var total = sums.ToDictionary(m => m.Code, _ => 0m);
        var n = 0;
        await using (var rd = await conn.ExecuteReaderAsync(new CommandDefinition(
                         ReportEngineEndpoints.BuildSql(r, fv, null, null, true, maxRows), p, commandTimeout: 0, cancellationToken: ct)))
        {
            var mOrd = sums.ToDictionary(m => m.Code, m => rd.GetOrdinal("m_" + m.Code));
            var dOrd = r.Detail.ToDictionary(c => c.Code, c => rd.GetOrdinal("c_" + c.Code));
            var vals = new Dictionary<string, decimal>();
            while (await rd.ReadAsync(ct))
            {
                if (++n > maxRows)
                    throw new ErpException($"Kết quả quá {maxRows:N0} dòng — vượt giới hạn CSV của máy chủ (ReportExport:CsvMaxRows). Thu hẹp điều kiện.");
                foreach (var (code, o) in mOrd)
                {
                    var v = rd.IsDBNull(o) ? 0m : Convert.ToDecimal(rd.GetValue(o), CultureInfo.InvariantCulture);
                    vals[code] = v;
                    total[code] += v;
                }
                var cells = ReportEngineRules.Cells(r, vals);
                Line(w, cols.Select(c => c.Detail ? Field(rd.IsDBNull(dOrd[c.Code]) ? null : rd.GetValue(dOrd[c.Code]), c.Type, st) : Field(cells[c.Code], c.Type, st)), st);
            }
        }
        if (q.Total)
        {
            var cells = ReportEngineRules.Cells(r, total);
            var first = cols.FindIndex(c => c.Detail);
            Line(w, cols.Select((c, i) => i == first ? Text("TỔNG CỘNG", st) : c.Detail ? "" : Field(cells[c.Code], c.Type, st)), st);
            n++;
        }
        return n;
    }

    /// <summary>Tệp CSV (tạm trên đĩa) → nội dung lưu: lớn hơn ngưỡng (MB, 0 = không nén) thì nén zip chứa tệp .csv.</summary>
    public static (byte[] Bytes, string Ext) Pack(string csvPath, string fileName, int zipAboveMb)
    {
        var size = new FileInfo(csvPath).Length;
        if (zipAboveMb <= 0 || size <= zipAboveMb * 1024L * 1024L) return (File.ReadAllBytes(csvPath), "csv");
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            var entry = zip.CreateEntry(fileName + ".csv", CompressionLevel.Optimal);
            using var es = entry.Open();
            using var fs = File.OpenRead(csvPath);
            fs.CopyTo(es);
        }
        return (ms.ToArray(), "zip");
    }

    public static string ContentTypeOf(string ext) => ext switch { "csv" => ContentType, "zip" => "application/zip", "pdf" => Pdf.ContentType, _ => Excel.ContentType };

    public static StreamWriter Writer(string path) => new(path, false, new UTF8Encoding(true), 1 << 16);
}

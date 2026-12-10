using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using ScarletSails.Erp.Api.Infrastructure;

namespace ScarletSails.Erp.Api.Domain;

/// <summary>
/// Đọc sao kê ngân hàng ISO 20022 XML: camt.053 (BkToCstmrStmt / Stmt — sao kê cuối ngày), cùng cấu trúc giao dịch với camt.052 (BkToCstmrAcctRpt / Rpt —
/// báo cáo trong ngày) và camt.054 (BkToCstmrDbtCdtNtfctn / Ntfctn — báo nợ / báo có). Mọi phiên bản (.001.02 … .001.13): đọc theo tên phần tử, bỏ qua namespace.
/// <list type="bullet">
/// <item>Tài khoản: Acct/Id/IBAN hoặc Acct/Id/Othr/Id; loại tiền Acct/Ccy (không có thì Ccy của số dư / giao dịch).</item>
/// <item>Số dư đầu: Bal mã OPBD (không có thì PRCD — số dư cuối kỳ trước); số dư cuối: CLBD. CdtDbtInd DBIT = số âm.</item>
/// <item>Giao dịch: Ntry đã ghi sổ (Sts = BOOK; PDNG / INFO bỏ qua kèm cảnh báo); CRDT = tiền vào (+), DBIT = tiền ra (−) — kể cả bút toán đảo (RvslInd),
///   vì CdtDbtInd đã là chiều thực của bút toán. Ngày = BookgDt (không có thì ValDt).</item>
/// <item>Số tiền ghi bằng loại tiền khác tài khoản (ngân hàng ghi số giao dịch gốc ở Ntry/Amt): lấy số theo loại tiền tài khoản ở AmtDtls
///   (TxAmt, CntrValAmt, InstdAmt, AnncdPstngAmt, PrtryAmt) của Ntry hoặc cộng các TxDtls; diễn giải ghi kèm số gốc. Không có số quy đổi → bỏ qua + cảnh báo.</item>
/// <item>Một Ntry gộp nhiều TxDtls (chuyển lương, thu hộ…): tách mỗi TxDtls một dòng khi các số tiền cùng loại tiền cộng đúng số của Ntry, không thì giữ một dòng.</item>
/// <item>Diễn giải: RmtInf/Ustrd (gộp), không có thì RmtInf/Strd/CdtrRefInf/Ref, AddtlTxInf, AddtlNtryInf. Đối tác: tiền vào lấy Dbtr, tiền ra lấy Cdtr
///   (Nm hoặc Pty/Nm; không có thì UltmtDbtr / UltmtCdtr). Số tham chiếu ngân hàng: AcctSvcrRef; tham chiếu khác: EndToEndId / TxId / NtryRef.</item>
/// <item>Nhiều Stmt cùng tài khoản (nhiều ngày) gộp thành một sao kê: số dư đầu của ngày đầu, số dư cuối của ngày cuối, cảnh báo khi đứt quãng.</item>
/// </list>
/// An toàn: không xử lý DTD / thực thể ngoài (tệp có DOCTYPE bị từ chối).
/// Trả về cùng dạng sao kê với <see cref="Mt940"/> để màn nhập sao kê dùng chung.
/// </summary>
public static class Camt053
{
    /// <param name="MessageType">camt.053 / camt.052 / camt.054.</param>
    /// <param name="Statements">Một sao kê cho mỗi tài khoản trong tệp.</param>
    public sealed record Parsed(string MessageType, string? MessageId, List<Mt940.Statement> Statements, List<string> Warnings);

    private static readonly Dictionary<string, (string Type, string Item)> Messages = new()
    {
        ["BkToCstmrStmt"] = ("camt.053", "Stmt"),
        ["BkToCstmrAcctRpt"] = ("camt.052", "Rpt"),
        ["BkToCstmrDbtCdtNtfctn"] = ("camt.054", "Ntfctn"),
    };

    /// <summary>Nội dung (phần đầu tệp) có dạng XML ISO 20022 sao kê / báo cáo / báo nợ có.</summary>
    public static bool Looks(string head)
        => head.TrimStart('﻿', ' ', '\r', '\n', '\t').StartsWith('<') && Messages.Keys.Any(k => head.Contains(k, StringComparison.Ordinal));

    public static Parsed Parse(byte[] data)
    {
        XDocument doc;
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true,
            MaxCharactersInDocument = 200_000_000,
        };
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(data), settings);
            doc = XDocument.Load(reader);
        }
        catch (XmlException e)
        {
            throw new ErpException(e.Message.Contains("DTD", StringComparison.OrdinalIgnoreCase)
                ? "Tệp XML có khai báo DTD — không nhận vì lý do an toàn."
                : $"Tệp XML sao kê bị hỏng hoặc thiếu phần cuối (dòng {e.LineNumber}, vị trí {e.LinePosition}) — tải lại tệp từ ngân hàng.");
        }
        var root = doc.Root ?? throw new ErpException("Tệp XML rỗng.");
        var msg = Messages.ContainsKey(root.Name.LocalName) ? root : root.Elements().FirstOrDefault(e => Messages.ContainsKey(e.Name.LocalName))
            ?? throw new ErpException("Tệp XML không phải sao kê ISO 20022 (camt.053 / camt.052 / camt.054: không thấy BkToCstmrStmt…).");
        var (type, itemName) = Messages[msg.Name.LocalName];
        var warnings = new List<string>();
        var items = new List<(Mt940.Statement St, DateTime? Start, int Order)>();
        var order = 0;
        var pending = 0;
        foreach (var it in Kids(msg, itemName))
        {
            var st = Item(it, ref pending);
            var start = st.OpeningDate ?? (st.Lines.Count > 0 ? st.Lines.Min(l => l.Date) : DateOf(C(it, "FrToDt", "FrDtTm")));
            items.Add((st, start, order++));
        }
        if (items.Count == 0) throw new ErpException($"Tệp {type} không có sao kê nào ({itemName}).");
        if (pending > 0) warnings.Add($"Bỏ qua {pending} giao dịch chưa ghi sổ (trạng thái chờ / thông tin) trên tệp {type}.");

        var statements = new List<Mt940.Statement>();
        foreach (var g in items.GroupBy(x => Norm(x.St.Account)))
        {
            var list = g.OrderBy(x => x.Start ?? DateTime.MaxValue).ThenBy(x => x.Order).Select(x => x.St).ToList();
            var w = new List<string>();
            for (var i = 0; i < list.Count; i++)
            {
                w.AddRange(list[i].Warnings);
                if (i > 0 && list[i - 1].Closing is decimal pc && list[i].Opening is decimal no && pc != no)
                    w.Add($"Số dư cuối ngày {Day(list[i - 1].ClosingDate)} ({Fmt(pc)}) ≠ số dư đầu ngày {Day(list[i].OpeningDate)} ({Fmt(no)}) — tệp có thể thiếu sao kê ở giữa.");
            }
            var last = list.LastOrDefault(s => s.Closing is not null);
            statements.Add(new Mt940.Statement(list[0].Account, list.Select(s => s.Currency).FirstOrDefault(c => c is not null), list[0].Opening, list[0].OpeningDate,
                last?.Closing, last?.ClosingDate, list.SelectMany(s => s.Lines).ToList(), w));
        }
        return new Parsed(type, T(msg, "GrpHdr", "MsgId"), statements, warnings);
    }

    /// <summary>Một Stmt / Rpt / Ntfctn: tài khoản, số dư, các giao dịch đã ghi sổ.</summary>
    private static Mt940.Statement Item(XElement it, ref int pending)
    {
        var id = T(it, "Id");
        var account = T(it, "Acct", "Id", "IBAN") ?? T(it, "Acct", "Id", "Othr", "Id");
        var currency = T(it, "Acct", "Ccy");
        decimal? opening = null, prcd = null, closing = null;
        DateTime? openingDate = null, prcdDate = null, closingDate = null;
        foreach (var bal in Kids(it, "Bal"))
        {
            var code = T(bal, "Tp", "CdOrPrtry", "Cd") ?? T(bal, "Tp", "CdOrPrtry", "Prtry");
            var amtEl = C(bal, "Amt");
            if (amtEl is null) continue;
            currency ??= Ccy(amtEl);
            var v = Signed(Num(amtEl.Value), T(bal, "CdtDbtInd"));
            var d = DateOf(C(bal, "Dt"));
            switch (code)
            {
                case "OPBD": opening ??= v; openingDate ??= d; break;
                case "PRCD": prcd ??= v; prcdDate ??= d; break;
                case "CLBD": closing = v; closingDate = d; break;
            }
        }
        if (opening is null && prcd is not null) { opening = prcd; openingDate = prcdDate; }

        var lines = new List<Mt940.Line>();
        var warnings = new List<string>();
        var no = 0;
        foreach (var n in Kids(it, "Ntry"))
        {
            no++;
            var label = $"Giao dịch {no}{(id is null ? "" : $" (sao kê {id})")}";
            var sts = T(n, "Sts");
            if (sts is not null && !sts.Equals("BOOK", StringComparison.OrdinalIgnoreCase)) { pending++; continue; }
            var amtEl = C(n, "Amt");
            var date = DateOf(C(n, "BookgDt")) ?? DateOf(C(n, "ValDt"));
            if (amtEl is null || date is null) { warnings.Add($"{label}: thiếu số tiền hoặc ngày — bỏ qua."); continue; }
            var ccy = Ccy(amtEl);
            currency ??= ccy;
            var ind = T(n, "CdtDbtInd");
            if (ind is not ("CRDT" or "DBIT")) { warnings.Add($"{label}: thiếu chiều Nợ / Có (CdtDbtInd) — bỏ qua."); continue; }
            var txEls = Kids(n, "NtryDtls").SelectMany(d => Kids(d, "TxDtls")).ToList();
            var txs = txEls.Select(tx => Tx(tx, ind, currency)).ToList();
            decimal amount;
            string? original = null;
            if (ccy is not null && currency is not null && ccy != currency)
            {
                // Số theo loại tiền tài khoản: AmtDtls của Ntry, không có thì cộng các TxDtls (mọi giao dịch đều có số quy đổi).
                var acct = AcctAmount(n, currency) is decimal na ? Signed(na, ind)
                    : txs.Count > 0 && txs.All(t => t.Amount is not null) ? txs.Sum(t => t.Amount!.Value) : (decimal?)null;
                if (acct is not decimal av)
                {
                    warnings.Add($"{label}: số tiền bằng {ccy}, khác loại tiền tài khoản {currency}, tệp không ghi số quy đổi theo {currency} — bỏ qua.");
                    continue;
                }
                amount = av;
                original = $"{Fmt(Num(amtEl.Value))} {ccy}";
            }
            else amount = Signed(Num(amtEl.Value), ind);
            var valueDate = DateOf(C(n, "ValDt")) ?? date.Value;
            var bankRef = Clean(T(n, "AcctSvcrRef"));
            var entryRef = Clean(T(n, "NtryRef"));
            var typeCode = TypeCode(n);
            var addtl = Flat(T(n, "AddtlNtryInf"));
            // Diễn giải ghi kèm số tiền gốc khi Ntry ghi bằng loại tiền khác, hoặc khi giao dịch quy đổi từ loại tiền khác (từng TxDtls).
            string? WithOriginal(string? d, string? orig) => orig is null ? d : d is null ? $"({orig})" : $"{d} ({orig})";

            if (txs.Count > 1 && txs.All(t => t.Amount is not null) && txs.Sum(t => t.Amount!.Value) == amount)
            {
                foreach (var t in txs)
                    lines.Add(new Mt940.Line(date.Value, valueDate, t.Amount!.Value, t.Ref ?? entryRef, t.BankRef ?? bankRef,
                        WithOriginal(t.Desc ?? addtl, t.Original), t.Party, typeCode));
                continue;
            }
            var one = txs.Count == 1 ? txs[0] : null;
            var desc = one?.Desc ?? (txs.Count > 1 ? Join(txs.Select(t => t.Desc).OfType<string>().Distinct(), "; ") ?? addtl : addtl);
            lines.Add(new Mt940.Line(date.Value, valueDate, amount, one?.Ref ?? entryRef, bankRef ?? one?.BankRef,
                WithOriginal(desc, original ?? one?.Original), one?.Party, typeCode));
        }
        if (opening is decimal o && closing is decimal c && o + lines.Sum(l => l.Amount) != c)
            warnings.Add($"Sao kê{(id is null ? "" : " " + id)}: số dư đầu {Fmt(o)} + phát sinh {Fmt(lines.Sum(l => l.Amount))} ≠ số dư cuối {Fmt(c)}.");
        return new Mt940.Statement(account, currency, opening, openingDate, closing, closingDate, lines, warnings);
    }

    /// <param name="Original">Số tiền gốc khi giao dịch ghi bằng loại tiền khác tài khoản ("1.000 EUR"), lấy số quy đổi ở AmtDtls.</param>
    private sealed record TxInfo(decimal? Amount, string? Ref, string? BankRef, string? Desc, string? Party, string? Original = null);

    private static readonly string[] AmountKinds = ["TxAmt", "CntrValAmt", "InstdAmt", "AnncdPstngAmt"];

    /// <summary>
    /// Số tiền (không dấu) theo loại tiền tài khoản trong AmtDtls của Ntry / TxDtls: TxAmt, CntrValAmt, InstdAmt, AnncdPstngAmt, PrtryAmt — phần tử đầu tiên
    /// có Amt cùng loại tiền tài khoản. Không có → null.
    /// </summary>
    private static decimal? AcctAmount(XElement holder, string currency)
    {
        var dtls = C(holder, "AmtDtls");
        if (dtls is null) return null;
        var amts = AmountKinds.Select(k => C(dtls, k, "Amt")).Concat(Kids(dtls, "PrtryAmt").Select(p => C(p, "Amt")));
        foreach (var a in amts)
            if (a is not null && Ccy(a) == currency && TryNum(a.Value) is decimal v) return v;
        return null;
    }

    private static TxInfo Tx(XElement tx, string entryInd, string? currency)
    {
        var ind = T(tx, "CdtDbtInd") ?? entryInd;
        // Số tiền của từng giao dịch: TxDtls/Amt (bản .04 trở lên) hoặc AmtDtls/TxAmt/Amt — chỉ dùng khi cùng loại tiền tài khoản.
        // Khác loại tiền: lấy số quy đổi theo loại tiền tài khoản ở AmtDtls (ghi kèm số gốc vào diễn giải).
        var amtEl = C(tx, "Amt") ?? C(tx, "AmtDtls", "TxAmt", "Amt");
        decimal? amount = null;
        string? original = null;
        if (amtEl is not null && (Ccy(amtEl) is null || currency is null || Ccy(amtEl) == currency))
            amount = TryNum(amtEl.Value) is decimal a ? Signed(a, ind) : null;
        else if (currency is not null && AcctAmount(tx, currency) is decimal conv)
        {
            amount = Signed(conv, ind);
            if (amtEl is not null && TryNum(amtEl.Value) is decimal orig) original = $"{Fmt(orig)} {Ccy(amtEl)}";
        }
        var refs = C(tx, "Refs");
        var reference = Clean(T(refs, "EndToEndId")) ?? Clean(T(refs, "TxId")) ?? Clean(T(refs, "InstrId")) ?? Clean(T(refs, "PmtInfId"));
        var bankRef = Clean(T(refs, "AcctSvcrRef"));
        var rmt = C(tx, "RmtInf");
        var desc = Join(Kids(rmt, "Ustrd").Select(u => Flat(u.Value)).OfType<string>(), " ")
                   ?? Join(Kids(rmt, "Strd").Select(s => Flat(T(s, "CdtrRefInf", "Ref")) ?? Flat(T(s, "AddtlRmtInf"))).OfType<string>(), " ")
                   ?? Flat(T(tx, "AddtlTxInf"));
        var parties = C(tx, "RltdPties");
        var party = ind == "CRDT"
            ? Name(C(parties, "Dbtr")) ?? Name(C(parties, "UltmtDbtr"))
            : Name(C(parties, "Cdtr")) ?? Name(C(parties, "UltmtCdtr"));
        return new TxInfo(amount, reference, bankRef, desc, party, original);
    }

    /// <summary>Tên bên liên quan: Nm (bản .02) hoặc Pty/Nm (bản .08 trở lên).</summary>
    private static string? Name(XElement? party) => Flat(T(party, "Nm") ?? T(party, "Pty", "Nm"));

    private static string? TypeCode(XElement n)
    {
        var dom = T(n, "BkTxCd", "Domn", "Cd");
        if (dom is not null)
            return string.Join("/", new[] { dom, T(n, "BkTxCd", "Domn", "Fmly", "Cd"), T(n, "BkTxCd", "Domn", "Fmly", "SubFmlyCd") }.Where(x => x is not null));
        var p = T(n, "BkTxCd", "Prtry", "Cd");
        return p is null ? null : p.Length > 20 ? p[..20] : p;
    }

    // ---------------------------------------------------------------- tiện ích XML (bỏ qua namespace)

    private static IEnumerable<XElement> Kids(XElement? e, string name) => e?.Elements().Where(x => x.Name.LocalName == name) ?? [];

    private static XElement? C(XElement? e, params string[] path)
    {
        foreach (var p in path)
        {
            e = Kids(e, p).FirstOrDefault();
            if (e is null) return null;
        }
        return e;
    }

    private static string? T(XElement? e, params string[] path)
    {
        var x = C(e, path);
        var v = x?.Value.Trim();
        return string.IsNullOrEmpty(v) ? null : v;
    }

    private static string? Ccy(XElement amt)
    {
        var c = amt.Attribute("Ccy")?.Value.Trim().ToUpperInvariant();
        return string.IsNullOrEmpty(c) ? null : c;
    }

    /// <summary>Ngày của phần tử chọn Dt / DtTm (lấy phần ngày yyyy-MM-dd như ghi trên tệp).</summary>
    private static DateTime? DateOf(XElement? choice)
    {
        var s = T(choice, "Dt") ?? T(choice, "DtTm") ?? (choice is not null && !choice.HasElements ? choice.Value.Trim() : null);
        if (string.IsNullOrEmpty(s) || s.Length < 10) return null;
        return DateTime.TryParseExact(s[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    /// <summary>
    /// Gộp sao kê một tài khoản từ nhiều tệp (ZIP sao kê từng ngày, có thể lẫn camt.052 trong ngày và camt.053 cuối ngày): giao dịch theo thứ tự ngày, bỏ
    /// giao dịch lặp (cùng ngày, số tiền, số tham chiếu ngân hàng) ở tệp sau; số dư đầu = tệp sớm nhất, số dư cuối = tệp muộn nhất; báo khi số dư cuối một
    /// tệp khác số dư đầu tệp kế tiếp (thiếu sao kê ngày giữa).
    /// </summary>
    public static Mt940.Statement Merge(IReadOnlyList<Mt940.Statement> parts)
    {
        if (parts.Count == 1) return parts[0];
        static DateTime Start(Mt940.Statement s) => s.OpeningDate ?? (s.Lines.Count > 0 ? s.Lines.Min(l => l.Date) : s.ClosingDate ?? DateTime.MaxValue);
        static DateTime End(Mt940.Statement s) => s.ClosingDate ?? (s.Lines.Count > 0 ? s.Lines.Max(l => l.Date) : s.OpeningDate ?? DateTime.MinValue);
        var ordered = parts.OrderBy(Start).ThenBy(End).ToList();
        var warnings = ordered.SelectMany(p => p.Warnings).Distinct().ToList();
        var seen = new HashSet<(DateTime, decimal, string)>();
        var lines = new List<Mt940.Line>();
        var dups = 0;
        foreach (var p in ordered)
            foreach (var l in p.Lines)
            {
                if (l.BankReference is { Length: > 0 } br && !seen.Add((l.Date.Date, l.Amount, br))) { dups++; continue; }
                lines.Add(l);
            }
        if (dups > 0) warnings.Add($"Bỏ {dups} giao dịch lặp giữa các tệp (cùng ngày, số tiền, số tham chiếu ngân hàng).");
        for (var i = 1; i < ordered.Count; i++)
            if (ordered[i - 1].Closing is decimal c && ordered[i].Opening is decimal o && c != o)
                warnings.Add($"Số dư cuối {Day(ordered[i - 1].ClosingDate)} ({Fmt(c)}) khác số dư đầu {Day(ordered[i].OpeningDate)} ({Fmt(o)}) — có thể thiếu sao kê ngày giữa.");
        var first = ordered[0];
        var last = ordered[^1];
        return new Mt940.Statement(first.Account ?? ordered.Select(p => p.Account).FirstOrDefault(a => a is not null),
            ordered.Select(p => p.Currency).FirstOrDefault(c => c is not null), first.Opening, first.OpeningDate, last.Closing, last.ClosingDate,
            lines.OrderBy(l => l.Date).ToList(), warnings);
    }

    /// <summary>
    /// Bỏ báo cáo trong ngày (camt.052) / báo nợ có (camt.054) khi đã có sao kê cuối ngày camt.053 phủ mọi ngày giao dịch của nó — tránh ghi trùng các
    /// giao dịch không có số tham chiếu ngân hàng (phí, lãi) khi ZIP chứa cả hai loại.
    /// </summary>
    public static List<Mt940.Statement> PreferFinal(IReadOnlyList<(string Type, Mt940.Statement Statement)> parts, List<string> warnings)
    {
        var finals = parts.Where(p => p.Type == "camt.053").Select(p => p.Statement).ToList();
        bool Covered(DateTime d) => finals.Any(f => (f.OpeningDate ?? f.Lines.Select(l => l.Date).DefaultIfEmpty(DateTime.MaxValue).Min()).Date <= d.Date
                                                  && d.Date <= (f.ClosingDate ?? f.Lines.Select(l => l.Date).DefaultIfEmpty(DateTime.MinValue).Max()).Date);
        var keep = new List<Mt940.Statement>();
        foreach (var (type, st) in parts)
        {
            var days = st.Lines.Select(l => l.Date.Date).Concat(st.ClosingDate is DateTime c ? [c.Date] : []).Distinct().ToList();
            if (type != "camt.053" && finals.Count > 0 && days.Count > 0 && days.All(Covered))
            {
                warnings.Add($"Bỏ {type} ngày {string.Join(", ", days.Order().Select(d => Day(d)))} — đã có sao kê cuối ngày camt.053.");
                continue;
            }
            keep.Add(st);
        }
        return keep;
    }

    private static decimal? TryNum(string s)
        => decimal.TryParse(s.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static decimal Num(string s) => TryNum(s) ?? throw new ErpException($"Số tiền \"{s.Trim()}\" trên tệp XML không đọc được.");

    private static decimal Signed(decimal v, string? ind) => ind == "DBIT" ? -v : v;

    private static string? Clean(string? s)
        => string.IsNullOrWhiteSpace(s) || s.Trim().Equals("NOTPROVIDED", StringComparison.OrdinalIgnoreCase) || s.Trim().Equals("NONREF", StringComparison.OrdinalIgnoreCase)
            ? null : s.Trim();

    private static string? Flat(string? s)
    {
        if (s is null) return null;
        var t = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ").Trim();
        return t.Length == 0 ? null : t;
    }

    private static string? Join(IEnumerable<string> parts, string sep)
    {
        var s = string.Join(sep, parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        return s.Length == 0 ? null : s;
    }

    private static string Norm(string? account) => new((account ?? "").Where(char.IsLetterOrDigit).ToArray());

    private static string Day(DateTime? d) => d?.ToString("dd'/'MM'/'yyyy", CultureInfo.InvariantCulture) ?? "?";

    private static string Fmt(decimal v) => v.ToString("#,0.##", CultureInfo.GetCultureInfo("vi-VN"));
}

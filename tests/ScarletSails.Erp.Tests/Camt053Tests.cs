using System.Text;
using ScarletSails.Erp.Api.Domain;
using ScarletSails.Erp.Api.Infrastructure;
using Xunit;

namespace ScarletSails.Erp.Tests;

/// <summary>Sao kê ISO 20022 XML (camt.053 / .052 / .054): số dư, giao dịch đã ghi sổ, tách giao dịch gộp, nhiều ngày / nhiều tài khoản, an toàn XML.</summary>
public class Camt053Tests
{
    // camt.053.001.08: hai Stmt (hai ngày) cùng tài khoản, tên đối tác dạng Pty/Nm, trạng thái Sts/Cd.
    private const string V08 = """
        <?xml version="1.0" encoding="UTF-8"?>
        <Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.053.001.08">
          <BkToCstmrStmt>
            <GrpHdr><MsgId>MSG-0302</MsgId><CreDtTm>2026-03-03T06:00:00+07:00</CreDtTm></GrpHdr>
            <Stmt>
              <Id>STMT-0302</Id>
              <Acct><Id><Othr><Id>0011000999888</Id></Othr></Id><Ccy>VND</Ccy></Acct>
              <Bal><Tp><CdOrPrtry><Cd>OPBD</Cd></CdOrPrtry></Tp><Amt Ccy="VND">110989000</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>2026-03-02</Dt></Dt></Bal>
              <Bal><Tp><CdOrPrtry><Cd>CLBD</Cd></CdOrPrtry></Tp><Amt Ccy="VND">104989000</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>2026-03-02</Dt></Dt></Bal>
              <Ntry>
                <NtryRef>1</NtryRef><Amt Ccy="VND">6000000</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts>
                <BookgDt><Dt>2026-03-02</Dt></BookgDt><ValDt><Dt>2026-03-02</Dt></ValDt><AcctSvcrRef>FT2606100</AcctSvcrRef>
                <BkTxCd><Domn><Cd>PMNT</Cd><Fmly><Cd>ICDT</Cd><SubFmlyCd>SALA</SubFmlyCd></Fmly></Domn></BkTxCd>
                <NtryDtls>
                  <TxDtls><Refs><EndToEndId>LUONG-01</EndToEndId></Refs><Amt Ccy="VND">3500000</Amt><CdtDbtInd>DBIT</CdtDbtInd>
                    <RltdPties><Cdtr><Pty><Nm>NGUYEN VAN A</Nm></Pty></Cdtr></RltdPties><RmtInf><Ustrd>TRA LUONG T02</Ustrd></RmtInf></TxDtls>
                  <TxDtls><Refs><EndToEndId>LUONG-02</EndToEndId></Refs><Amt Ccy="VND">2500000</Amt><CdtDbtInd>DBIT</CdtDbtInd>
                    <RltdPties><Cdtr><Pty><Nm>TRAN THI B</Nm></Pty></Cdtr></RltdPties><RmtInf><Ustrd>TRA LUONG T02</Ustrd></RmtInf></TxDtls>
                </NtryDtls>
              </Ntry>
              <Ntry>
                <Amt Ccy="VND">700000</Amt><CdtDbtInd>CRDT</CdtDbtInd><Sts><Cd>PDNG</Cd></Sts><BookgDt><Dt>2026-03-02</Dt></BookgDt>
              </Ntry>
            </Stmt>
            <Stmt>
              <Id>STMT-0301</Id>
              <Acct><Id><Othr><Id>0011000999888</Id></Othr></Id><Ccy>VND</Ccy></Acct>
              <Bal><Tp><CdOrPrtry><Cd>OPBD</Cd></CdOrPrtry></Tp><Amt Ccy="VND">100000000</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>2026-03-01</Dt></Dt></Bal>
              <Bal><Tp><CdOrPrtry><Cd>CLBD</Cd></CdOrPrtry></Tp><Amt Ccy="VND">110989000</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>2026-03-01</Dt></Dt></Bal>
              <Ntry>
                <Amt Ccy="VND">11000000</Amt><CdtDbtInd>CRDT</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts>
                <BookgDt><DtTm>2026-03-01T09:15:00+07:00</DtTm></BookgDt><ValDt><Dt>2026-03-01</Dt></ValDt><AcctSvcrRef>FT26060001</AcctSvcrRef>
                <NtryDtls><TxDtls>
                  <Refs><EndToEndId>NOTPROVIDED</EndToEndId></Refs>
                  <RltdPties><Dbtr><Pty><Nm>CONG TY A</Nm></Pty></Dbtr><Cdtr><Pty><Nm>DON VI THU</Nm></Pty></Cdtr></RltdPties>
                  <RmtInf><Ustrd>THANH TOAN</Ustrd><Ustrd>HD 0000123</Ustrd></RmtInf>
                </TxDtls></NtryDtls>
              </Ntry>
              <Ntry>
                <Amt Ccy="VND">11000</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts><BookgDt><Dt>2026-03-01</Dt></BookgDt>
                <AddtlNtryInf>PHI CHUYEN TIEN</AddtlNtryInf>
              </Ntry>
            </Stmt>
          </BkToCstmrStmt>
        </Document>
        """;

    private static Camt053.Parsed Parse(string xml) => Camt053.Parse(Encoding.UTF8.GetBytes(xml));

    [Fact]
    public void Parses_days_of_one_account_in_date_order()
    {
        Assert.True(Camt053.Looks(V08));
        var r = Parse(V08);
        Assert.Equal("camt.053", r.MessageType);
        Assert.Equal("MSG-0302", r.MessageId);
        Assert.Contains(r.Warnings, w => w.Contains("1 giao dịch chưa ghi sổ"));
        var st = Assert.Single(r.Statements);
        Assert.Equal("0011000999888", st.Account);
        Assert.Equal("VND", st.Currency);
        Assert.Equal(100_000_000, st.Opening);
        Assert.Equal(new DateTime(2026, 3, 1), st.OpeningDate);
        Assert.Equal(104_989_000, st.Closing);
        Assert.Equal(new DateTime(2026, 3, 2), st.ClosingDate);
        Assert.Empty(st.Warnings);
        Assert.Equal([11_000_000m, -11_000m, -3_500_000m, -2_500_000m], st.Lines.Select(l => l.Amount));

        var a = st.Lines[0];
        Assert.Equal(new DateTime(2026, 3, 1), a.Date);
        Assert.Equal("FT26060001", a.BankReference);
        Assert.Null(a.Reference);                              // NOTPROVIDED bỏ
        Assert.Equal("THANH TOAN HD 0000123", a.Description);
        Assert.Equal("CONG TY A", a.Counterparty);             // tiền vào: bên trả (Dbtr)

        Assert.Equal("PHI CHUYEN TIEN", st.Lines[1].Description);
        Assert.Null(st.Lines[1].Counterparty);

        var s1 = st.Lines[2];                                  // giao dịch gộp chuyển lương → tách theo TxDtls
        Assert.Equal("LUONG-01", s1.Reference);
        Assert.Equal("FT2606100", s1.BankReference);
        Assert.Equal("NGUYEN VAN A", s1.Counterparty);         // tiền ra: bên nhận (Cdtr)
        Assert.Equal("TRA LUONG T02", s1.Description);
        Assert.Equal("PMNT/ICDT/SALA", s1.TypeCode);
        Assert.Equal("TRAN THI B", st.Lines[3].Counterparty);
    }

    // camt.053.001.02: Sts là chữ, tên Dbtr/Nm, số tiền giao dịch ở AmtDtls/TxAmt/Amt; số dư đầu là PRCD; tổng TxDtls lệch số Ntry → không tách.
    private const string V02 = """
        <Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.053.001.02"><BkToCstmrStmt><GrpHdr><MsgId>M2</MsgId></GrpHdr>
          <Stmt><Id>S1</Id><Acct><Id><IBAN>VN12 0011 0009 9988 8</IBAN></Id></Acct>
            <Bal><Tp><CdOrPrtry><Cd>PRCD</Cd></CdOrPrtry></Tp><Amt Ccy="USD">1000.50</Amt><CdtDbtInd>DBIT</CdtDbtInd><Dt><Dt>2026-04-01</Dt></Dt></Bal>
            <Bal><Tp><CdOrPrtry><Cd>CLBD</Cd></CdOrPrtry></Tp><Amt Ccy="USD">0.50</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>2026-04-02</Dt></Dt></Bal>
            <Ntry><Amt Ccy="USD">1001.00</Amt><CdtDbtInd>CRDT</CdtDbtInd><RvslInd>false</RvslInd><Sts>BOOK</Sts>
              <ValDt><Dt>2026-04-02</Dt></ValDt><NtryRef>REF9</NtryRef><AddtlNtryInf>THU GOP</AddtlNtryInf>
              <NtryDtls>
                <TxDtls><AmtDtls><TxAmt><Amt Ccy="USD">600.00</Amt></TxAmt></AmtDtls><RltdPties><Dbtr><Nm>BUYER ONE</Nm></Dbtr></RltdPties>
                  <RmtInf><Strd><CdtrRefInf><Ref>INV-1</Ref></CdtrRefInf></Strd></RmtInf></TxDtls>
                <TxDtls><AmtDtls><TxAmt><Amt Ccy="USD">400.00</Amt></TxAmt></AmtDtls><RltdPties><Dbtr><Nm>BUYER TWO</Nm></Dbtr></RltdPties>
                  <RmtInf><Strd><CdtrRefInf><Ref>INV-2</Ref></CdtrRefInf></Strd></RmtInf></TxDtls>
              </NtryDtls></Ntry>
          </Stmt></BkToCstmrStmt></Document>
        """;

    [Fact]
    public void Old_version_prcd_opening_and_unsplit_batch()
    {
        var st = Assert.Single(Parse(V02).Statements);
        Assert.Equal("VN12 0011 0009 9988 8", st.Account);
        Assert.Equal("USD", st.Currency);                       // không có Acct/Ccy → lấy từ số dư
        Assert.Equal(-1000.50m, st.Opening);
        Assert.Equal(0.50m, st.Closing);
        var l = Assert.Single(st.Lines);                         // 600 + 400 ≠ 1001 → một dòng
        Assert.Equal(1001m, l.Amount);
        Assert.Equal(new DateTime(2026, 4, 2), l.Date);          // không có BookgDt → ValDt
        Assert.Equal("REF9", l.Reference);
        Assert.Equal("INV-1; INV-2", l.Description);
        Assert.Null(l.Counterparty);
        Assert.Empty(st.Warnings);

        var split = Parse(V02.Replace("<Amt Ccy=\"USD\">1001.00</Amt>", "<Amt Ccy=\"USD\">1000.00</Amt>")).Statements[0];
        Assert.Equal([600m, 400m], split.Lines.Select(x => x.Amount));
        Assert.Equal(["BUYER ONE", "BUYER TWO"], split.Lines.Select(x => x.Counterparty));
        Assert.Contains(split.Warnings, w => w.Contains("≠ số dư cuối"));
    }

    [Fact]
    public void Several_accounts_and_gaps()
    {
        // Chuẩn hoá xuống dòng: tệp nguồn có thể CRLF hoặc LF tuỳ cách checkout.
        var two = V08.ReplaceLineEndings("\n").Replace("<Id>STMT-0301</Id>\n      <Acct><Id><Othr><Id>0011000999888</Id>", "<Id>STMT-0301</Id>\n      <Acct><Id><Othr><Id>0099000777</Id>");
        Assert.NotEqual(V08, two);
        var r = Parse(two);
        Assert.Equal(2, r.Statements.Count);
        Assert.Equal(["0011000999888", "0099000777"], r.Statements.Select(s => s.Account));

        // Ngày 01/03 đóng 110.989.000 nhưng ngày 02/03 mở 111.000.000 → cảnh báo đứt quãng (và lệch trong ngày 02/03).
        var gap = Parse(V08.Replace("<Amt Ccy=\"VND\">110989000</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>2026-03-02</Dt>",
            "<Amt Ccy=\"VND\">111000000</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>2026-03-02</Dt>"));
        Assert.Contains(gap.Statements[0].Warnings, w => w.Contains("thiếu sao kê ở giữa"));
    }

    [Fact]
    public void Notification_and_report_variants()
    {
        var ntf = """
            <Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.054.001.08"><BkToCstmrDbtCdtNtfctn><GrpHdr><MsgId>N1</MsgId></GrpHdr>
              <Ntfctn><Id>N1</Id><Acct><Id><Othr><Id>0011000999888</Id></Othr></Id><Ccy>VND</Ccy></Acct>
                <Ntry><Amt Ccy="VND">250000</Amt><CdtDbtInd>CRDT</CdtDbtInd><Sts><Cd>BOOK</Cd></Sts><BookgDt><Dt>2026-05-05</Dt></BookgDt>
                  <NtryDtls><TxDtls><RmtInf><Ustrd>HOAN PHI</Ustrd></RmtInf></TxDtls></NtryDtls></Ntry>
              </Ntfctn></BkToCstmrDbtCdtNtfctn></Document>
            """;
        var r = Parse(ntf);
        Assert.Equal("camt.054", r.MessageType);
        var st = Assert.Single(r.Statements);
        Assert.Null(st.Opening);
        Assert.Equal("HOAN PHI", Assert.Single(st.Lines).Description);
        Assert.Equal("camt.052", Parse(ntf.Replace("BkToCstmrDbtCdtNtfctn", "BkToCstmrAcctRpt").Replace("Ntfctn>", "Rpt>")).MessageType);
    }

    [Fact]
    public void Rejects_dtd_and_other_xml()
    {
        var evil = "<?xml version=\"1.0\"?><!DOCTYPE d [<!ENTITY x SYSTEM \"file:///c:/windows/win.ini\">]><Document><BkToCstmrStmt>&x;</BkToCstmrStmt></Document>";
        Assert.True(Camt053.Looks(evil));
        Assert.Contains("DTD", Assert.Throws<ErpException>(() => Parse(evil)).Message);
        Assert.False(Camt053.Looks(":20:STMT\n:61:2603010301C1,NTRF"));
        Assert.False(Camt053.Looks("<Document><CstmrCdtTrfInitn/></Document>"));
        Assert.Throws<ErpException>(() => Parse("<Document><CstmrCdtTrfInitn/></Document>"));
        Assert.Throws<ErpException>(() => Parse("<Document><BkToCstmrStmt><GrpHdr/></BkToCstmrStmt></Document>"));   // không có Stmt
        Assert.Throws<ErpException>(() => Parse("<Document><BkToCstmrStmt>"));                                          // XML hỏng
    }
    private static Mt940.Line L(int day, decimal amount, string? bankRef)
        => new(new DateTime(2026, 5, day), new DateTime(2026, 5, day), amount, null, bankRef, "x", null, null);

    private static Mt940.Statement S(int day, decimal open, decimal close, params Mt940.Line[] lines)
        => new("0011000999", "VND", open, new DateTime(2026, 5, day), close, new DateTime(2026, 5, day), [.. lines], []);

    [Fact]
    public void Merge_daily_statements_orders_days_and_keeps_first_opening_last_closing()
    {
        // Tệp trong ZIP không theo thứ tự ngày.
        var m = Camt053.Merge([S(3, 1_300, 1_100, L(3, -200, "B3")), S(1, 1_000, 1_500, L(1, 500, "B1")), S(2, 1_500, 1_300, L(2, -200, "B2"))]);
        Assert.Equal(1_000, m.Opening);
        Assert.Equal(new DateTime(2026, 5, 1), m.OpeningDate);
        Assert.Equal(1_100, m.Closing);
        Assert.Equal(new DateTime(2026, 5, 3), m.ClosingDate);
        Assert.Equal(new[] { "B1", "B2", "B3" }, m.Lines.Select(l => l.BankReference));
        Assert.Empty(m.Warnings);
    }

    [Fact]
    public void Merge_drops_repeated_transactions_and_warns_about_gaps()
    {
        // camt.052 trong ngày 01 + camt.053 cuối ngày 01 lặp giao dịch B1; thiếu sao kê ngày 02 (số dư không nối).
        var intraday = S(1, 1_000, 1_500, L(1, 500, "B1"));
        var day1 = S(1, 1_000, 1_400, L(1, 500, "B1"), L(1, -100, "B1b"), L(1, -50, null), L(1, -50, null));
        var day3 = S(3, 1_300, 1_100, L(3, -200, "B3"));
        var m = Camt053.Merge([day1, intraday, day3]);
        Assert.Equal(5, m.Lines.Count);                     // không có tham chiếu ngân hàng thì giữ (hai dòng −50)
        Assert.Contains(m.Warnings, w => w.Contains("Bỏ 1 giao dịch lặp"));
        Assert.Contains(m.Warnings, w => w.Contains("Số dư cuối") && w.Contains("thiếu sao kê"));
        Assert.Same(day1, Camt053.Merge([day1]));
    }
    [Fact]
    public void Intraday_report_is_dropped_when_end_of_day_statement_covers_it()
    {
        var w = new List<string>();
        var intraday = new Mt940.Statement("0011000999", "VND", null, null, 1_450, new DateTime(2026, 5, 1), [L(1, 500, "B1"), L(1, -50, null)], []);
        var later = new Mt940.Statement("0011000999", "VND", null, null, null, null, [L(4, 70, "B4")], []);
        var kept = Camt053.PreferFinal([("camt.052", intraday), ("camt.053", S(1, 1_000, 1_450, L(1, 500, "B1"), L(1, -50, null))), ("camt.052", later)], w);
        Assert.Equal(2, kept.Count);                                  // camt.053 ngày 01 + camt.052 ngày 04 (chưa có sao kê cuối ngày)
        Assert.Equal(new[] { "B1", null }, kept[0].Lines.Select(l => l.BankReference));
        Assert.Equal("Bỏ camt.052 ngày 01/05/2026 — đã có sao kê cuối ngày camt.053.", Assert.Single(w));
        Assert.Equal(3, Camt053.PreferFinal([("camt.052", intraday), ("camt.054", later), ("camt.052", later)], w).Count);   // không có camt.053: giữ hết
    }

    // Tài khoản USD: Ntry ghi số EUR (số gốc) kèm số quy đổi USD ở AmtDtls; Ntry gộp hai TxDtls EUR mỗi cái có CntrValAmt USD; Ntry JPY không có số quy đổi.
    private const string Fx = """
        <?xml version="1.0" encoding="UTF-8"?>
        <Document xmlns="urn:iso:std:iso:20022:tech:xsd:camt.053.001.02">
          <BkToCstmrStmt>
            <GrpHdr><MsgId>FX-1</MsgId></GrpHdr>
            <Stmt>
              <Id>FX-0305</Id>
              <Acct><Id><Othr><Id>0071000123456</Id></Othr></Id><Ccy>USD</Ccy></Acct>
              <Bal><Tp><CdOrPrtry><Cd>OPBD</Cd></CdOrPrtry></Tp><Amt Ccy="USD">5000.00</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>2026-03-05</Dt></Dt></Bal>
              <Bal><Tp><CdOrPrtry><Cd>CLBD</Cd></CdOrPrtry></Tp><Amt Ccy="USD">5867.50</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>2026-03-05</Dt></Dt></Bal>
              <Ntry>
                <Amt Ccy="EUR">1000.00</Amt><CdtDbtInd>CRDT</CdtDbtInd><Sts>BOOK</Sts><BookgDt><Dt>2026-03-05</Dt></BookgDt><AcctSvcrRef>FX01</AcctSvcrRef>
                <AmtDtls>
                  <InstdAmt><Amt Ccy="EUR">1000.00</Amt></InstdAmt>
                  <TxAmt><Amt Ccy="USD">1085.00</Amt><CcyXchg><SrcCcy>EUR</SrcCcy><TrgtCcy>USD</TrgtCcy><XchgRate>1.085</XchgRate></CcyXchg></TxAmt>
                </AmtDtls>
                <NtryDtls><TxDtls><RltdPties><Dbtr><Nm>EURO BUYER GMBH</Nm></Dbtr></RltdPties><RmtInf><Ustrd>INV 77</Ustrd></RmtInf></TxDtls></NtryDtls>
              </Ntry>
              <Ntry>
                <Amt Ccy="USD">217.50</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts>BOOK</Sts><BookgDt><Dt>2026-03-05</Dt></BookgDt><AcctSvcrRef>FX02</AcctSvcrRef>
                <NtryDtls>
                  <TxDtls><Amt Ccy="EUR">100.00</Amt><AmtDtls><CntrValAmt><Amt Ccy="USD">108.75</Amt></CntrValAmt></AmtDtls>
                    <RltdPties><Cdtr><Nm>SUPPLIER ONE</Nm></Cdtr></RltdPties><RmtInf><Ustrd>PO 1</Ustrd></RmtInf></TxDtls>
                  <TxDtls><Amt Ccy="EUR">100.00</Amt><AmtDtls><CntrValAmt><Amt Ccy="USD">108.75</Amt></CntrValAmt></AmtDtls>
                    <RltdPties><Cdtr><Nm>SUPPLIER TWO</Nm></Cdtr></RltdPties><RmtInf><Ustrd>PO 2</Ustrd></RmtInf></TxDtls>
                </NtryDtls>
              </Ntry>
              <Ntry>
                <Amt Ccy="JPY">5000</Amt><CdtDbtInd>DBIT</CdtDbtInd><Sts>BOOK</Sts><BookgDt><Dt>2026-03-05</Dt></BookgDt>
              </Ntry>
            </Stmt>
          </BkToCstmrStmt>
        </Document>
        """;

    [Fact]
    public void Other_currency_amount_uses_account_currency_from_amount_details()
    {
        var st = Assert.Single(Parse(Fx).Statements);
        Assert.Equal("USD", st.Currency);
        Assert.Equal([1085m, -108.75m, -108.75m], st.Lines.Select(l => l.Amount));
        Assert.Equal("INV 77 (1.000 EUR)", st.Lines[0].Description);      // số gốc ghi kèm diễn giải
        Assert.Equal("EURO BUYER GMBH", st.Lines[0].Counterparty);
        Assert.Equal(["PO 1 (100 EUR)", "PO 2 (100 EUR)"], st.Lines.Skip(1).Select(l => l.Description));
        Assert.Equal(["SUPPLIER ONE", "SUPPLIER TWO"], st.Lines.Skip(1).Select(l => l.Counterparty));
        // Không có số quy đổi → bỏ qua + cảnh báo; số dư đầu + phát sinh = số dư cuối (5000 + 1085 − 217,5 = 5867,5).
        var w = Assert.Single(st.Warnings);
        Assert.Contains("bằng JPY", w);
        Assert.Contains("không ghi số quy đổi theo USD", w);

        // Ntry ngoại tệ không có AmtDtls nhưng mọi TxDtls có số quy đổi → cộng các TxDtls.
        var summed = Parse(Fx.Replace("<Amt Ccy=\"USD\">217.50</Amt>", "<Amt Ccy=\"EUR\">200.00</Amt>")).Statements[0];
        Assert.Equal([1085m, -108.75m, -108.75m], summed.Lines.Select(l => l.Amount));
    }
}

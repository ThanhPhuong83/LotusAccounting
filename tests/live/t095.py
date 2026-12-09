import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state095.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None):
    headers = dict(H)
    data = None
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\n"
                "Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + content + f"\r\n--{boundary}--\r\n".encode()
        headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()



def imp(kind, content, apply=True):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false", files=(f"{kind}.xlsx", content))


def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    with urllib.request.urlopen(req) as r:
        return r.status, r.read()

H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]

# Thử live C2: nhập sao kê ngân hàng XML ISO 20022 camt.053 (kèm camt.054), cùng màn đối chiếu ngân hàng như MT940.
# Dọn: xoá dữ liệu công ty thử, KHÔNG xoá audit_log.


def stmt(sid, acct, day, opening, closing, entries, ccy="VND"):
    return (f"<Stmt><Id>{sid}</Id><Acct><Id><Othr><Id>{acct}</Id></Othr></Id><Ccy>{ccy}</Ccy></Acct>"
            f"<Bal><Tp><CdOrPrtry><Cd>OPBD</Cd></CdOrPrtry></Tp><Amt Ccy=\"{ccy}\">{opening}</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>{day}</Dt></Dt></Bal>"
            f"<Bal><Tp><CdOrPrtry><Cd>CLBD</Cd></CdOrPrtry></Tp><Amt Ccy=\"{ccy}\">{closing}</Amt><CdtDbtInd>CRDT</CdtDbtInd><Dt><Dt>{day}</Dt></Dt></Bal>"
            + "".join(entries) + "</Stmt>")


def ntry(amount, ind, day, ref=None, tx="", info=None, sts="BOOK", ccy="VND"):
    return (f"<Ntry><Amt Ccy=\"{ccy}\">{amount}</Amt><CdtDbtInd>{ind}</CdtDbtInd><Sts><Cd>{sts}</Cd></Sts><BookgDt><Dt>{day}</Dt></BookgDt>"
            + (f"<AcctSvcrRef>{ref}</AcctSvcrRef>" if ref else "") + (f"<AddtlNtryInf>{info}</AddtlNtryInf>" if info else "")
            + (f"<NtryDtls>{tx}</NtryDtls>" if tx else "") + "</Ntry>")


def txd(text, party=None, side="Dbtr", e2e=None, amount=None, ind=None):
    return ("<TxDtls>" + (f"<Refs><EndToEndId>{e2e}</EndToEndId></Refs>" if e2e else "")
            + (f"<Amt Ccy=\"VND\">{amount}</Amt><CdtDbtInd>{ind}</CdtDbtInd>" if amount else "")
            + (f"<RltdPties><{side}><Pty><Nm>{party}</Nm></Pty></{side}></RltdPties>" if party else "")
            + f"<RmtInf><Ustrd>{text}</Ustrd></RmtInf></TxDtls>")


def doc(*stmts, kind="camt.053.001.08", root="BkToCstmrStmt"):
    return (f"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Document xmlns=\"urn:iso:std:iso:20022:tech:xsd:{kind}\"><{root}>"
            f"<GrpHdr><MsgId>T095</MsgId><CreDtTm>2026-03-03T06:00:00</CreDtTm></GrpHdr>" + "".join(stmts) + f"</{root}></Document>")


ACC = "0011000999888"
DAY1 = stmt("S0301", ACC, "2026-03-01", 100000000, 110989000, [
    ntry(11000000, "CRDT", "2026-03-01", "FT26060001", txd("THANH TOAN HD 0000123", "CONG TY A", "Dbtr", "NOTPROVIDED")),
    ntry(11000, "DBIT", "2026-03-01", None, "", "PHI CHUYEN TIEN"),
])
DAY2 = stmt("S0302", ACC, "2026-03-02", 110989000, 104989000, [
    ntry(6000000, "DBIT", "2026-03-02", "FT2606100",
         txd("TRA LUONG T02", "NGUYEN VAN A", "Cdtr", "LUONG-01", 3500000, "DBIT") + txd("TRA LUONG T02", "TRAN THI B", "Cdtr", "LUONG-02", 2500000, "DBIT")),
    ntry(700000, "CRDT", "2026-03-02", None, txd("CHO XU LY"), sts="PDNG"),
])
CAMT = doc(DAY2, DAY1)          # ngày 02 đứng trước trong tệp — phần mềm tự xếp theo ngày


def up(bank, content, name, expect=200):
    return call("POST", f"/bank-statements/import?bankAccountId={bank}", files=(name, content.encode("utf-8")), expect=expect)


def bankv(t, date, amount, account, bank, partner=None):
    line = {"debit_account": account if t == "BN" else "1121", "credit_account": account if t == "BC" else "1121", "amount": amount, "description": "x", "partner_id": partner}
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_date": date, "description": "x", "currency": "VND", "exchange_rate": 1, "partner_id": partner,
                                      "bank_account_id": bank, "header_account": "1121", "post": True, "lines": [line]})["id"]


def lines_of(sid):
    return sql(f"select string_agg(txn_date||'|'||amount::bigint||'|'||coalesce(reference,'-')||'|'||coalesce(counterparty,'-')||'|'||coalesce(description,'-')"
               f"||'|'||(voucher_id is not null), ' # ' order by line_no) from bank_statement_lines where statement_id = {sid}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T095", "name": "Don vi thu sao ke camt053", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng"], [["KH01", "Cong ty A", "x"]]))
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"],
                              [["VCB", ACC, "Vietcombank", "1121", "VND"], ["VCB-USD", "0011000777", "Vietcombank", "1122", "USD"],
                               ["BIDV", "21510000555", "BIDV", "1121", "VND"]]))
    BK = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from bank_accounts where company_id = {cid}").splitlines())}
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1121", 100_000_000, ""], ["4111", "", 100_000_000]]))
    bankv("BC", "2026-03-01", 11_000_000, "131", BK["VCB"], kh)
    bankv("BN", "2026-03-01", 11_000, "6427", BK["VCB"])

    # 1) Chặn: sai loại tiền, DTD, XML khác, XML hỏng.
    up(BK["VCB-USD"], CAMT, "VCB_0302.xml", expect=400)
    r = up(BK["VCB"], "<?xml version=\"1.0\"?><!DOCTYPE d [<!ENTITY x SYSTEM \"file:///c:/windows/win.ini\">]><Document><BkToCstmrStmt>&x;</BkToCstmrStmt></Document>",
           "xxe.xml", expect=400)
    up(BK["VCB"], "<Document><CstmrCdtTrfInitn><GrpHdr/></CstmrCdtTrfInitn></Document>", "pain001.xml", expect=400)
    up(BK["VCB"], "<Document><BkToCstmrStmt><Stmt>", "hong.xml", expect=400)

    # 2) Nhập camt.053 hai ngày.
    r = up(BK["VCB"], CAMT, "VCB_0302.xml")
    check(r["format"] == "camt.053" and r["lines"] == 4 and r["matched"] == 2 and r["opening"] == 100_000_000 and r["closing"] == 104_989_000
          and r["from"].startswith("2026-03-01") and r["to"].startswith("2026-03-02"),
          f"camt.053 hai ngày: 4 giao dịch (tách chuyển lương), tự khớp 2, số dư đầu 100 tr / cuối 104.989.000 ({r})")
    check(len(r["warnings"]) == 1 and "chưa ghi sổ" in r["warnings"][0], f"cảnh báo bỏ 1 giao dịch chờ xử lý ({r['warnings']})")
    sid = r["id"]
    ln = lines_of(sid)
    check(ln == "2026-03-01|11000000|FT26060001|CONG TY A|THANH TOAN HD 0000123|true # 2026-03-01|-11000|-|-|PHI CHUYEN TIEN|true # "
                "2026-03-02|-3500000|FT2606100|NGUYEN VAN A|TRA LUONG T02|false # 2026-03-02|-2500000|FT2606100|TRAN THI B|TRA LUONG T02|false",
          f"dòng sao kê: ngày ghi sổ, số tiền có dấu, tham chiếu ngân hàng, đối tác, diễn giải ({ln})")
    check(sql(f"select file_name from bank_statements where id = {sid}") == "VCB_0302.xml", "lưu tên tệp")
    up(BK["VCB"], CAMT, "VCB_0302_lan2.xml", expect=409)

    # 3) Ghi sổ chi lương rồi đối chiếu.
    d = call("GET", f"/bank-statements/{sid}")
    check(json.dumps(d, ensure_ascii=False).count("TRAN THI B") >= 1, "chi tiết sao kê có đối tác")
    check("import" in sql(f"select string_agg(action, ' ') from audit_log where company_id = {cid} and entity = 'bank-statement'"), "nhật ký nhập sao kê")

    # 4) Tệp nhiều tài khoản: chọn đúng tài khoản đang nhập; không có thì báo.
    multi = doc(stmt("B1", "21510000555", "2026-03-05", 50000000, 52000000, [ntry(2000000, "CRDT", "2026-03-05", "BIDV001", txd("THU TIEN", "KHACH LE"))]),
                stmt("V9", ACC, "2026-03-05", 104989000, 104989000, []))
    r2 = up(BK["BIDV"], multi, "nhieu_tk.xml")
    check(r2["lines"] == 1 and r2["opening"] == 50_000_000 and r2["closing"] == 52_000_000 and r2["warnings"] == [],
          f"tệp 2 tài khoản: lấy đúng sao kê BIDV ({r2})")
    up(BK["VCB-USD"], multi.replace('Ccy="VND"', 'Ccy="USD"').replace("<Ccy>VND</Ccy>", "<Ccy>USD</Ccy>"), "nhieu_tk_usd.xml", expect=400)

    # 5) Số dư lệch → cảnh báo; tài khoản khác → cảnh báo.
    bad = doc(stmt("X1", "0099999999", "2026-03-10", 1000, 2000, [ntry(500, "CRDT", "2026-03-10", "X1", txd("THU KHAC"))]))
    r3 = up(BK["VCB"], bad, "lech.xml")
    check(any("≠ số dư cuối" in w for w in r3["warnings"]) and any("0099999999" in w for w in r3["warnings"]), f"lệch số dư + khác tài khoản → cảnh báo ({r3['warnings']})")

    # 6) camt.054 (báo có): không có số dư.
    ntf = doc("<Ntfctn><Id>N1</Id><Acct><Id><Othr><Id>" + ACC + "</Id></Othr></Id><Ccy>VND</Ccy></Acct>"
              + ntry(250000, "CRDT", "2026-03-12", "FT2607100", txd("HOAN PHI", "NGAN HANG")) + "</Ntfctn>",
              kind="camt.054.001.08", root="BkToCstmrDbtCdtNtfctn")
    r4 = up(BK["VCB"], ntf, "bao_co.xml")
    check(r4["format"] == "camt.054" and r4["lines"] == 1 and r4["opening"] is None and r4["closing"] is None, f"camt.054 báo có ({r4})")
    print("ALL OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        # Không xoá audit_log (giữ dấu vết).
        print(sql(f"delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)

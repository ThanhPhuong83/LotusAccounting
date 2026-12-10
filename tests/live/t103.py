import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid, zipfile
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state103.json")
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


def zipb(entries):
    b = io.BytesIO()
    with zipfile.ZipFile(b, "w", zipfile.ZIP_DEFLATED) as z:
        for name, content in entries:
            z.writestr(name, content if isinstance(content, bytes) else content.encode("utf-8"))
    return b.getvalue()


def upz(bank, content, name, expect=200):
    return call("POST", f"/bank-statements/import?bankAccountId={bank}", files=(name, content), expect=expect)


DAY3 = stmt("S0303", ACC, "2026-03-03", 104989000, 104489000, [ntry(500000, "DBIT", "2026-03-03", "FT26062001", txd("TRA NCC", "CONG TY B", "Cdtr"))])
# Báo cáo trong ngày 01 (camt.052): cùng giao dịch ngày 01 — có sao kê cuối ngày thì bỏ.
INTRA1 = doc("<Rpt>" + DAY1[len("<Stmt>"):-len("</Stmt>")] + "</Rpt>", kind="camt.052.001.08", root="BkToCstmrAcctRpt")
OTHER = doc(stmt("B1", "21510000555", "2026-03-02", 50000000, 52000000, [ntry(2000000, "CRDT", "2026-03-02", "BIDV001", txd("THU TIEN", "KHACH LE"))]))

if step == "run":
    cid = call("POST", "/companies", {"code": "T103", "name": "Don vi thu sao ke camt ZIP", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng"], [["KH01", "Cong ty A", "x"]]))
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"],
                              [["VCB", ACC, "Vietcombank", "1121", "VND"], ["BIDV", "21510000555", "BIDV", "1121", "VND"], ["TCB", "19033333333", "Techcombank", "1121", "VND"]]))
    BK = {k: int(v) for k, v in (x.split("|") for x in sql(f"select code||'|'||id from bank_accounts where company_id = {cid}").splitlines())}
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1121", 100_000_000, ""], ["4111", "", 100_000_000]]))
    bankv("BC", "2026-03-01", 11_000_000, "131", BK["VCB"], kh)
    bankv("BN", "2026-03-01", 11_000, "6427", BK["VCB"])

    # 1) ZIP sao kê từng ngày (không theo thứ tự), báo cáo trong ngày 01, sao kê tài khoản khác, ZIP lồng, tệp rác.
    inner = zipb([("VCB_0303.xml", doc(DAY3))])
    z = zipb([("VCB_0302.xml", doc(DAY2)), ("VCB_0301_intraday.xml", INTRA1), ("VCB_0301.xml", doc(DAY1)), ("BIDV_0302.xml", OTHER),
              ("doc_toi.txt", "Sao ke thang 3"), ("__MACOSX/._VCB_0301.xml", b"junk"), ("ngay3.zip", inner)])
    r = upz(BK["VCB"], z, "VCB_thang3.zip")
    check(r["format"] == "camt.053 (ZIP 3 sao kê)" and r["lines"] == 5 and r["matched"] == 2 and r["opening"] == 100_000_000
          and r["closing"] == 104_489_000 and r["from"].startswith("2026-03-01") and r["to"].startswith("2026-03-03"),
          f"ZIP 3 ngày: 5 giao dịch, tự khớp 2, số dư đầu ngày 01 / cuối ngày 03 ({r['format']}, {r['lines']}, {r['opening']}, {r['closing']})")
    w = " | ".join(r["warnings"])
    check("Bỏ camt.052 ngày 01/03/2026" in w and "21510000555" in w and "doc_toi.txt" in w and "chưa ghi sổ" in w and "__MACOSX" not in w,
          f"cảnh báo: bỏ báo cáo trong ngày, tài khoản khác, tệp không phải camt, giao dịch chờ xử lý ({r['warnings']})")
    ln = lines_of(r["id"])
    check(ln.startswith("2026-03-01|11000000|FT26060001") and ln.endswith("2026-03-03|-500000|FT26062001|CONG TY B|TRA NCC|false") and ln.count("-11000|") == 1,
          f"dòng theo thứ tự ngày, phí ngày 01 không lặp ({ln})")
    check(sql(f"select file_name from bank_statements where id = {r['id']}") == "VCB_thang3.zip", "lưu tên tệp ZIP")
    upz(BK["VCB"], z, "VCB_thang3_lan2.zip", expect=409)

    # 2) Cùng ZIP cho BIDV: lấy sao kê BIDV; ZIP không có tài khoản TCB → báo; ZIP không có camt → báo; ZIP hỏng → báo.
    r2 = upz(BK["BIDV"], z, "VCB_thang3.zip")
    check(r2["lines"] == 1 and r2["opening"] == 50_000_000 and r2["closing"] == 52_000_000 and r2["format"] == "camt.053 (ZIP 1 sao kê)",
          f"cùng ZIP cho BIDV: 1 sao kê ({r2['format']})")
    upz(BK["TCB"], z, "VCB_thang3.zip", expect=400)
    upz(BK["TCB"], zipb([("a.txt", "x"), ("b.pdf", b"%PDF-1.4")]), "khong_camt.zip", expect=400)
    e = upz(BK["TCB"], b"PK\x03\x04hong", "hong.zip", expect=400)
    check("không phải ZIP hợp lệ" in e["message"], f"ZIP hỏng → báo rõ ({e['message']})")
    # Số dư không nối (thiếu ngày 02) → cảnh báo.
    r3 = upz(BK["TCB"], zipb([("1.xml", doc(stmt("T1", "19033333333", "2026-03-01", 1000, 2000, [ntry(1000, "CRDT", "2026-03-01", "T1", txd("THU"))]))),
                              ("3.xml", doc(stmt("T3", "19033333333", "2026-03-03", 2500, 3000, [ntry(500, "CRDT", "2026-03-03", "T3", txd("THU"))])))]), "tcb.zip")
    check(r3["lines"] == 2 and any("thiếu sao kê" in x for x in r3["warnings"]), f"thiếu ngày giữa → cảnh báo ({r3['warnings']})")
    print("ALL OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        # Không xoá audit_log (giữ dấu vết).
        print(sql(f"delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)

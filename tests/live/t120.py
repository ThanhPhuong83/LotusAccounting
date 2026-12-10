import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: nhập sao kê ngân hàng dạng PDF (bộ đọc chung theo cột số dư) — PDF có lớp chữ (dựng bằng /export/pdf của chính API: bảng Ngày,
# Diễn giải, Ghi nợ, Ghi có, Số dư, tiêu đề phụ có số tài khoản + số dư đầu kỳ) và PDF ảnh quét (Pillow → nhận dạng chữ; API chạy Ocr__Tesseract,
# Ocr__Tessdata). Kiểm: số giao dịch, chiều thu / chi, số dư đầu / cuối, diễn giải xuống dòng, cảnh báo đọc theo bố cục chung; PDF không có giao dịch → 400.
# (Phần trợ giúp chép từ t095.)
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state120.json")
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
    return call("POST", f"/bank-statements/import?bankAccountId={bank}", files=(name, content), expect=expect)


def export_pdf(title, subtitle, rows):
    body = {"title": title, "subtitle": subtitle, "file_name": "sao-ke",
            "columns": [{"title": "Ngày giao dịch", "type": "date", "width": 90}, {"title": "Diễn giải", "type": "text", "width": 260},
                        {"title": "Ghi nợ", "type": "money", "width": 110}, {"title": "Ghi có", "type": "money", "width": 110},
                        {"title": "Số dư", "type": "money", "width": 120}],
            "rows": rows, "totals": None}
    req = urllib.request.Request(B + "/export/pdf", method="POST", headers={**H, "Content-Type": "application/json"}, data=json.dumps(body).encode())
    with urllib.request.urlopen(req) as r:
        return r.read()


def scanned_pdf(lines):
    from PIL import Image, ImageDraw, ImageFont
    img = Image.new("RGB", (1754, 120 + 64 * len(lines)), "white")
    d = ImageDraw.Draw(img)
    f = ImageFont.truetype("C:/Windows/Fonts/arial.ttf", 30)
    for k, line in enumerate(lines):
        d.text((60, 60 + 64 * k), line, font=f, fill="black")
    b = io.BytesIO(); img.save(b, "PDF", resolution=150)
    return b.getvalue()


def lines_of(sid):
    return sql(f"select string_agg(to_char(txn_date, 'DD/MM')||' '||amount::bigint, ', ' order by id) from bank_statement_lines where statement_id = {sid}")


if step == "run":
    cid = call("POST", "/companies", {"code": "T120", "name": "Don vi thu sao ke PDF", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("bank-accounts", xlsx(["Mã", "Số tài khoản", "Ngân hàng", "TK kế toán", "Loại tiền"],
                              [["VCB", "0011000905", "Vietcombank", "1121", "VND"], ["TCB", "19034567890123", "Techcombank", "1121", "VND"]]))
    vcb = int(sql(f"select id from bank_accounts where company_id = {cid} and code = 'VCB'"))
    tcb = int(sql(f"select id from bank_accounts where company_id = {cid} and code = 'TCB'"))

    # 1) PDF có lớp chữ (bảng); diễn giải dài tự xuống dòng; số 0 để trống.
    rows = [["2026-03-02", "Cong ty A thanh toan hoa don 0000123 theo hop dong mua ban so 15/2026 ky ngay 01/02/2026", None, 25_000_000, 125_000_000],
            ["2026-03-05", "Chuyen tien tra NCC B", 10_000_000, None, 115_000_000],
            ["2026-03-10", "Phi quan ly tai khoan", 11_000, None, 114_989_000]]
    pdf = export_pdf("SAO KÊ TÀI KHOẢN", "Số tài khoản: 0011000905 · Số dư đầu kỳ: 100.000.000", rows)
    r = up(vcb, pdf, "sao ke VCB thang 3.pdf")
    print("   ", r)
    sid = r["id"] if "id" in r else r.get("statement_id")
    s = sql(f"select opening_balance::bigint||'/'||closing_balance::bigint||'/'||from_date||'/'||to_date from bank_statements where id = {sid}")
    check(r["format"] == "pdf" and r["lines"] == 3 and lines_of(sid) == "02/03 25000000, 05/03 -10000000, 10/03 -11000" and s == "100000000/114989000/2026-03-02/2026-03-10",
          f"PDF có lớp chữ: 3 giao dịch, thu / chi theo số dư, đầu / cuối kỳ ({lines_of(sid)}, {s})")
    desc = sql(f"select description from bank_statement_lines where statement_id = {sid} order by id limit 1")
    check("ky ngay 01/02/2026" in desc or "15/2026" in desc, f"diễn giải dài (xuống dòng trong ô) ghép đủ: {desc}")
    check(any("bố cục chung" in w for w in r["warnings"]), "cảnh báo: đọc theo bố cục chung, đối chiếu lại")

    # 2) PDF ảnh quét (không có lớp chữ) → nhận dạng chữ.
    scan = scanned_pdf(["SAO KE TAI KHOAN  Account No: 19034567890123", "So du dau ky: 50.000.000",
                        "Ngay giao dich   Dien giai   Ghi no   Ghi co   So du",
                        "04/03/2026  Khach hang C chuyen khoan  0  7.500.000  57.500.000",
                        "09/03/2026  Rut tien mat  2.000.000  0  55.500.000",
                        "So du cuoi ky: 55.500.000"])
    r2 = up(tcb, scan, "TCB scan.pdf")
    sid2 = r2["id"] if "id" in r2 else r2.get("statement_id")
    print("   ", r2, lines_of(sid2))
    check(r2["format"] == "pdf" and lines_of(sid2) == "04/03 7500000, 09/03 -2000000" and any("ảnh quét" in w for w in r2["warnings"]),
          "PDF ảnh quét: nhận dạng chữ ra 2 giao dịch đúng chiều / số tiền")

    # 3) PDF không có dòng giao dịch → 400.
    e = up(vcb, export_pdf("BÁO CÁO KHÁC", "không phải sao kê", [["2026-03-01", "abc", None, None, None]]), "khac.pdf", expect=400)
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)

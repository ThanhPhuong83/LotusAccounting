import io, json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid, zipfile, hashlib
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: gói hoá đơn mua — PDF tên không có số hoá đơn, nằm chung thư mục nhiều hoá đơn → máy chủ đọc chữ trong PDF (MST người bán + ký hiệu +
# số hoá đơn) để ghép, đánh dấu by_content; PDF số hoá đơn đúng nhưng người bán khác / không có chữ / hỏng → chưa ghép; ghép theo tên vẫn ưu tiên;
# lập hoá đơn kèm tệp ghép theo nội dung → đính kèm đúng.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state105.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def raw(method, path, data=None, headers=None, h=None):
    hh = dict(h or H)
    hh.update(headers or {})
    req = urllib.request.Request(B + path, method=method, headers=hh, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            return r.status, r.read(), dict(r.headers)
    except urllib.error.HTTPError as e:
        return e.code, e.read(), dict(e.headers)


def multipart(files):
    boundary = uuid.uuid4().hex
    data = b""
    for name, content in files:
        disp = f"form-data; name=\"files\"; filename=\"{name}\"".encode("utf-8")
        data += f"--{boundary}\r\n".encode() + b"Content-Disposition: " + disp + b"\r\nContent-Type: application/octet-stream\r\n\r\n" + content + b"\r\n"
    data += f"--{boundary}--\r\n".encode()
    return data, {"Content-Type": f"multipart/form-data; boundary={boundary}"}


def call(method, path, body=None, expect=200, files=None, h=None, field="file"):
    data, headers = None, {}
    if files is not None:
        if field == "files":
            data, headers = multipart(files)
        else:
            boundary = uuid.uuid4().hex
            name, content = files[0]
            disp = f"form-data; name=\"file\"; filename=\"{name}\"".encode("utf-8")
            data = (f"--{boundary}\r\n".encode() + b"Content-Disposition: " + disp + b"\r\nContent-Type: application/octet-stream\r\n\r\n" +
                    content + f"\r\n--{boundary}--\r\n".encode())
            headers["Content-Type"] = f"multipart/form-data; boundary={boundary}"
    elif body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    code, out, _ = raw(method, path, data, headers, h)
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if txt and txt[0] in "[{":
        return json.loads(txt)
    return out if code < 400 else None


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


def imp(kind, content):
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=[(f"{kind}.xlsx", content)])


def login(user, pw):
    return "Bearer " + call("POST", "/auth/login", {"username": user, "password": pw})["token"]


def zipped(entries):
    b = io.BytesIO()
    with zipfile.ZipFile(b, "w", zipfile.ZIP_DEFLATED) as z:
        for name, content in entries:
            z.writestr(name, content)
    return b.getvalue()


def batch(files, expect=200, h=None):
    return call("POST", "/purchase-xml/parse-batch", files=files, field="files", expect=expect, h=h)


src = open("D:/Aplication/LotusAccounting/tests/ScarletSails.Erp.Tests/EInvoiceReaderTests.cs", encoding="utf-8").read()
SAMPLE = "\n".join(l[8:] for l in src.split('Sample = """')[1].split('"""')[0].strip("\n").splitlines())


def inv(no, seller="0109876543", series="C26TAB"):
    return SAMPLE.replace("<SHDon>123</SHDon>", f"<SHDon>{no}</SHDon>").replace("<MST>0109876543</MST>", f"<MST>{seller}</MST>") \
        .replace("<KHHDon>C26TAB</KHHDon>", f"<KHHDon>{series}</KHHDon>").encode("utf-8")


def pdf(tag):
    return b"%PDF-1.4\n% " + tag.encode() + b"\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n"


def lines_of(p, wh):
    return [{"stt": l["stt"], "item_id": l["item_id"], "new_type": l["suggest_type"], "expense_account": None} for l in p["data"]["lines"]]




def text_pdf(lines):
    """PDF một trang, phông Helvetica chuẩn, mỗi phần tử một dòng (ASCII)."""
    esc = lambda t: t.replace("\\", "\\\\").replace("(", "\\(").replace(")", "\\)")
    stream = ("BT /F1 11 Tf 50 780 Td 14 TL " + " ".join(f"({esc(l)}) Tj T*" for l in lines) + " ET").encode("latin-1")
    objs = [b"<< /Type /Catalog /Pages 2 0 R >>", b"<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            b"<< /Length " + str(len(stream)).encode() + b" >>\nstream\n" + stream + b"\nendstream",
            b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"]
    out = b"%PDF-1.4\n"
    offs = []
    for i, o in enumerate(objs, 1):
        offs.append(len(out))
        out += f"{i} 0 obj\n".encode() + o + b"\nendobj\n"
    x = len(out)
    out += f"xref\n0 {len(objs) + 1}\n0000000000 65535 f \n".encode() + b"".join(f"{o:010d} 00000 n \n".encode() for o in offs)
    out += f"trailer\n<< /Size {len(objs) + 1} /Root 1 0 R >>\nstartxref\n{x}\n%%EOF\n".encode()
    return out


def shown(series, no, mst, extra=""):
    return text_pdf(["HOA DON GIA TRI GIA TANG", f"Ky hieu (Serial): 1{series}   So (No.): {int(no):08d}", "Ngay 15 thang 03 nam 2026",
                     f"Don vi ban hang: CONG TY THIET BI A   Ma so thue: {mst}", "Don vi mua hang: Don vi mua   Ma so thue: 0101112223",
                     "STT Ten hang DVT So luong Don gia Thanh tien", "1 May in Cai 2 5.000.000 10.000.000" + extra])


def make_pack():
    return zipped([
        ("thang3/hd601.xml", inv(601, "0109876543", "C26TAB")),
        ("thang3/hd602.xml", inv(602, "0109876543", "C26TAB")),
        ("thang3/hd603.xml", inv(603, "0109876543", "C26TAB")),
        ("thang3/hd603.pdf", shown("C26TAB", 603, "0109876543")),                    # cùng tên → ghép theo tên, không cần đọc
        ("thang3/scan_0001.pdf", shown("C26TAB", 601, "0109876543")),
        ("thang3/scan_0002.pdf", shown("C26TAB", 602, "0109876543")),
        ("thang3/scan_0003.pdf", shown("C26TAB", 602, "0300000001")),                # số 602 nhưng người bán khác → không ghép
        ("thang3/scan_0004.pdf", shown("C26TBB", 601, "0109876543")),                # ký hiệu khác → không ghép
        ("thang3/scan_0005.pdf", text_pdf(["Bien ban giao hang", "So luong 601 cai"])),  # có "601" nhưng không có MST / ký hiệu
        ("thang3/scan_0006.pdf", b"%PDF-1.4\n% anh quet khong co lop chu\n%%EOF\n"),
    ])


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]

if step == "zip":   # ghi gói thử ra tệp cho kịch bản chụp màn hình
    open(sys.argv[2], "wb").write(make_pack())
elif step == "run":
    cid = call("POST", "/companies", {"code": "T105", "name": "Don vi thu ghep PDF theo noi dung", "tax_code": "0101112223", "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]))
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))

    # 1) Một thư mục chứa 3 hoá đơn cùng người bán + các PDF tên máy quét: ghép theo chữ trong PDF.
    pack = make_pack()
    r = batch([("Hoa don thang 3.zip", pack)])
    by = {x["data"]["invoice"]["number"]: x for x in r["invoices"]}
    att_of = lambda n: [(a["name"], a.get("by_content", False)) for a in by[n]["attachments"]]
    check(sorted(by) == ["601", "602", "603"], f"3 hoá đơn: {sorted(by)}")
    check(att_of("601") == [("hd601.xml", False), ("scan_0001.pdf", True)], f"601: ghép scan_0001 theo nội dung ({att_of('601')})")
    check(att_of("602") == [("hd602.xml", False), ("scan_0002.pdf", True)], f"602: ghép scan_0002 theo nội dung ({att_of('602')})")
    check(att_of("603") == [("hd603.xml", False), ("hd603.pdf", False)], f"603: ghép theo tên ({att_of('603')})")
    un = sorted(u["name"] for u in r["unmatched"])
    check(un == ["scan_0003.pdf", "scan_0004.pdf", "scan_0005.pdf", "scan_0006.pdf"], f"chưa ghép: người bán khác, ký hiệu khác, không đủ thông tin, không có chữ ({un})")
    check(not any(u.get("by_content") for u in r["unmatched"]), "tệp chưa ghép không đánh dấu theo nội dung")

    # 2) Lập hoá đơn 601 kèm tệp ghép theo nội dung → 2 tệp đính kèm, đúng nội dung PDF.
    x = by["601"]
    lines = [{"stt": l["stt"], "item_id": l["item_id"], "new_type": l["suggest_type"], "expense_account": None} for l in x["data"]["lines"]]
    c = call("POST", "/purchase-xml/create", {"xml": x["data"]["xml"], "warehouse_id": wh, "header_account": "331", "post": False, "description": None,
                                              "lines": lines, "attachment_tokens": [a["token"] for a in x["attachments"]]})
    check(c["attachments_added"] == 2, f"đính kèm 2 tệp ({c})")
    f = call("GET", f"/vouchers/{c['voucher_id']}/attachments")["files"]
    code, body, _ = raw("GET", f"/attachments/{f[1]['id']}/content")
    check(f[1]["file_name"] == "scan_0001.pdf" and body == shown("C26TAB", 601, "0109876543"), "PDF đính kèm đúng từng byte")

    # 3) Tải rời (không ZIP): 2 XML + 1 PDF tên lạ → vẫn ghép theo nội dung.
    r2 = batch([("a.xml", inv(611, "0109876543", "C26TAB")), ("b.xml", inv(612, "0109876543", "C26TAB")), ("IMG_2026.pdf", shown("C26TAB", 612, "0109876543"))])
    by2 = {x["data"]["invoice"]["number"]: x for x in r2["invoices"]}
    check([a["name"] for a in by2["612"]["attachments"]] == ["b.xml", "IMG_2026.pdf"] and by2["612"]["attachments"][1]["by_content"]
          and r2["unmatched"] == [], "tải rời: PDF tên lạ ghép theo nội dung")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from attachment_staging where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"), sql("select count(*) from attachments"), sql("select count(*) from attachment_staging"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)

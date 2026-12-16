import io, json, os, time, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid, zipfile, hashlib
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: gói hoá đơn mua có PDF ẢNH QUÉT (không có lớp chữ) — máy chủ nhận dạng chữ bằng Tesseract (API chạy với Ocr__Tesseract, Ocr__Tessdata —
# xem docs/LAM_TIEP.md) để ghép PDF với XML theo MST người bán + ký hiệu + số hoá đơn; đánh dấu by_ocr; ảnh quét số khác / người bán khác → không ghép;
# lập hoá đơn đính kèm đúng PDF. PDF ảnh quét dựng bằng Pillow (chữ Arial). PDF vector (chữ thành hình, không có ảnh, không có lớp chữ): máy chủ dựng
# trang thành ảnh rồi nhận dạng. (Phần trợ giúp chép từ t110.)
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state119.json")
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



from PIL import Image, ImageDraw, ImageFont


def scan(no, seller="0109876543", series="C26TAB"):
    """PDF chỉ có ảnh JPEG (như máy quét) — chữ hoá đơn tiếng Việt."""
    img = Image.new("RGB", (1654, 900), "white")
    d = ImageDraw.Draw(img)
    f = ImageFont.truetype("C:/Windows/Fonts/arial.ttf", 34)
    y = 80
    for line in ["HÓA ĐƠN GIÁ TRỊ GIA TĂNG", f"Ký hiệu: {series}          Số: {no:07d}", "Ngày 05 tháng 03 năm 2026",
                 "Đơn vị bán hàng: CÔNG TY TNHH NHÀ CUNG CẤP A", f"Mã số thuế: {seller}", "Tổng tiền thanh toán: 11.000.000"]:
        d.text((120, y), line, font=f, fill="black"); y += 80
    b = io.BytesIO(); img.save(b, "PDF", resolution=150)
    return b.getvalue()


def vector(no, seller="0109876543", series="C26TAB"):
    """PDF chỉ có hình vẽ (mỗi đoạn điểm tối của chữ Pillow thành một hình chữ nhật `re`) — không có ảnh, không có lớp chữ, như PDF "đổi chữ thành hình"."""
    W, Hh, k = 827, 300, 2   # trang 827×300 pt, vẽ chữ ở độ phân giải gấp 2
    img = Image.new("L", (W * k, Hh * k), 255)
    d = ImageDraw.Draw(img)
    f = ImageFont.truetype("C:/Windows/Fonts/arial.ttf", 34)
    y = 60
    for line in [f"Ký hiệu: {series}          Số: {no:07d}", "Đơn vị bán hàng: CÔNG TY TNHH NHÀ CUNG CẤP A", f"Mã số thuế: {seller}"]:
        d.text((120, y), line, font=f, fill=0); y += 80
    px = img.load(); ops = ["0 g"]
    for yy in range(Hh * k):
        x = 0
        while x < W * k:
            if px[x, yy] < 128:
                x0 = x
                while x < W * k and px[x, yy] < 128: x += 1
                ops.append(f"{x0 / k:g} {(Hh * k - yy - 1) / k:g} {(x - x0) / k:g} {1 / k:g} re")
            x += 1
    ops.append("f")
    content = "\n".join(ops).encode()
    objs = [b"<</Type/Catalog/Pages 2 0 R>>", b"<</Type/Pages/Count 1/Kids[3 0 R]>>",
            f"<</Type/Page/Parent 2 0 R/MediaBox[0 0 {W} {Hh}]/Resources<<>>/Contents 4 0 R>>".encode(),
            f"<</Length {len(content)}>>stream\n".encode() + content + b"\nendstream"]
    out = b"%PDF-1.4\n"; offs = []
    for i, o in enumerate(objs, 1):
        offs.append(len(out)); out += f"{i} 0 obj".encode() + o + b"endobj\n"
    xref = len(out)
    out += f"xref\n0 {len(objs) + 1}\n0000000000 65535 f \n".encode() + b"".join(f"{o:010d} 00000 n \n".encode() for o in offs)
    out += f"trailer<</Size {len(objs) + 1}/Root 1 0 R>>\nstartxref\n{xref}\n%%EOF\n".encode()
    return out


def create(x, wh):
    lines = [{"stt": l["stt"], "item_id": l["item_id"], "new_type": l["suggest_type"], "expense_account": None} for l in x["data"]["lines"]]
    return call("POST", "/purchase-xml/create", {"xml": x["data"]["xml"], "warehouse_id": wh, "header_account": "331", "post": False, "description": None,
                                                 "lines": lines, "attachment_tokens": [a["token"] for a in x["attachments"]]})


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T119", "name": "Don vi thu nhan dang anh quet", "tax_code": "0101112224", "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]))
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))

    # Hai XML + ba bản quét tên máy quét (không có số hoá đơn): 777 đúng, 778 đúng, 999 không có XML; một bản quét người bán khác số 777.
    s777, s778 = scan(777), scan(778)
    t0 = time.time()
    r = batch([("goi.zip", zipped([("hd777.xml", inv(777)), ("hd778.xml", inv(778)),
                                   ("may quet/SCAN_0001.pdf", s777), ("may quet/SCAN_0002.pdf", s778), ("may quet/SCAN_0003.pdf", scan(999)),
                                   ("may quet/SCAN_0004.pdf", scan(777, seller="0100000001"))]))])
    secs = time.time() - t0
    by = {x["data"]["invoice"]["number"]: x for x in r["invoices"]}
    att = {n: [(a["name"], a.get("by_content"), a.get("by_ocr")) for a in by[n]["attachments"]] for n in by}
    print(f"   {secs:.1f}s", att, [u["name"] for u in r["unmatched"]])
    check(att["777"] == [("hd777.xml", False, False), ("SCAN_0001.pdf", True, True)] and att["778"] == [("hd778.xml", False, False), ("SCAN_0002.pdf", True, True)],
          "ảnh quét ghép đúng hoá đơn nhờ nhận dạng chữ (MST + ký hiệu + số), đánh dấu by_ocr")
    check(sorted(u["name"] for u in r["unmatched"]) == ["SCAN_0003.pdf", "SCAN_0004.pdf"], "ảnh quét số khác / người bán khác: không ghép")
    c = create(by["777"], wh)
    f = call("GET", f"/vouchers/{c['voucher_id']}/attachments")["files"]
    code, body, _ = raw("GET", f"/attachments/{f[1]['id']}/content")
    check(c["attachments_added"] == 2 and f[1]["file_name"] == "SCAN_0001.pdf" and body == s777, "lập hoá đơn 777: đính kèm đúng bản quét")

    # PDF vector (không có ảnh, không có lớp chữ) → dựng trang thành ảnh rồi nhận dạng; số khác → không ghép.
    v779 = vector(779)
    check(b"/Image" not in v779 and b"/Font" not in v779, f"PDF vector {len(v779) // 1024} KB: không ảnh, không phông chữ")
    r = batch([("goi2.zip", zipped([("hd779.xml", inv(779)), ("in/HD_A.pdf", v779), ("in/HD_B.pdf", vector(780))]))])
    by = {x["data"]["invoice"]["number"]: x for x in r["invoices"]}
    a779 = [(a["name"], a.get("by_content"), a.get("by_ocr")) for a in by["779"]["attachments"]]
    check(a779 == [("hd779.xml", False, False), ("HD_A.pdf", True, True)] and [u["name"] for u in r["unmatched"]] == ["HD_B.pdf"],
          f"PDF vector ghép đúng hoá đơn 779 nhờ dựng trang + nhận dạng chữ ({a779}, {[u['name'] for u in r['unmatched']]})")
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

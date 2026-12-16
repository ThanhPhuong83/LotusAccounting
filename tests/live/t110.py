import io, json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid, zipfile, hashlib
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: gói hoá đơn mua dạng RAR / 7z — 7z (tạo bằng tar.exe của Windows, LZMA2) có thư mục + ZIP lồng; RAR 4 không nén dựng tay (máy không có WinRAR);
# RAR trong ZIP; tệp hỏng / có mật khẩu → bỏ qua kèm lý do; lập hoá đơn đính kèm đúng byte. (Phần trợ giúp chép từ t105.)
# Gốc t105: gói hoá đơn mua — PDF tên không có số hoá đơn, nằm chung thư mục nhiều hoá đơn → máy chủ đọc chữ trong PDF (MST người bán + ký hiệu +
# số hoá đơn) để ghép, đánh dấu by_content; PDF số hoá đơn đúng nhưng người bán khác / không có chữ / hỏng → chưa ghép; ghép theo tên vẫn ưu tiên;
# lập hoá đơn kèm tệp ghép theo nội dung → đính kèm đúng.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state110.json")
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



import shutil, struct, tempfile, zlib
TAR = "C:/Windows/System32/tar.exe"


def seven(entries):
    """7z bằng bsdtar (libarchive) của Windows."""
    d = tempfile.mkdtemp()
    try:
        for name, content in entries:
            p = os.path.join(d, "src", *name.split("/"))
            os.makedirs(os.path.dirname(p), exist_ok=True)
            open(p, "wb").write(content)
        out = os.path.join(d, "g.7z")
        subprocess.run([TAR, "-c", "--format", "7zip", "-f", out, "-C", os.path.join(d, "src"), *sorted({n.split("/")[0] for n, _ in entries})], check=True)
        return open(out, "rb").read()
    finally:
        shutil.rmtree(d, ignore_errors=True)


def rar(entries):
    """RAR 4 không nén (store)."""
    out = bytearray(b"Rar!\x1a\x07\x00")
    def block(body):
        out.extend(struct.pack("<H", zlib.crc32(body) & 0xFFFF)); out.extend(body)
    block(bytes([0x73, 0, 0, 13, 0, 0, 0, 0, 0, 0, 0]))
    for name, data in entries:
        n = name.replace("/", "\\").encode("ascii")
        block(bytes([0x74]) + struct.pack("<HHIIBIIBBHI", 0x8000, 32 + len(n), len(data), len(data), 2, zlib.crc32(data), 0x5C8A0000, 20, 0x30, len(n), 0x20) + n)
        out.extend(data)
    out.extend(bytes([0xC4, 0x3D, 0x7B, 0x00, 0x40, 0x07, 0x00]))
    return bytes(out)


def create(x, wh):
    lines = [{"stt": l["stt"], "item_id": l["item_id"], "new_type": l["suggest_type"], "expense_account": None} for l in x["data"]["lines"]]
    return call("POST", "/purchase-xml/create", {"xml": x["data"]["xml"], "warehouse_id": wh, "header_account": "331", "post": False, "description": None,
                                                 "lines": lines, "attachment_tokens": [a["token"] for a in x["attachments"]]})


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T110", "name": "Don vi thu goi hoa don RAR 7z", "tax_code": "0101112224", "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]))
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))

    # 1) 7z: thư mục người bán + ZIP lồng + tệp rác.
    p701 = pdf("701")
    g7 = seven([("NCC A/hd701.xml", inv(701)), ("NCC A/hd701.pdf", p701), ("NCC A/bang ke.docx", b"PK.."), ("le/hd702.zip", zipped([("hd702.xml", inv(702))]))])
    r = batch([("Hoa don thang 4.7z", g7)])
    by = {x["data"]["invoice"]["number"]: x for x in r["invoices"]}
    check(sorted(by) == ["701", "702"], f"7z: 2 hoá đơn (một trong ZIP lồng) ({sorted(by)})")
    check([a["name"] for a in by["701"]["attachments"]] == ["hd701.xml", "hd701.pdf"], "7z: XML + PDF cùng tên ghép với nhau")
    check([s["path"] for s in r["skipped"]] == ["Hoa don thang 4.7z/NCC A/bang ke.docx"], f"7z: tệp khác bỏ qua ({r['skipped']})")
    c = create(by["701"], wh)
    f = call("GET", f"/vouchers/{c['voucher_id']}/attachments")["files"]
    code, body, _ = raw("GET", f"/attachments/{f[1]['id']}/content")
    check(c["attachments_added"] == 2 and f[1]["file_name"] == "hd701.pdf" and body == p701, "lập hoá đơn 701: đính kèm PDF lấy từ 7z đúng từng byte")

    # 2) RAR và RAR trong ZIP.
    r = batch([("ncc-b.rar", rar([("NCC B/hd711.xml", inv(711)), ("NCC B/hd711.pdf", pdf("711"))])),
               ("goi.zip", zipped([("con.rar", rar([("hd712.xml", inv(712))]))]))])
    by = {x["data"]["invoice"]["number"]: x for x in r["invoices"]}
    check(sorted(by) == ["711", "712"] and [a["name"] for a in by["711"]["attachments"]] == ["hd711.xml", "hd711.pdf"],
          f"RAR + RAR trong ZIP: 2 hoá đơn, ghép PDF ({sorted(by)})")
    check(create(by["711"], wh)["attachments_added"] == 2, "lập hoá đơn 711 từ RAR")

    # 3) Tệp hỏng / không phải tệp nén → bỏ qua kèm lý do; tệp khác trong cùng lần tải vẫn đọc.
    r = batch([("hong.rar", b"Rar!\x1a\x07\x00 hong"), ("hong.7z", g7[:40]), ("hd721.xml", inv(721))])
    sk = {s["path"]: s["reason"] for s in r["skipped"]}
    check("RAR" in sk.get("hong.rar", "") and "7z" in sk.get("hong.7z", "") and [x["data"]["invoice"]["number"] for x in r["invoices"]] == ["721"],
          f"tệp hỏng bỏ qua kèm lý do, XML rời vẫn đọc ({sk})")
    r = batch([("ghi chu.tar", b"x")])
    check("ZIP, RAR, 7z" in r["skipped"][0]["reason"], "loại tệp khác: báo nhận ZIP, RAR, 7z, XML, PDF")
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

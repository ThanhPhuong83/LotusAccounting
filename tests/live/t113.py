import io, json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid, zipfile, hashlib
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (084): gói hoá đơn mua lớn hơn giới hạn một lần gửi (25 MB) — gửi từng phần 8 MB (/purchase-xml/upload-part), parse-batch nhận mã lần tải,
# ghép đủ phần rồi đọc như gói thường; thiếu phần / mã lạ → bỏ qua kèm lý do; phần sai cỡ / không phải tệp nén / mã lần tải khác tệp → 400;
# phần bỏ dở quá 1 ngày tự xoá. (Phần trợ giúp chép từ t110.)
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state113.json")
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



PART = 8 * 1024 * 1024


def form(fields, file=None):
    boundary = uuid.uuid4().hex
    data = b""
    for k, v in fields.items():
        data += f"--{boundary}\r\nContent-Disposition: form-data; name=\"{k}\"\r\n\r\n{v}\r\n".encode("utf-8")
    if file is not None:
        name, content = file
        data += f"--{boundary}\r\n".encode() + f"Content-Disposition: form-data; name=\"file\"; filename=\"{name}\"".encode("utf-8") \
            + b"\r\nContent-Type: application/octet-stream\r\n\r\n" + content + b"\r\n"
    data += f"--{boundary}--\r\n".encode()
    return data, {"Content-Type": f"multipart/form-data; boundary={boundary}"}


def post_form(path, fields, file=None, expect=200):
    data, headers = form(fields, file)
    code, out, _ = raw("POST", path, data, headers)
    txt = out.decode("utf-8", "replace")
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} POST {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else txt


def send(name, content, upload=None, parts=None):
    upload = upload or str(uuid.uuid4())
    total = (len(content) + PART - 1) // PART
    for k in (range(total) if parts is None else parts):
        r = post_form("/purchase-xml/upload-part", {"upload": upload, "part": k, "total": total, "name": name}, (name, content[k * PART:(k + 1) * PART]))
    return upload, total, r


def stored(entries):
    b = io.BytesIO()
    with zipfile.ZipFile(b, "w", zipfile.ZIP_STORED) as z:
        for name, content in entries:
            z.writestr(name, content)
    return b.getvalue()


def create(x, wh):
    lines = [{"stt": l["stt"], "item_id": l["item_id"], "new_type": l["suggest_type"], "expense_account": None} for l in x["data"]["lines"]]
    return call("POST", "/purchase-xml/create", {"xml": x["data"]["xml"], "warehouse_id": wh, "header_account": "331", "post": False, "description": None,
                                                 "lines": lines, "attachment_tokens": [a["token"] for a in x["attachments"]]})


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T113", "name": "Don vi thu goi hoa don lon gui tung phan", "tax_code": "0101112224", "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]))
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))

    # Gói ZIP không nén ~27 MB: hoá đơn 801 (XML + PDF) + 3 bản quét lớn 9 MB.
    p801 = pdf("801")
    scans = [b"%PDF-1.4\n" + os.urandom(9 * 1024 * 1024) for _ in range(3)]
    big = stored([("hd801.xml", inv(801)), ("hd801.pdf", p801)] + [(f"scan/quet{k + 1}.pdf", s) for k, s in enumerate(scans)])
    check(len(big) > 25 * 1024 * 1024, f"gói {len(big) / 1024 / 1024:.1f} MB > 25 MB")

    # 1) Gửi thẳng: vượt giới hạn một lần gửi → bỏ qua.
    r = batch([("goi lon.zip", big)])
    check(r["invoices"] == [] and "25 MB" in r["skipped"][0]["reason"], f"gửi thẳng gói > 25 MB: bỏ qua ({r['skipped']})")

    # 2) Gửi từng phần 8 MB → ghép, đọc như gói thường; các phần bị xoá sau khi đọc.
    up, total, last = send("goi lon.zip", big)
    check(total == 4 and last["received"] == 4 and last["total"] == 4, f"gửi 4 phần ({last})")
    check(sql(f"select count(*)||'/'||sum(length(data)) from upload_parts where upload_id = '{up}'") == f"4/{len(big)}", "máy chủ giữ đủ 4 phần")
    r = post_form("/purchase-xml/parse-batch", {"upload": up})
    by = {x["data"]["invoice"]["number"]: x for x in r["invoices"]}
    check(sorted(by) == ["801"] and [a["name"] for a in by["801"]["attachments"]] == ["hd801.xml", "hd801.pdf"],
          f"đọc gói ghép: hoá đơn 801 kèm XML + PDF ({sorted(by)})")
    check(sorted(u["name"] for u in r["unmatched"]) == ["quet1.pdf", "quet2.pdf", "quet3.pdf"], f"3 bản quét lớn chưa ghép, giữ tạm ({[u['name'] for u in r['unmatched']]})")
    check(sql(f"select count(*) from upload_parts where upload_id = '{up}'") == "0", "đọc xong: xoá các phần")
    c = create(by["801"], wh)
    f = call("GET", f"/vouchers/{c['voucher_id']}/attachments")["files"]
    code, body, _ = raw("GET", f"/attachments/{f[1]['id']}/content")
    check(c["attachments_added"] == 2 and body == p801, "lập hoá đơn 801: đính kèm PDF đúng từng byte")
    r = post_form("/purchase-xml/parse-batch", {"upload": up})
    check(r["invoices"] == [] and "không tìm thấy" in r["skipped"][0]["reason"], "đọc lại mã lần tải đã dùng: không tìm thấy")

    # 3) Thiếu phần → bỏ qua kèm lý do, xoá phần đã gửi.
    up2, _, _ = send("thieu.zip", big[:3 * PART], parts=[0, 2])
    r = post_form("/purchase-xml/parse-batch", {"upload": up2})
    check("đã nhận 2/3" in r["skipped"][0]["reason"] and r["skipped"][0]["path"] == "thieu.zip", f"thiếu phần: bỏ qua ({r['skipped']})")
    check(sql(f"select count(*) from upload_parts where upload_id = '{up2}'") == "0", "thiếu phần: phần đã gửi bị xoá")

    # 4) Phần sai → 400.
    u = str(uuid.uuid4())
    post_form("/purchase-xml/upload-part", {"upload": u, "part": 0, "total": 2, "name": "hd.xml"}, ("hd.xml", b"x"), expect=400)
    post_form("/purchase-xml/upload-part", {"upload": u, "part": 0, "total": 2, "name": "a.zip"}, ("a.zip", b"x" * 100), expect=400)        # phần giữa thiếu cỡ
    post_form("/purchase-xml/upload-part", {"upload": u, "part": 0, "total": 14, "name": "a.zip"}, ("a.zip", big[:PART]), expect=400)     # > 100 MB
    post_form("/purchase-xml/upload-part", {"upload": u, "part": 0, "total": 2, "name": "a.zip"}, ("a.zip", big[:PART + 1]), expect=400)  # phần > 8 MB
    post_form("/purchase-xml/upload-part", {"upload": u, "part": 0, "total": 2, "name": "a.zip"}, ("a.zip", big[:PART]))
    e = post_form("/purchase-xml/upload-part", {"upload": u, "part": 1, "total": 2, "name": "b.zip"}, ("b.zip", b"x"), expect=400)
    check("không khớp" in e["message"], f"cùng mã lần tải khác tệp: chặn ({e})")

    # 5) Phần bỏ dở quá 1 ngày tự xoá khi có lần gửi phần mới.
    sql(f"update upload_parts set created_at = now() - interval '2 days' where upload_id = '{u}'")
    send("moi.zip", b"PK" + b"y" * 100)
    check(sql(f"select count(*) from upload_parts where upload_id = '{u}'") == "0", "phần bỏ dở quá 1 ngày đã tự xoá")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from upload_parts where company_id = {cid}; delete from attachment_staging where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"), sql("select count(*) from attachments"), sql("select count(*) from attachment_staging"),
          sql("select count(*) from upload_parts"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)

import io, json, os, shutil, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid, zipfile, hashlib
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (086): tệp đính kèm lưu ra THƯ MỤC trên máy chủ — API phải chạy với Attachments__Store=disk Attachments__Path=C:/temp/erp-attach
# (xem docs/LAM_TIEP.md). Tải lên → tệp {đơn vị}/{sha[:2]}/{sha}, không có attachment_data, tải về đúng byte; cùng nội dung chỉ một bản; hoá đơn mua
# từ gói giữ tạm cũng lưu ra thư mục; xoá tệp → dọn (sweep) sau thời gian chờ; chuyển tệp cũ trong CSDL ra thư mục; tệp bị sửa → báo lỗi.
# (Phần trợ giúp chép từ t110.)
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state117.json")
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



ROOT = "C:/temp/erp-attach"
import hashlib, time


def create(x, wh):
    lines = [{"stt": l["stt"], "item_id": l["item_id"], "new_type": l["suggest_type"], "expense_account": None} for l in x["data"]["lines"]]
    return call("POST", "/purchase-xml/create", {"xml": x["data"]["xml"], "warehouse_id": wh, "header_account": "331", "post": False, "description": None,
                                                 "lines": lines, "attachment_tokens": [a["token"] for a in x["attachments"]]})


def pk(desc):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-03-10", "posting_date": "2026-03-10", "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1,
                                      "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": False,
                                      "lines": [{"debit_account": "6427", "credit_account": "1111", "amount": 100_000, "description": "x", "partner_id": None, "job_id": None}]})["id"]


def path_of(cid, sha):
    return os.path.join(ROOT, str(cid), sha[:2], sha)


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]

if step == "run":
    cid = call("POST", "/companies", {"code": "T117", "name": "Don vi thu luu tep ra thu muc", "tax_code": "0101112224", "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]))
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))

    # 1) Tải lên → thư mục, không có attachment_data; tải về đúng byte.
    v1, v2 = pk("Phieu 1"), pk("Phieu 2")
    doc = pdf("t117-a") + os.urandom(2000)
    sha = hashlib.sha256(doc).hexdigest()
    a1 = call("POST", f"/vouchers/{v1}/attachments", files=[("hop dong.pdf", doc)])
    check(sql(f"select storage from attachments where id = {a1['id']}") == "disk" and sql(f"select count(*) from attachment_data where attachment_id = {a1['id']}") == "0"
          and os.path.exists(path_of(cid, sha)) and open(path_of(cid, sha), "rb").read() == doc, "tải lên: lưu ra thư mục {đơn vị}/{sha[:2]}/{sha}, không có trong CSDL")
    code, body, _ = raw("GET", f"/attachments/{a1['id']}/content")
    check(code == 200 and body == doc, "tải về đúng từng byte")
    # 2) Cùng nội dung ở chứng từ khác: một bản trên đĩa.
    a2 = call("POST", f"/vouchers/{v2}/attachments", files=[("ban sao.pdf", doc)])
    check(len(os.listdir(os.path.dirname(path_of(cid, sha)))) == 1, "cùng nội dung ở chứng từ khác: chỉ một tệp trên đĩa")

    # 3) Hoá đơn mua từ gói giữ tạm → đính kèm lưu ra thư mục.
    p901 = pdf("901")
    r = batch([("hd901.xml", inv(901)), ("hd901.pdf", p901)])
    c = create(r["invoices"][0], wh)
    st_ = sql(f"select string_agg(storage, ',' order by id) from attachments where voucher_id = {c['voucher_id']}")
    f = call("GET", f"/vouchers/{c['voucher_id']}/attachments")["files"]
    code, body, _ = raw("GET", f"/attachments/{f[1]['id']}/content")
    check(st_ == "disk,disk" and body == p901 and os.path.exists(path_of(cid, hashlib.sha256(p901).hexdigest())), "hoá đơn mua từ gói: XML + PDF lưu ra thư mục")

    # 4) Xoá một bản: tệp còn (chứng từ kia dùng); xoá nốt → dọn sau thời gian chờ (giả lập tệp cũ 2 ngày).
    call("DELETE", f"/attachments/{a1['id']}")
    os.utime(path_of(cid, sha), (time.time() - 3 * 86400, time.time() - 3 * 86400))
    call("POST", "/attachments/storage/sweep")
    check(os.path.exists(path_of(cid, sha)), "xoá một bản: chứng từ kia còn dùng → tệp còn")
    call("DELETE", f"/attachments/{a2['id']}")
    rr = call("POST", "/attachments/storage/sweep")
    check(not os.path.exists(path_of(cid, sha)) and rr["removed"] >= 1, f"xoá hết → dọn thư mục xoá tệp ({rr})")
    tmp = os.path.join(ROOT, str(cid), "ab", "x.tmp"); os.makedirs(os.path.dirname(tmp), exist_ok=True); open(tmp, "wb").write(b"x")
    call("POST", "/attachments/storage/sweep")
    check(os.path.exists(tmp), "tệp mới (chưa quá 1 ngày) không bị dọn")
    os.utime(tmp, (time.time() - 3 * 86400, time.time() - 3 * 86400)); call("POST", "/attachments/storage/sweep")
    check(not os.path.exists(tmp), "tệp tạm cũ bị dọn")

    # 5) Tệp cũ trong CSDL → chuyển ra thư mục.
    old = pdf("t117-old") + b"cu"
    osha = hashlib.sha256(old).hexdigest()
    aid = sql(f"insert into attachments(company_id, voucher_id, file_name, content_type, size_bytes, sha256, uploaded_by) values ({cid}, {v1}, 'cu.pdf', "
              f"'application/pdf', {len(old)}, '{osha}', 1) returning id").splitlines()[0]
    sql(f"insert into attachment_data(attachment_id, content) values ({aid}, decode('{old.hex()}', 'hex'))")
    code, body, _ = raw("GET", f"/attachments/{aid}/content")
    check(code == 200 and body == old, "tệp cũ trong CSDL vẫn đọc được")
    m = call("POST", "/attachments/storage/move-to-disk?batch=2000")
    check(m["moved"] >= 1 and sql(f"select storage from attachments where id = {aid}") == "disk" and sql(f"select count(*) from attachment_data where attachment_id = {aid}") == "0"
          and open(path_of(cid, osha), "rb").read() == old, f"chuyển ra thư mục: {m}")
    code, body, _ = raw("GET", f"/attachments/{aid}/content")
    check(code == 200 and body == old, "sau khi chuyển vẫn tải về đúng")

    # 6) Tệp trên đĩa bị sửa → báo lỗi, không trả nội dung sai.
    open(path_of(cid, osha), "wb").write(b"bi sua")
    code, body, _ = raw("GET", f"/attachments/{aid}/content")
    check(code == 500 and "bị thay đổi" in body.decode("utf-8"), f"tệp bị sửa: báo lỗi ({code})")
    u = call("GET", "/attachments/usage")["all"]
    check(u["store"] == "disk" and u["disk_files"] >= 3, f"màn dung lượng: nơi lưu thư mục ({u['store']}, {u['disk_files']} tệp)")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from attachment_staging where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
        shutil.rmtree(os.path.join(ROOT, str(cid)), ignore_errors=True)
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"), sql("select count(*) from attachments"), sql("select count(*) from attachment_staging"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)

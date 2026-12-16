import io, json, os, shutil, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid, zipfile, hashlib
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (099): tệp đính kèm lưu trên KHO S3 (tương thích S3, ký SigV4). Chạy máy S3 giả lập: python tests/live/fake_s3.py C:/temp/erp-s3 9333
# rồi API với Attachments__Store=s3 Attachments__Path=C:/temp/erp-attach Attachments__S3__Bucket=erp Attachments__S3__ServiceUrl=http://127.0.0.1:9333
# Attachments__S3__AccessKey=test Attachments__S3__SecretKey=test (xem docs/LAM_TIEP.md). Tải lên → đối tượng {đơn vị}/{sha[:2]}/{sha}, không có
# attachment_data, tải về đúng byte; cùng nội dung một bản; hoá đơn mua từ gói giữ tạm lên S3; xoá → dọn sau thời gian chờ (không đụng khoá lạ);
# chuyển tệp cũ trong CSDL và trong thư mục lên S3; đối tượng bị sửa → báo lỗi. (Phần trợ giúp chép từ t117.)
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state132.json")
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



S3 = "C:/temp/erp-s3/erp"
DISK = "C:/temp/erp-attach"
import time


def create(x, wh):
    lines = [{"stt": l["stt"], "item_id": l["item_id"], "new_type": l["suggest_type"], "expense_account": None} for l in x["data"]["lines"]]
    return call("POST", "/purchase-xml/create", {"xml": x["data"]["xml"], "warehouse_id": wh, "header_account": "331", "post": False, "description": None,
                                                 "lines": lines, "attachment_tokens": [a["token"] for a in x["attachments"]]})


def pk(desc):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-03-10", "posting_date": "2026-03-10", "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": desc, "currency": "VND", "exchange_rate": 1,
                                      "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": False,
                                      "lines": [{"debit_account": "6427", "credit_account": "1111", "amount": 100_000, "description": "x", "partner_id": None, "job_id": None}]})["id"]


def obj(cid, sha):
    return os.path.join(S3, str(cid), sha[:2], sha)


def age(p, days=3):
    os.utime(p, (time.time() - days * 86400, time.time() - days * 86400))


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]

if step == "run":
    u = call("GET", "/attachments/usage")["all"]
    check(u["store"] == "s3", f"API đang chạy chế độ lưu S3 ({u['store']})")
    cid = call("POST", "/companies", {"code": "T132", "name": "Don vi thu luu tep len S3", "tax_code": "0101112225", "address": None, "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chính"]]))
    wh = int(sql(f"select id from warehouses where company_id = {cid} and code = 'K1'"))

    # 1) Tải lên → đối tượng S3, không có attachment_data; tải về đúng byte.
    v1, v2 = pk("Phieu 1"), pk("Phieu 2")
    doc = pdf("t132-a") + os.urandom(3000)
    sha = hashlib.sha256(doc).hexdigest()
    a1 = call("POST", f"/vouchers/{v1}/attachments", files=[("hop dong.pdf", doc)])
    check(sql(f"select storage from attachments where id = {a1['id']}") == "s3" and sql(f"select count(*) from attachment_data where attachment_id = {a1['id']}") == "0"
          and os.path.exists(obj(cid, sha)) and open(obj(cid, sha), "rb").read() == doc, "tải lên: đối tượng S3 {đơn vị}/{sha[:2]}/{sha}, không có trong CSDL")
    code, body, _ = raw("GET", f"/attachments/{a1['id']}/content")
    check(code == 200 and body == doc, "tải về từ S3 đúng từng byte")
    # 2) Cùng nội dung ở chứng từ khác: một đối tượng.
    a2 = call("POST", f"/vouchers/{v2}/attachments", files=[("ban sao.pdf", doc)])
    check(len(os.listdir(os.path.dirname(obj(cid, sha)))) == 1, "cùng nội dung ở chứng từ khác: chỉ một đối tượng")

    # 3) Hoá đơn mua từ gói giữ tạm → S3.
    p901 = pdf("901-s3")
    r = batch([("hd901.xml", inv(901)), ("hd901.pdf", p901)])
    c = create(r["invoices"][0], wh)
    st_ = sql(f"select string_agg(storage, ',' order by id) from attachments where voucher_id = {c['voucher_id']}")
    f = call("GET", f"/vouchers/{c['voucher_id']}/attachments")["files"]
    code, body, _ = raw("GET", f"/attachments/{f[1]['id']}/content")
    check(st_ == "s3,s3" and body == p901 and os.path.exists(obj(cid, hashlib.sha256(p901).hexdigest())), "hoá đơn mua từ gói: XML + PDF lưu lên S3")

    # 4) Xoá một bản: đối tượng còn; xoá nốt → dọn sau thời gian chờ; khoá lạ trong kho không bị đụng.
    foreign = os.path.join(S3, "khac", "bao-cao.txt"); os.makedirs(os.path.dirname(foreign), exist_ok=True); open(foreign, "wb").write(b"cua he thong khac"); age(foreign)
    call("DELETE", f"/attachments/{a1['id']}")
    age(obj(cid, sha))
    call("POST", "/attachments/storage/sweep")
    check(os.path.exists(obj(cid, sha)), "xoá một bản: chứng từ kia còn dùng → đối tượng còn")
    call("DELETE", f"/attachments/{a2['id']}")
    rr = call("POST", "/attachments/storage/sweep")
    check(not os.path.exists(obj(cid, sha)) and rr["removed"] >= 1, f"xoá hết → dọn kho xoá đối tượng ({rr})")
    check(os.path.exists(foreign), "khoá không đúng dạng của ERP trong kho dùng chung: không bị xoá")
    os.remove(foreign)
    orphan = hashlib.sha256(b"mo coi t132").hexdigest()
    po = obj(cid, orphan); os.makedirs(os.path.dirname(po), exist_ok=True); open(po, "wb").write(b"mo coi t132")
    call("POST", "/attachments/storage/sweep")
    check(os.path.exists(po), "đối tượng mồ côi mới (chưa quá 1 ngày) không bị dọn")
    age(po); call("POST", "/attachments/storage/sweep")
    check(not os.path.exists(po), "đối tượng mồ côi cũ bị dọn")

    # 5) Tệp cũ trong CSDL và trong thư mục → chuyển lên S3.
    old = pdf("t132-old") + b"cu"
    osha = hashlib.sha256(old).hexdigest()
    aid = sql(f"insert into attachments(company_id, voucher_id, file_name, content_type, size_bytes, sha256, uploaded_by) values ({cid}, {v1}, 'cu.pdf', "
              f"'application/pdf', {len(old)}, '{osha}', 1) returning id").splitlines()[0]
    sql(f"insert into attachment_data(attachment_id, content) values ({aid}, decode('{old.hex()}', 'hex'))")
    dk = pdf("t132-disk") + b"thu muc"
    dsha = hashlib.sha256(dk).hexdigest()
    did = sql(f"insert into attachments(company_id, voucher_id, file_name, content_type, size_bytes, sha256, uploaded_by, storage) values ({cid}, {v1}, 'dia.pdf', "
              f"'application/pdf', {len(dk)}, '{dsha}', 1, 'disk') returning id").splitlines()[0]
    dp = os.path.join(DISK, str(cid), dsha[:2], dsha); os.makedirs(os.path.dirname(dp), exist_ok=True); open(dp, "wb").write(dk)
    code, body, _ = raw("GET", f"/attachments/{aid}/content")
    code2, body2, _ = raw("GET", f"/attachments/{did}/content")
    check(code == 200 and body == old and code2 == 200 and body2 == dk, "tệp cũ trong CSDL và trong thư mục vẫn đọc được khi đang lưu S3")
    m = call("POST", "/attachments/storage/move-to-store?batch=2000")
    check(m["moved"] >= 2 and m["store"] == "s3" and sql(f"select string_agg(storage, ',') from attachments where id in ({aid}, {did})") == "s3,s3"
          and sql(f"select count(*) from attachment_data where attachment_id = {aid}") == "0"
          and open(obj(cid, osha), "rb").read() == old and open(obj(cid, dsha), "rb").read() == dk, f"chuyển lên S3 (CSDL + thư mục): {m}")
    code, body, _ = raw("GET", f"/attachments/{aid}/content")
    check(code == 200 and body == old, "sau khi chuyển vẫn tải về đúng")

    # 6) Đối tượng bị sửa / mất → báo lỗi, không trả nội dung sai.
    open(obj(cid, osha), "wb").write(b"bi sua")
    code, body, _ = raw("GET", f"/attachments/{aid}/content")
    check(code == 500 and "bị thay đổi" in body.decode("utf-8"), f"đối tượng bị sửa: báo lỗi ({code})")
    os.remove(obj(cid, osha))
    code, body, _ = raw("GET", f"/attachments/{aid}/content")
    check(code == 500 and "Không tìm thấy" in body.decode("utf-8"), f"đối tượng mất: báo lỗi ({code})")
    u = call("GET", "/attachments/usage")["all"]
    check(u["store"] == "s3" and u["disk_files"] >= 3, f"màn dung lượng: nơi lưu S3 ({u['store']}, {u['disk_files']} tệp ngoài CSDL)")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from attachment_staging where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
        shutil.rmtree(os.path.join(S3, str(cid)), ignore_errors=True)
        shutil.rmtree(os.path.join(DISK, str(cid)), ignore_errors=True)
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from exchange_rates"), sql("select count(*) from attachments"), sql("select count(*) from attachment_staging"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)

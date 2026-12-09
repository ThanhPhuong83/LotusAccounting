import io, json, os, subprocess, sys, urllib.request, uuid, zipfile
sys.stdout.reconfigure(encoding="utf-8")

# Chuẩn bị ảnh ERP-PINV-ZIP: đơn vị thử T093 (MST trùng người mua trên hoá đơn mẫu, có kho) + gói ZIP mẫu trong C:/temp/uicheck/files.
# "clean": xoá đơn vị thử (chứng từ, NCC, mặt hàng, tệp giữ tạm theo khoá ngoại). Không xoá nhật ký.
B = "http://localhost:5190/api"
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
F = "C:/temp/uicheck/files/"
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state093.json")


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body, h):
    req = urllib.request.Request(B + path, method=method, headers={**h, "Content-Type": "application/json"}, data=json.dumps(body).encode())
    with urllib.request.urlopen(req) as r:
        return json.loads(r.read())


def upload(path, name, content, h):
    boundary = uuid.uuid4().hex
    data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: application/octet-stream\r\n\r\n").encode() \
        + content + f"\r\n--{boundary}--\r\n".encode()
    req = urllib.request.Request(B + path, method="POST", headers={**h, "Content-Type": f"multipart/form-data; boundary={boundary}"}, data=data)
    with urllib.request.urlopen(req) as r:
        return json.loads(r.read())


if sys.argv[1] == "setup":
    tok = call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"}, {})["token"]
    h = {"Authorization": "Bearer " + tok, "X-Company-Id": "1"}
    cid = call("POST", "/companies", {"code": "T093", "name": "Cong ty thu goi hoa don", "tax_code": "0101112223", "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True}, h)["id"]
    json.dump({"cid": cid}, open(SP, "w"))
    h["X-Company-Id"] = str(cid)
    import openpyxl
    wb = openpyxl.Workbook(); ws = wb.active; ws.append(["Mã kho", "Tên kho"]); ws.append(["K1", "Kho chính"]); b = io.BytesIO(); wb.save(b)
    upload("/import/warehouses?apply=true&replace=false", "kho.xlsx", b.getvalue(), h)

    src = open("D:/Aplication/LotusAccounting/tests/ScarletSails.Erp.Tests/EInvoiceReaderTests.cs", encoding="utf-8").read()
    sample = "\n".join(l[8:] for l in src.split('Sample = """')[1].split('"""')[0].strip("\n").splitlines())

    def inv(no, mst, name, series):
        return sample.replace("<SHDon>123</SHDon>", f"<SHDon>{no}</SHDon>").replace("<MST>0109876543</MST>", f"<MST>{mst}</MST>") \
            .replace("CÔNG TY TNHH THIẾT BỊ A", name).replace("<KHHDon>C26TAB</KHHDon>", f"<KHHDon>{series}</KHHDon>").encode("utf-8")

    pdf = open(F + "Hoá đơn C26TAA-88.pdf", "rb").read()
    one = io.BytesIO()
    with zipfile.ZipFile(one, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("1C26TBB_00000452.xml", inv(452, "0305550001", "CÔNG TY CP VĂN PHÒNG PHẨM B", "C26TBB"))
        z.writestr("1C26TBB_00000452.pdf", pdf + b"\n% 452")
    pack = io.BytesIO()
    with zipfile.ZipFile(pack, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("Thiet bi A/1C26TAB_00000123.xml", inv(123, "0109876543", "CÔNG TY TNHH THIẾT BỊ A", "C26TAB"))
        z.writestr("Thiet bi A/1C26TAB_00000123.pdf", pdf + b"\n% 123")
        z.writestr("Thiet bi A/Bien ban ban giao.pdf", pdf + b"\n% bb123")
        z.writestr("VPP B/hd452.zip", one.getvalue())
        z.writestr("Dich vu C/C26TCC-77.xml", inv(77, "0107770007", "CÔNG TY TNHH DỊCH VỤ C", "C26TCC"))
        z.writestr("Dich vu C/C26TCC-78.xml", inv(78, "0107770007", "CÔNG TY TNHH DỊCH VỤ C", "C26TCC"))
        z.writestr("Dich vu C/Ban the hien 0000078.pdf", pdf + b"\n% 78")
        z.writestr("Dich vu C/scan-phieu.pdf", pdf + b"\n% scan")
        z.writestr("bang ke.xlsx", b"PK\x03\x04")
        z.writestr("__MACOSX/Thiet bi A/._1C26TAB_00000123.pdf", b"junk")
    open(F + "Hoa don mua thang 12.zip", "wb").write(pack.getvalue())
    print(cid)

elif sys.argv[1] == "clean":
    cid = json.load(open(SP))["cid"] if os.path.exists(SP) else None
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from companies where id = {cid}"))
        os.remove(SP)
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from attachments"), sql("select count(*) from attachment_staging"))

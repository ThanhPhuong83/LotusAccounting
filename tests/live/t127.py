import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: tệp đính kèm dự án, vụ việc, hợp đồng (093) — tải lên PDF, danh sách tệp, số tệp ở danh mục, tải về đúng nội dung, chặn loại tệp lạ,
# màn dung lượng tệp có loại chủ mới, xoá dự án thì xoá luôn tệp.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state127.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
OUT = "C:/temp/uicheck/erp"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None, raw=False):
    data, headers = None, dict(H)
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content, ctype = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: {ctype}\r\n\r\n".encode()
                + content + f"\r\n--{boundary}--\r\n".encode())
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
    txt = out.decode("utf-8", "replace") if not raw or code >= 400 else ""
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:300] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if raw:
        return out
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


def imp(kind, content):
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content, "application/octet-stream"))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


COLS = ["Số chứng từ", "Ngày chứng từ", "Mã nhà cung cấp", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán", "Chứng từ nhập",
        "Mã hàng", "Nội dung chi phí", "Số tiền", "Thuế suất GTGT", "Phân bổ theo", "Loại tiền", "Tỷ giá"]



if step == "run":
    cid = call("POST", "/companies", {"code": "T127", "name": "Don vi thu tep hop dong", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    jid = call("POST", "/jobs", {"code": "HD01", "name": "Hop dong xay dung kho", "is_active": True, "status": "active", "contract_value": 500_000_000})["id"]
    pdf = b"%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n" + b"x" * 2000
    f = call("POST", f"/jobs/{jid}/attachments", files=("hop_dong_ky.pdf", pdf, "application/pdf"))
    call("POST", f"/jobs/{jid}/attachments", files=("virus.exe", b"MZ\x90\x00" + b"0" * 100, "application/octet-stream"), expect=400)
    lst = call("GET", f"/jobs/{jid}/attachments")
    check(len(lst["files"]) == 1 and lst["files"][0]["file_name"] == "hop_dong_ky.pdf" and lst["can_add"], "danh sách tệp của hợp đồng")
    jobs = call("GET", "/jobs")
    check(next(j for j in jobs if j["id"] == jid)["file_count"] == 1, "danh mục dự án, hợp đồng có số tệp")
    body = call("GET", f"/attachments/{f['id']}/content", raw=True)
    check(body == pdf, "tải về đúng nội dung")
    usage = json.dumps(call("GET", "/attachments/usage"), ensure_ascii=False)
    check("job" in usage, "màn dung lượng tệp có loại chủ dự án, hợp đồng")
    call("DELETE", f"/jobs/{jid}")
    check(sql(f"select count(*) from attachments where company_id = {cid}") == "0", "xoá dự án thì xoá luôn tệp")
    print("XONG")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from attachments where company_id = {cid}; delete from jobs where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from attachments"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)

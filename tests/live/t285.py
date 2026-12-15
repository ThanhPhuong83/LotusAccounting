import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: quy trình duyệt khi nhập Excel phiếu thu / chi / kế toán (/voucher-import) và chi phí mua hàng (/cost-import) — Kiểm tra báo trước đúng dòng;
# quy trình không tự gửi duyệt → dòng lỗi, tự gửi → nháp + gửi duyệt (chứng từ khác vẫn ghi sổ), người nhập là người duyệt → ghi sổ luôn.
# Chạy: python -I tests/live/t285.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state285.json")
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
    ok = code == expect if isinstance(expect, int) else code in expect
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



VC = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Diễn giải", "TK Nợ", "TK Có", "Số tiền"]
CC = ["Số chứng từ", "Ngày chứng từ", "Mã nhà cung cấp", "Chứng từ nhập", "Nội dung chi phí", "Số tiền"]


def up(path, cols, rows, apply=True, post=True):
    return call("POST", f"/{path}?apply={str(apply).lower()}&post={str(post).lower()}", files=("t.xlsx", xlsx(cols, rows), "application/octet-stream"))


def status(no):
    return sql(f"select v.status||' '||coalesce((select a.status from approval_requests a where a.voucher_id = v.id order by id desc limit 1), '-')||' '||"
               f"(select count(*) from ledger_entries where voucher_id = v.id) from vouchers v where v.company_id = {st['cid']} and v.voucher_no = '{no}'")


def count():
    return sql(f"select (select count(*) from vouchers where company_id = {st['cid']})||'/'||(select count(*) from approval_requests where company_id = {st['cid']})")


def stockvalue():
    return int(float(sql(f"select coalesce(sum(value_in - value_out), 0) from stock_entries where company_id = {st['cid']}")))


def rule(kind, auto, skip, minimum=0):
    rid = sql(f"select id from approval_rules where company_id = {st['cid']} and name = 'R{kind}'")
    admin = int(sql("select id from users where username = 'admin'"))
    call("POST", "/approval-rules", {"id": int(rid) if rid else None, "name": f"R{kind}", "doc_kind": "voucher", "doc_types": [kind], "min_amount": minimum, "is_active": True,
                                     "note": None, "auto_post": True, "auto_submit": auto, "skip_submitter": skip, "auto_recurring": False,
                                     "steps": [{"name": "Ke toan truong", "user_ids": [admin]}]})


def scenario(path, cols, kind, small, big, big2, big3):
    """small dưới mức duyệt, các dòng big từ mức 1.000.000 phải duyệt (cột đầu / thứ hai là số chứng từ)."""
    no = cols.index("Số chứng từ")
    rule(kind, False, False, 1_000_000)
    n = count()
    r = up(path, cols, [small, big], apply=False)
    check(r["errors"] == 1 and r["items"][1]["action"] == "error" and "quy trình" in r["items"][1]["message"] and r["items"][0]["action"] == "create",
          f"{kind}: không tự gửi duyệt → Kiểm tra báo lỗi đúng dòng")
    r = up(path, cols, [small, big])
    check(not r["applied"] and count() == n, f"{kind}: có lỗi thì không ghi gì")
    r = up(path, cols, [small, big], apply=False, post=False)
    check(r["errors"] == 0 and r["warnings"] == 0 and "Gửi duyệt" in r["items"][1]["message"] and not r["items"][0]["message"], f"{kind}: nhập nháp chỉ lưu ý")
    rule(kind, True, False, 1_000_000)
    r = up(path, cols, [small, big], apply=False)
    check(r["errors"] == 0 and r["pending"] == 1 and "khi nhập sẽ" in r["items"][1]["message"] and count() == n, f"{kind}: tự gửi duyệt → Kiểm tra báo trước, không ghi gì")
    r = up(path, cols, [small, big])
    check(r["applied"] and r["pending"] == 1 and status(small[no]).startswith("posted -") and status(big[no]) == "draft pending 0",
          f"{kind}: {small[no]} ghi sổ, {big[no]} nháp chờ duyệt, không bút toán")
    rule(kind, True, True, 1_000_000)
    r = up(path, cols, [big2])
    check(r["applied"] and r["pending"] == 0 and status(big2[no]).startswith("posted approved"), f"{kind}: người nhập là người duyệt → ghi sổ luôn")
    sql(f"update approval_rules set is_active = false where company_id = {st['cid']}")
    r = up(path, cols, [big3])
    check(r["applied"] and r["pending"] == 0 and status(big3[no]).startswith("posted -"), f"{kind}: không có quy trình → như cũ")


if step == "run":
    cid = call("POST", "/companies", {"code": "T285", "name": "Don vi thu nhap Excel duyet", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    r = up("voucher-import", VC, [["PT", "T0", "02/01/2026", "Von", "1111", "4111", 100_000_000]])
    check(r["applied"], "có tiền đầu kỳ")
    d = "10/02/2026"
    scenario("voucher-import", VC, "PC", ["PC", "C1", d, "Nho", "6422", "1111", 500_000], ["PC", "C2", d, "Lon", "6422", "1111", 2_000_000],
             ["PC", "C3", d, "Lon 3", "6422", "1111", 3_000_000], ["PC", "C4", d, "Lon 4", "6422", "1111", 4_000_000])
    scenario("voucher-import", VC, "PK", ["PK", "K1", d, "Nho", "6422", "3388", 500_000], ["PK", "K2", d, "Lon", "6422", "3388", 2_000_000],
             ["PK", "K3", d, "Lon 3", "6422", "3388", 3_000_000], ["PK", "K4", d, "Lon 4", "6422", "3388", 4_000_000])
    # Cần duyệt + có thể trùng: hiện cả hai, số cảnh báo trùng chỉ đếm dòng trùng.
    rule("PC", True, False, 1_000_000)
    r = up("voucher-import", VC, [["PC", "C5", d, "Lon 4", "6422", "1111", 4_000_000], ["PC", "C6", d, "Khac", "6422", "1111", 5_500_000]], apply=False)
    m = r["items"][0]["message"]
    check(r["warnings"] == 1 and r["pending"] == 2 and "Cần duyệt" in m and "Có thể trùng" in m, "cần duyệt + có thể trùng: " + m)
    sql(f"update approval_rules set is_active = false where company_id = {cid}")

    wh = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    it = call("POST", "/items", {"code": "A", "name": "Hang A", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"})["id"]
    nc = call("POST", "/partners", {"code": "NCC", "name": "Van chuyen", "is_customer": False, "is_supplier": True, "is_active": True})["id"]
    call("POST", "/trade-vouchers", {"voucher_type": "NK", "voucher_no": "N1", "voucher_date": "2026-02-01", "posting_date": "2026-02-01", "partner_id": None, "partner_name": None,
                                     "partner_address": None, "contact_person": None, "description": "Nhap", "header_account": "154", "invoice_series": None, "invoice_no": None, "invoice_date": None,
                                     "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                     "lines": [{"item_id": it, "warehouse_id": wh, "quantity": 10, "unit_price": 1_000_000}]})
    v0 = stockvalue()
    scenario("cost-import", CC, "CP", ["P1", d, "NCC", "N1", "Boc xep", 500_000], ["P2", d, "NCC", "N1", "Van chuyen", 2_000_000], ["P3", d, "NCC", "N1", "Van chuyen", 3_000_000],
             ["P4", d, "NCC", "N1", "Van chuyen", 4_000_000])
    check(stockvalue() - v0 == 7_500_000, "giá trị kho tăng 7.500.000 = P1 + P3 + P4; P2 chờ duyệt chưa cộng")
    print("CID", cid)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; delete from stock_entries where company_id = {cid}; "
                  f"delete from trade_lines where source_line_id is not null and voucher_id in (select id from vouchers where company_id = {cid}); delete from vouchers where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)

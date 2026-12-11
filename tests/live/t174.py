# Thử live: danh sách NCC có rủi ro về thuế — thêm / sửa / trùng, nhập Excel, kiểm tra theo đối tượng (MST 10 số khớp đơn vị phụ thuộc), báo cáo hoá đơn
# mua vào (trước / từ ngày thông báo), việc cần làm, cờ trong hộp hoá đơn đầu vào, gỡ khỏi danh sách. Chạy: python -I tests/live/t174.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: nhập hoá đơn bán từ tệp XML (hoá đơn đơn vị xuất ngoài phần mềm) — chỉ hoá đơn của đơn vị, khách theo MST / tạo mới / khách lẻ, ghép mặt hàng
# (mã, tên, nhớ lần trước), dịch vụ mới, chặn trùng, bút toán + giá vốn, màn hoá đơn điện tử không phát hành lại. Chạy: python -I tests/live/t164.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state174.json")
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


import datetime


def mh(date, partner, price, inv):
    b = {"voucher_type": "MH", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"MH {date}", "header_account": "331", "invoice_series": "C26TAA",
         "invoice_no": inv, "invoice_date": date, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND",
         "exchange_rate": 1, "cost_method": "value", "costs": None, "invoice_later": False,
         "lines": [{"item_id": st["dv"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                    "discount_amount": None, "account": "6427", "job_id": None, "quantity": 1, "unit_price": price, "order_line_id": None}]}
    return call("POST", "/trade-vouchers", b)["id"]


def rr(content):
    return ("rr.xlsx", content, "application/octet-stream")


def risky(tc, kind="high_risk", date=None, active=True, expect=200, rid=None):
    body = {"tax_code": tc, "name": None, "risk_kind": kind, "effective_date": date, "source": "CV 123/CCT", "note": None, "is_active": active, "removed_date": None}
    return call("PUT" if rid else "POST", f"/risky-taxpayers/{rid}" if rid else "/risky-taxpayers", body, expect=expect)


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T174", "name": "Don vi thu NCC rui ro", "tax_code": "0101112223", "address": "1 Duong Thu", "phone": None,
                                      "email": None, "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng", "Mã số thuế"],
                         [["NCC01", "NCC bo dia chi", "x", "", "0109999998"], ["NCC02", "Chi nhanh NCC ngung hoat dong", "x", "", "0108888888-001"],
                          ["NCC03", "NCC binh thuong", "x", "", "0107777777"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["dv"] = call("POST", "/items", {"code": "DV174", "name": "Dich vu", "unit": "Lan", "item_type": "service", "vat_rate": 10, "is_active": True,
                                       "cost_method": "average"})["id"]; save()
    recent = (datetime.date.today() - datetime.timedelta(days=20)).isoformat()
    mh("2026-03-05", pid["NCC01"], 10_000_000, "0000001")
    mh("2026-06-10", pid["NCC01"], 20_000_000, "0000002")
    mh(recent, pid["NCC02"], 5_000_000, "0000003")
    mh(recent, pid["NCC03"], 7_000_000, "0000004")
    if step == "ui":
        # Dữ liệu cho tests/live/ui/erp-174-shot.js: NCC01 bỏ địa chỉ KD từ 01/05/2026, NCC02 (chi nhánh) ngừng hoạt động.
        risky("0109999998", "abandoned", "2026-05-01")
        risky("0108888888", "closed", "2026-01-01")
        print("cid", cid)
        sys.exit(0)
    # 1) Thêm tay: MST sai, trùng.
    risky("01099", expect=400)
    r1 = risky(" 0109 999 998 ", "abandoned", "2026-05-01")["id"]
    risky("0109999998", expect=409)
    risky("0109999998", "xyz", expect=400)
    # 2) Nhập Excel: xem trước báo lỗi, nhập dòng đúng.
    cols = ["Mã số thuế", "Tên doanh nghiệp", "Loại rủi ro", "Ngày thông báo", "Nguồn / số văn bản"]
    r = imp_x = call("POST", "/import/risky-taxpayers?apply=false&replace=false",
                     files=rr(xlsx(cols, [["0108888888", "NCC ngung hoat dong", "Ngừng hoạt động", "01/01/2026", "TB 45/CT"], ["123", "Sai", "", "", ""]])))
    check(r["created"] == 1 and r["errors"] == 1, "xem trước: 1 mới, 1 lỗi MST")
    r = call("POST", "/import/risky-taxpayers?apply=true&replace=false", files=rr(xlsx(cols, [["0108888888", "NCC ngung hoat dong", "Ngừng hoạt động", "01/01/2026", "TB 45/CT"]])))
    check(r["applied"] and r["created"] == 1, "nhập Excel 1 MST")
    lst = {x["tax_code"]: x for x in call("GET", "/risky-taxpayers")}
    check(lst["0109999998"]["risk_kind"] == "abandoned" and lst["0109999998"]["partner_codes"] == "NCC01" and lst["0109999998"]["purchases_after"] == 1
          and lst["0108888888"]["risk_kind"] == "closed" and lst["0108888888"]["partner_codes"] == "NCC02", f"danh sách: đối tượng trùng MST, số HĐ sau ngày TB ({lst})")
    # 3) Kiểm tra khi lập chứng từ mua.
    c2 = call("GET", f"/risky-taxpayers/check?partnerId={pid['NCC02']}")
    check(c2["risky"] and c2["entry"]["tax_code"] == "0108888888" and c2["entry"]["label"].startswith("Ngừng hoạt động"), "NCC02 (chi nhánh) khớp MST 10 số")
    check(not call("GET", f"/risky-taxpayers/check?partnerId={pid['NCC03']}")["risky"], "NCC03 không rủi ro")
    # 4) Báo cáo hoá đơn mua vào.
    today = datetime.date.today().isoformat()
    rep = call("GET", f"/reports/risky-purchases?from=2026-01-01&to={today}")
    rows = {x["invoice_no"]: x for x in rep["rows"]}
    check(set(rows) == {"0000001", "0000002", "0000003"} and not rows["0000001"]["after_notice"] and rows["0000002"]["after_notice"]
          and rows["0000003"]["after_notice"] and rep["vat_after_notice"] == 2_500_000, f"báo cáo: 3 HĐ, thuế sau ngày TB 2,5tr ({rep['vat_after_notice']})")
    todo = {x["key"]: x for x in call("GET", "/todo")["items"]}
    check("risky-purchases" in todo and todo["risky-purchases"]["count"] >= 1, "việc cần làm: HĐ mua của NCC rủi ro")
    # 5) Hộp hoá đơn đầu vào: cờ rủi ro.
    sql(f"insert into input_invoices(company_id, seller_tax_code, seller_name, invoice_no, invoice_date, net_amount, vat_amount, total_amount) "
        f"values ({cid}, '0109999998', 'NCC bo dia chi', '0000009', '2026-06-20', 1000000, 100000, 1100000), "
        f"({cid}, '0107777777', 'NCC binh thuong', '0000010', '2026-06-20', 1000000, 100000, 1100000)")
    inbox = {x["invoice_no"]: x for x in call("GET", "/input-invoices?from=2026-06-01&to=2026-06-30")}
    check(inbox["0000009"]["risk"] == "Bỏ địa chỉ kinh doanh" and inbox["0000010"]["risk"] is None, "hộp hoá đơn đầu vào: cờ rủi ro")
    # 6) Gỡ NCC01 khỏi danh sách → không còn cảnh báo, báo cáo bỏ HĐ của NCC01.
    risky("0109999998", "abandoned", "2026-05-01", active=False, rid=r1)
    check(not call("GET", f"/risky-taxpayers/check?partnerId={pid['NCC01']}")["risky"], "gỡ NCC01: hết cảnh báo")
    rep = call("GET", f"/reports/risky-purchases?from=2026-01-01&to={today}")
    check([x["invoice_no"] for x in rep["rows"]] == ["0000003"], "báo cáo chỉ còn HĐ NCC02")
    # 7) Nhập lại với "thay toàn bộ": danh sách chỉ còn MST trong tệp.
    call("POST", "/import/risky-taxpayers?apply=true&replace=true", files=rr(xlsx(cols, [["0107777777", "NCC moi", "", "", ""]])))
    check([x["tax_code"] for x in call("GET", "/risky-taxpayers")] == ["0107777777"], "thay toàn bộ danh sách")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from input_invoices where company_id = {cid}; delete from risky_taxpayers where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)

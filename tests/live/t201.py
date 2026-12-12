# Thử live (154): đối chiếu hoá đơn mua với đơn mua — dung sai đơn giá / số lượng (tuỳ chọn đơn vị), hoá đơn lệch đã ghi sổ bị chặn thanh toán
# (phiếu chi từ hoá đơn, đề xuất / trả tiền hàng loạt, đối trừ, đối trừ tự động bỏ qua), việc cần làm, gỡ chặn (lý do, nhật ký), chặn lại,
# sửa hoá đơn đổi chênh lệch → gỡ chặn hết hiệu lực, hết lệch → hết chặn, tắt đối chiếu.
# Chạy: python -I tests/live/t201.py run | clean (run để lại dữ liệu cho ui/erp-201-shot.js).
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state201.json")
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



H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def imp(kind, headers, rows, apply=True):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false",
                files=(f"{kind}.xlsx", xlsx(headers, rows), "application/octet-stream"))






def order(lines, date="2026-03-02"):
    b = {"kind": "PO", "order_no": None, "order_date": date, "delivery_date": None, "partner_id": NCC, "description": "PO thu 201", "status": "open",
         "currency": "VND", "exchange_rate": 1,
         "lines": [dict({"description": None, "discount_rate": None, "discount_amount": None, "vat_rate": 10}, **l) for l in lines]}
    return call("POST", "/orders", b)["id"]


def mh(date, lines, post=True, vid=None, expect=200):
    b = {"voucher_type": "MH", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": NCC,
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"MH {date}",
         "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1,
         "lines": [{"item_id": it, "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                    "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q,
                    "unit_price": p, "order_line_id": ol} for it, q, p, ol in lines]}
    r = call("PUT" if vid else "POST", f"/trade-vouchers/{vid}" if vid else "/trade-vouchers", b, expect=expect)
    return vid or r["id"]


def issues(vid):
    return sql(f"select coalesce(match_issues, '') from vouchers where id = {vid}")


def settings(**kw):
    s = call("GET", "/system/settings")
    s.update(kw)
    return call("PUT", "/system/settings", s)


def open_inv():
    return {r["doc_no"]: r.get("blocked_reason") for r in call("GET", f"/cash/open-invoices?kind=payment&partnerId={NCC}")["rows"]}


def no(vid):
    return sql(f"select voucher_no from vouchers where id = {vid}")


def from_inv(vid, amount, expect=200):
    return call("POST", "/cash/from-invoices", {"kind": "payment", "partner_id": NCC, "debt_account": "331", "cash_account": "1111", "bank_account_id": None,
                                                "date": "2026-03-20", "description": None,
                                                "items": [{"invoice_voucher_id": vid, "opening_invoice_id": None, "amount": amount}]}, expect=expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T201", "name": "Don vi thu doi chieu hoa don mua", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    NCC = call("POST", "/partners", {"code": "NCC01", "name": "Nha cung cap mot", "is_supplier": True, "is_active": True})["id"]
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    V1 = call("POST", "/items", dict(base, code="VT1", name="Vat tu mot"))["id"]
    V2 = call("POST", "/items", dict(base, code="VT2", name="Vat tu hai"))["id"]
    V3 = call("POST", "/items", dict(base, code="VT3", name="Vat tu ba"))["id"]
    po = order([{"item_id": V1, "quantity": 10, "unit_price": 100_000}, {"item_id": V2, "quantity": 5, "unit_price": 200_000, "discount_rate": 10},
                {"item_id": V3, "quantity": 2, "unit_price": 500_000}])
    OL = {l["item_id"]: l["id"] for l in call("GET", f"/orders/{po}")["lines"]}

    # 0) Chưa bật đối chiếu: hoá đơn lệch không bị gì.
    m0 = mh("2026-03-03", [(V3, 1, 900_000, OL[V3])])
    check(issues(m0) == "", "chưa bật: không đối chiếu")
    call("DELETE", f"/trade-vouchers/{m0}")
    call("PUT", "/system/settings", dict(call("GET", "/system/settings"), match_price_percent=101), expect=400)
    s = settings(invoice_match=True, match_price_percent=5, match_qty_percent=0)
    check(s["invoice_match"] and float(s["match_price_percent"]) == 5, "bật đối chiếu, dung sai giá 5%, SL 0%")

    # 1) Trong dung sai: VT1 6 × 104.000 (+4%), VT2 giá sau chiết khấu bằng đơn (180.000) → khớp.
    m1 = mh("2026-03-05", [(V1, 6, 104_000, OL[V1]), (V2, 5, 180_000, OL[V2])])
    check(issues(m1) == "", "trong dung sai: khớp")
    # 2) Luỹ kế số lượng: VT1 thêm 5 (6 + 5 = 11 > 10) → chặn.
    m2 = mh("2026-03-06", [(V1, 5, 100_000, OL[V1])])
    check("số lượng đã lên hoá đơn 11 (hoá đơn trước 6) vượt số đặt 10" in issues(m2), f"vượt số lượng: {issues(m2)}")
    # 3) Đơn giá +6% > 5% → chặn; lưu nháp có lệch chưa chặn thanh toán.
    m3 = mh("2026-03-07", [(V3, 2, 530_000, OL[V3])])
    check("đơn giá 530.000 cao hơn đơn mua 500.000 (+6%, dung sai 5%)" in issues(m3), f"vượt giá: {issues(m3)}")
    m4 = mh("2026-03-08", [(V3, 1, 800_000, OL[V3])], post=False)
    check(issues(m4) != "", "nháp cũng ghi chênh lệch")
    lst = {r["voucher_no"]: r for r in call("GET", "/trade-vouchers?type=MH&from=2026-01-01&to=2026-12-31")}
    check(lst[no(m2)]["payment_blocked"] and lst[no(m3)]["payment_blocked"] and not lst[no(m1)]["payment_blocked"], "danh sách: cột chặn thanh toán")
    d = call("GET", f"/trade-vouchers/{m2}")["header"]
    check(d["match_issues"] and d["payment_released_at"] is None, "chi tiết có chênh lệch")

    # 4) Các đường trả tiền theo hoá đơn.
    oi = open_inv()
    check(oi[no(m2)] and oi[no(m3)] and oi[no(m1)] is None and no(m4) not in oi, f"phiếu chi từ hoá đơn: đánh dấu chặn {oi}")
    due = {r["doc_no"]: r.get("blocked_reason") for r in call("GET", "/ap/due-invoices?dueBy=2027-12-31")["rows"]}
    check(due[no(m2)] and due[no(m1)] is None, "đề xuất thanh toán: đánh dấu chặn")
    e = from_inv(m2, 100_000, expect=400)
    check("chặn thanh toán" in e["message"], f"lập phiếu chi cho hoá đơn bị chặn → 400 ({e['message'][:80]})")
    call("POST", "/ap/pay-batch", {"account": "331", "cash_account": "1111", "bank_account_id": None, "date": "2026-03-20", "description": None,
                                   "items": [{"partner_id": NCC, "invoice_voucher_id": m3, "opening_invoice_id": None, "amount": 10_000}]}, expect=400)
    p1 = from_inv(m1, 500_000)
    check(p1["total"] == 500_000, "hoá đơn khớp vẫn trả được")
    # Chi tiền không theo hoá đơn rồi đối trừ: tay → chặn, tự động → bỏ qua hoá đơn bị chặn.
    pc = call("POST", "/vouchers", {"voucher_type": "PC", "voucher_no": None, "voucher_date": "2026-03-21", "posting_date": "2026-03-21", "partner_id": NCC,
                                    "partner_name": None, "partner_address": None, "contact_person": None, "description": "Tra truoc NCC",
                                    "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": "1111", "attachments_count": 0, "post": True,
                                    "lines": [{"debit_account": "331", "credit_account": "1111", "amount": 300_000, "description": "Tra NCC", "partner_id": NCC,
                                               "job_id": None, "vat_rate": None, "vat_base": None}]})["id"]
    call("POST", "/debt-settlements", {"account": "331", "partner_id": NCC, "items": [{"payment_voucher_id": pc, "invoice_voucher_id": m2, "opening_invoice_id": None,
                                                                                      "amount": 100_000}]}, expect=400)
    a = call("POST", "/debt-settlements/auto", {"account": "331", "partner_id": NCC, "apply": False})
    check(a["items"] and all(i["invoice_voucher_id"] == m1 for i in a["items"]), f"đối trừ tự động chỉ gợi ý hoá đơn không bị chặn {a['items']}")
    ws = call("GET", f"/debt-settlements/workspace?account=331&partnerId={NCC}")
    check(any(i["voucher_id"] == m2 and i["blocked"] for i in ws["invoices"]), "màn đối trừ: hoá đơn bị chặn có cờ")
    todo = [t for t in call("GET", "/todo")["items"] if t["key"] == "payment-blocked"]
    check(todo and todo[0]["count"] == 2, f"việc cần làm: 2 hoá đơn bị chặn {todo}")

    # 5) Gỡ chặn: cần lý do; sau gỡ chặn trả được; chặn lại.
    call("POST", f"/trade-vouchers/{m2}/payment-release", {"note": " "}, expect=400)
    call("POST", f"/trade-vouchers/{m1}/payment-release", {"note": "x"}, expect=400)
    call("POST", f"/trade-vouchers/{m2}/payment-release", {"note": "NCC giao du 1 cai, da nhan"})
    d = call("GET", f"/trade-vouchers/{m2}")["header"]
    check(d["payment_released_at"] and d["payment_release_note"] == "NCC giao du 1 cai, da nhan" and d["payment_released_by_name"], "đã gỡ chặn: người, lúc, lý do")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and action = 'payment-release'") == "1", "nhật ký gỡ chặn")
    call("POST", f"/trade-vouchers/{m2}/payment-release", {"note": "lai"}, expect=400)
    from_inv(m2, 100_000)
    check(open_inv()[no(m2)] is None, "sau gỡ chặn: trả tiền được")
    call("POST", f"/trade-vouchers/{m2}/payment-block", {})
    check(open_inv()[no(m2)], "chặn lại")
    call("POST", f"/trade-vouchers/{m2}/payment-release", {"note": "Chap nhan"})

    # 6) Sửa hoá đơn: chênh lệch đổi → gỡ chặn hết hiệu lực; giữ nguyên chênh lệch (sửa diễn giải) → giữ gỡ chặn; hết lệch → hết chặn.
    call("POST", f"/trade-vouchers/{m3}/payment-release", {"note": "Tang gia da thoa thuan"})
    mh("2026-03-07", [(V3, 2, 530_000, OL[V3])], vid=m3)
    check(sql(f"select payment_released_at is not null from vouchers where id = {m3}") == "t", "sửa không đổi chênh lệch: giữ gỡ chặn")
    mh("2026-03-07", [(V3, 2, 540_000, OL[V3])], vid=m3)
    check(sql(f"select payment_released_at is null from vouchers where id = {m3}") == "t" and "540.000" in issues(m3), "chênh lệch đổi: chặn lại")
    mh("2026-03-07", [(V3, 2, 520_000, OL[V3])], vid=m3)
    check(issues(m3) == "" and open_inv()[no(m3)] is None, "trong dung sai: hết chặn")
    # Ghi sổ hoá đơn nháp: tính lại luỹ kế lúc ghi sổ (VT3 đã 2 trên m3 → m4 thêm 1 vượt số đặt).
    mh("2026-03-08", [(V3, 1, 500_000, OL[V3])], post=False, vid=m4)
    call("POST", f"/trade-vouchers/{m4}/post")
    check("số lượng đã lên hoá đơn 3 (hoá đơn trước 2) vượt số đặt 2" in issues(m4), f"ghi sổ: tính lại luỹ kế {issues(m4)}")

    # 7) Tắt đối chiếu: hoá đơn lưu lại hết lệch (hoá đơn khác giữ nguyên tới khi lưu lại).
    settings(invoice_match=False)
    mh("2026-03-06", [(V1, 5, 100_000, OL[V1])], vid=m2)
    check(issues(m2) == "" and issues(m4) != "", "tắt: lưu lại thì xoá chênh lệch")
    settings(invoice_match=True)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from debt_settlements where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from warehouses where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)

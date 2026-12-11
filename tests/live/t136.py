import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: đánh lại số chứng từ — xem trước không đổi gì, xếp theo ngày, giữ số gõ tay (hoặc đánh lại cả số gõ tay), bỏ qua số đã có ở chứng từ
# tháng khác, kỳ khoá sổ (tháng chứng từ / tháng hạch toán) → chặn, đổi chéo số (hai bước), sổ cái / sổ kho / yêu cầu phê duyệt mang số mới,
# bộ đếm số tháng đặt về số cuối, nhật ký.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state136.json")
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


def v(t, date, no=None, post=True, posting=None, amount=1_000_000):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": no, "voucher_date": date, "posting_date": posting or date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {date}", "currency": "VND",
                                      "exchange_rate": 1, "bank_account_id": None, "header_account": "1111" if t in ("PT", "PC") else None, "attachments_count": 0,
                                      "post": post, "lines": [{"debit_account": "6421" if t == "PK" else None, "credit_account": "5113" if t == "PT" else "3388",
                                                               "amount": amount, "description": "x", "partner_id": None, "job_id": None}]})["id"]


def nk(date):
    return call("POST", "/trade-vouchers", {"voucher_type": "NK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                            "partner_name": None, "partner_address": None, "contact_person": None, "description": "NK thu 136",
                                            "header_account": None, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
                                            "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1,
                                            "lines": [{"item_id": st["item"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": None,
                                                       "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "order_line_id": None,
                                                       "quantity": 1, "unit_price": 100_000}]})["id"]


def renum(year, month, types=None, manual=False, apply=False, expect=200, to=None):
    body = {"year": year, "month": month, "types": types or [], "include_manual": manual, "apply": apply}
    if to:
        body["to_year"], body["to_month"] = to
    return call("POST", "/voucher-renumber", body, expect=expect)


def nos(ids):
    return [sql(f"select voucher_no from vouchers where id = {i}") for i in ids]


if step == "run":
    cid = call("POST", "/companies", {"code": "T136", "name": "Don vi thu danh lai so", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["item"] = call("POST", "/items", {"code": "HANG136", "name": "Hang thu", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                         "cost_method": "average"})["id"]; save()
    # Phiếu thu tháng 1 lập lộn ngày: 20/01 → 0001, 05/01 → 0002, 12/01 → 0003 (xoá sau), 08/01 → 0004, 15/01 (hạch toán 02/02) → 0005; số gõ tay 03/01.
    p20 = v("PT", "2026-01-20"); p05 = v("PT", "2026-01-05"); p12 = v("PT", "2026-01-12"); p08 = v("PT", "2026-01-08")
    p15 = v("PT", "2026-01-15", posting="2026-02-02"); tay = v("PT", "2026-01-03", no="PT-TAY-01")
    check(nos([p20, p05, p12, p08, p15]) == ["PT26010001", "PT26010002", "PT26010003", "PT26010004", "PT26010005"], "số tự sinh theo thứ tự lập")
    call("DELETE", f"/vouchers/{p12}")
    # Chứng từ tháng 2 mang số của tháng 1 (gõ tay) → tháng 1 phải bỏ qua số 0003.
    feb = v("PT", "2026-02-10", no="PT26010003")
    # Nhập kho lộn ngày (sổ kho) và phiếu kế toán nháp gửi duyệt (yêu cầu phê duyệt mang số).
    n20 = nk("2026-01-20"); n10 = nk("2026-01-10")
    check(nos([n20, n10]) == ["NK26010001", "NK26010002"], "nhập kho: 20/01 số 1, 10/01 số 2")
    admin = int(sql("select id from users where username = 'admin'"))
    call("POST", "/approval-rules", {"name": "Duyet PK", "doc_kind": "voucher", "doc_types": ["PK"], "min_amount": 0, "is_active": True, "note": None,
                                     "steps": [{"name": "Ke toan truong", "user_id": admin}]})
    k25 = v("PK", "2026-01-25", post=False); k06 = v("PK", "2026-01-06", post=False)
    call("POST", "/approvals/submit", {"voucher_id": k06, "note": None})
    check(sql(f"select doc_no from approval_requests where voucher_id = {k06}") == "PK26010002", "yêu cầu duyệt mang số PK26010002")

    # 1) Xem trước phiếu thu tháng 1: không đổi gì trong CSDL.
    r = renum(2026, 1, ["PT"])
    m = {x["id"]: x for x in r["rows"]}
    print("   ", [(x["old_no"], x["new_no"], x["state"]) for x in r["rows"]])
    check(r["total"] == 5 and r["changed"] == 4 and r["skipped_manual"] == 1 and not r["applied"], "xem trước: 5 phiếu, đổi 4, giữ 1 số gõ tay")
    check([m[i]["new_no"] for i in (p05, p08, p15, p20)] == ["PT26010001", "PT26010002", "PT26010004", "PT26010005"] and m[tay]["state"] == "manual",
          "theo ngày: 05→1, 08→2, 15→4 (bỏ qua 3 của phiếu tháng 2), 20→5; số gõ tay giữ")
    check(nos([p20, p05]) == ["PT26010001", "PT26010002"], "xem trước không ghi gì")
    rm = renum(2026, 1, ["PT"], manual=True)
    check({x["id"]: x["new_no"] for x in rm["rows"]}[tay] == "PT26010001" and rm["skipped_manual"] == 0, "cả số gõ tay: phiếu 03/01 thành PT26010001")

    # 2) Khoá sổ: tháng 1 khoá → chặn; tháng 2 khoá → chặn vì phiếu 15/01 hạch toán 02/02.
    call("PUT", "/periods/2026/1", {"locked": True})
    renum(2026, 1, ["PT"], apply=True, expect=400)
    call("PUT", "/periods/2026/1", {"locked": False})
    call("PUT", "/periods/2026/2", {"locked": True})
    e = renum(2026, 1, ["PT"], apply=True, expect=400)
    call("PUT", "/periods/2026/2", {"locked": False})
    check(nos([p20, p05]) == ["PT26010001", "PT26010002"], "bị chặn → số giữ nguyên")

    # 3) Đánh lại mọi loại tháng 1.
    r = renum(2026, 1, apply=True)
    check(r["applied"] and r["changed"] == 4 + 2 + 2, "đổi 4 phiếu thu + 2 nhập kho + 2 phiếu kế toán")
    check(nos([tay, p05, p08, p15, p20, feb]) == ["PT-TAY-01", "PT26010001", "PT26010002", "PT26010004", "PT26010005", "PT26010003"], "phiếu thu sau khi đánh lại")
    check(nos([n10, n20, k06, k25]) == ["NK26010001", "NK26010002", "PK26010001", "PK26010002"], "nhập kho, phiếu kế toán đổi chéo số")
    check(sql(f"select count(*) from ledger_entries l join vouchers x on x.id = l.voucher_id where x.company_id = {cid} and l.voucher_no <> x.voucher_no") == "0"
          and sql(f"select count(*) from ledger_entries where company_id = {cid} and voucher_no like 'PT2601%' and voucher_date < '2026-02-01'") == "8", "sổ cái mang số mới")
    check(sql(f"select string_agg(voucher_no, ',' order by voucher_no) from stock_entries where company_id = {cid}") == "NK26010001,NK26010002"
          and sql(f"select voucher_no from stock_entries where voucher_id = {n10}") == "NK26010001", "sổ kho mang số mới")
    check(sql(f"select doc_no from approval_requests where voucher_id = {k06}") == "PK26010001", "yêu cầu duyệt mang số mới")
    check(sql(f"select voucher_type||last_no from voucher_sequences where company_id = {cid} and period = '2601' order by 1") == "NK2\nPK2\nPT5", "bộ đếm số tháng = số cuối")
    check(nos([v("PT", "2026-01-31")]) == ["PT26010006"], "phiếu thu mới tháng 1 → PT26010006")
    check("PT26010001" in sql(f"select detail from audit_log where company_id = {cid} and action = 'renumber'"), "nhật ký ghi số cũ → số mới")
    again = renum(2026, 1, ["PT", "NK", "PK"])
    check(again["changed"] == 0, "xem trước lần nữa: không còn gì đổi")

    # 4) Tháng 1 – 2 một lần: phiếu tháng 2 mang số tháng 1 → PT26020001, số 0003 tháng 1 được dùng lại ngay (15→3, 20→4, 31→5).
    call("PUT", "/periods/2026/2", {"locked": True})
    renum(2026, 1, ["PT"], to=(2026, 2), apply=True, expect=400)
    call("PUT", "/periods/2026/2", {"locked": False})
    r = renum(2026, 1, ["PT"], to=(2026, 2), apply=True)
    check(r["changed"] == 4 and nos([feb, p15, p20]) == ["PT26020001", "PT26010003", "PT26010004"], "hai tháng: tháng 2 → PT26020001, tháng 1 lấp số 0003")
    check(sql(f"select voucher_type||period||':'||last_no from voucher_sequences where company_id = {cid} and voucher_type = 'PT' order by 1") == "PT2601:5\nPT2602:1",
          "bộ đếm từng tháng = số cuối")
    check(renum(2026, 1, to=(2026, 12))["changed"] == 0, "xem trước cả năm: không còn gì đổi")
    renum(2026, 3, to=(2026, 2), expect=400)
    renum(2026, 1, to=(2027, 1), expect=400)
    renum(2026, 13, expect=400)
    renum(2026, 1, ["XX"], expect=400)
    print("XONG")
elif step == "ui":
    # Chuẩn bị cho ui/erp-136-shot.js: thêm phiếu thu 02/01 (số PT26010006) → tháng 1 có 6 phiếu phải đổi số + 1 số gõ tay.
    H["X-Company-Id"] = str(st["cid"])
    check(nos([v("PT", "2026-01-02")]) == ["PT26010006"], "phiếu thu 02/01 → PT26010006")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from approval_requests where company_id = {cid}; delete from approval_rules where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; "
                  f"delete from voucher_sequences where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from approval_rules"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)

import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-ADVANCE-NEXT (a): hoá đơn riêng của dòng thuế GTGT (ký hiệu, số, ngày, tên + MST người bán / người mua) — giấy thanh toán tạm ứng
# nhiều người bán, phiếu kế toán / phiếu thu ghi tay; bảng kê mua vào / bán ra, chặn kê trùng, bút toán huỷ, bản in 04-TT.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state085.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, files=None):
    headers = dict(H)
    data = None
    if files is not None:
        boundary = uuid.uuid4().hex
        name, content = files
        data = (f"--{boundary}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\n"
                "Content-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + content + f"\r\n--{boundary}--\r\n".encode()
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
    return call("POST", f"/import/{kind}?apply=true&replace=false", files=(f"{kind}.xlsx", content))


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def inv(no=None, series=None, date=None, name=None, tax=None):
    return {"invoice_series": series, "invoice_no": no, "invoice_date": date, "invoice_partner_name": name, "invoice_tax_code": tax}


def vou(t, date, lines, partner, header=None, expect=200, vid=None):
    """lines: (nợ, có, tiền, diễn giải, thuế suất, giá chưa thuế, hoá đơn dict | None)"""
    body = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": "Thu 085", "currency": "VND", "exchange_rate": 1,
            "bank_account_id": None, "header_account": header, "attachments_count": 0, "post": True, "due_date": None,
            "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": ds, "partner_id": partner, "job_id": None,
                       "vat_rate": r, "vat_base": b, **(i or {})} for d, c, a, ds, r, b, i in lines]}
    r = call("PUT" if vid else "POST", f"/vouchers/{vid}" if vid else "/vouchers", body, expect=expect)
    return r["id"] if isinstance(r, dict) and "id" in r else r


def settle(pid, date, lines, diff="keep", expect=200):
    return call("POST", "/advances/settle", {"partner_id": pid, "account": None, "date": date, "description": None, "advances": None,
                                             "lines": [{"account": a, "amount": m, "vat_rate": r, "vat": v, "description": d, "job_id": None, **(i or {})}
                                                       for a, m, r, v, d, i in lines],
                                             "diff_action": diff, "cash_account": "1111" if diff == "refund" else None, "bank_account_id": None,
                                             "payroll_account": None, "attachments": 3}, expect=expect)


def vat_rows(side, voucher_id=None):
    rows = call("GET", f"/tax/vat-list?side={side}&from=2026-03-01&to=2026-03-31")["rows"]
    return [r for r in rows if voucher_id is None or r["voucher_id"] == voucher_id]


if step == "run":
    cid = call("POST", "/companies", {"code": "T085", "name": "Don vi thu hoa don dong thue", "tax_code": "0300000085", "address": None, "phone": None,
                                      "email": None, "director": "Giam Doc", "chief_accountant": "Ke Toan Truong", "cashier": None, "start_date": "2026-01-01",
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Mã số thuế", "Nhân viên", "Khách hàng", "Nhà cung cấp"],
                         [["NV01", "Nguyen Van An", "", "x", "", ""], ["KS01", "Khach san Bien Xanh", "0312345678", "", "", "x"],
                          ["NCC01", "Cong ty Van phong pham Sao Mai", "0311111111", "", "", "x"], ["KH01", "Khach le", "", "", "x", ""]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    nv, ks, ncc, kh = pid["NV01"], pid["KS01"], pid["NCC01"], pid["KH01"]
    st.update(pid=pid); save()

    vou("PT", "2026-01-05", [("1111", "4111", 500_000_000, "Gop von", None, None, None)], None, "1111")
    adv = vou("PC", "2026-03-01", [("141", "1111", 10_000_000, "Tam ung cong tac", None, None, None)], nv, "1111")

    # 1) Giấy thanh toán tạm ứng: 2 hoá đơn của 2 người bán + 1 khoản không hoá đơn.
    settle(nv, "2026-03-10", [("6427", 2_000_000, 10, 200_000, "Khach san 2 dem", inv("123", "c26tab", "2026-03-05", None, "0312345678"))], expect=400)
    settle(nv, "2026-03-10", [("6427", 2_000_000, 10, 200_000, "Khach san", inv("123", None, None, "KS", "031234567"))], expect=400)
    settle(nv, "2026-03-10", [("6428", 300_000, None, 0, "Gui xe", inv("55", None, None, "Bai xe", None))], expect=400)
    s = settle(nv, "2026-03-10", [
        ("6427", 2_000_000, 10, 200_000, "Khach san 2 dem", inv("0000123", " c26tab ", "2026-03-05", "Khach san Bien Xanh", "0312345678")),
        ("6427", 500_000, 8, 40_000, "Taxi san bay", inv("0004567", "1C26TXX", "2026-03-06", "Cong ty Taxi Vang", "0109876543-001")),
        ("6428", 300_000, None, 0, "Gui xe", None)])
    pk = s["voucher_id"]
    st.update(pk=pk); save()
    d = call("GET", f"/vouchers/{pk}")
    tax = [l for l in d["lines"] if l["debit_account"] == "1331"]
    check(len(tax) == 2 and tax[0]["invoice_no"] == "0000123" and tax[0]["invoice_series"] == "C26TAB" and tax[0]["invoice_date"][:10] == "2026-03-05"
          and tax[0]["invoice_partner_name"] == "Khach san Bien Xanh" and tax[0]["invoice_tax_code"] == "0312345678"
          and tax[1]["invoice_tax_code"] == "0109876543-001" and tax[0]["partner_id"] == nv,
          "dòng thuế mang hoá đơn + người bán (vế 141 vẫn theo nhân viên)")
    check(all(l["invoice_no"] is None for l in d["lines"] if l["debit_account"] != "1331"), "dòng chi phí không mang hoá đơn")

    rows = vat_rows("in", pk)
    got = sorted((r["invoice_series"], r["invoice_no"], r["invoice_date"][:10], r["partner_name"], r["tax_code"], r["vat_rate"], r["net"], r["vat"]) for r in rows)
    check(got == [("1C26TXX", "0004567", "2026-03-06", "Cong ty Taxi Vang", "0109876543-001", 8, 500_000, 40_000),
                  ("C26TAB", "0000123", "2026-03-05", "Khach san Bien Xanh", "0312345678", 10, 2_000_000, 200_000)],
          f"bảng kê mua vào kê theo người bán, không theo nhân viên ({got})")

    # 2) Lưu lại chính phiếu (không tự báo trùng), sửa hoá đơn qua màn chứng từ.
    lines = [(l["debit_account"], l["credit_account"], int(l["amount"]), l["description"], l["vat_rate"], l["vat_base"],
              inv(l["invoice_no"], l["invoice_series"], (l["invoice_date"] or "")[:10] or None, l["invoice_partner_name"], l["invoice_tax_code"])
              if l["invoice_no"] else None) for l in d["lines"]]
    vou("PK", "2026-03-10", lines, nv, vid=pk)
    check(len(vat_rows("in", pk)) == 2, "lưu lại phiếu kế toán giữ hoá đơn dòng thuế")

    # 3) Chặn kê trùng: cùng MST + số (bỏ số 0 đầu) + ký hiệu ở chứng từ khác; khác ký hiệu thì được.
    e = vou("PC", "2026-03-12", [("1331", None, 200_000, "Thue", 10, 2_000_000, inv("123", "c26tab", None, "Khach san Bien Xanh", "0312345678"))], nv, "1111", expect=400)
    check("đã kê ở chứng từ" in e["message"] and d["header"]["voucher_no"] in e["message"], f"báo trùng hoá đơn ({e['message']})")
    ok_other = vou("PC", "2026-03-12", [("1331", None, 100_000, "Thue", 10, 1_000_000, inv("123", "C26TBB", None, "Khach san Bien Xanh", "0312345678"))], nv, "1111")
    check(len(vat_rows("in", ok_other)) == 1, "khác ký hiệu không coi là trùng")

    # 4) Trùng với hoá đơn mua hàng (MH) của nhà cung cấp cùng MST.
    item = call("POST", "/items", {"code": "VPP", "name": "Van phong pham", "unit": "Hop", "item_type": "service", "group_id": None, "inventory_account": None,
                                   "revenue_account": None, "cogs_account": None, "expense_account": "6428", "vat_rate": 10, "sale_price": 0, "purchase_price": 0,
                                   "min_stock": 0, "cost_method": "average", "barcode": None, "note": None, "is_active": True})["id"]
    mh = call("POST", "/trade-vouchers", {"voucher_type": "MH", "voucher_date": "2026-03-15", "posting_date": "2026-03-15", "partner_id": ncc,
                                          "header_account": "331", "currency": "VND", "exchange_rate": 1, "post": True, "description": "Mua VPP",
                                          "invoice_series": "C26TSM", "invoice_no": "0000999", "invoice_date": "2026-03-15",
                                          "lines": [{"item_id": item, "warehouse_id": None, "quantity": 1, "unit_price": 1_000_000, "vat_rate": 10}]})["id"]
    e = vou("PK", "2026-03-16", [("1331", "141", 100_000, "Thue VPP", 10, 1_000_000, inv("999", "C26TSM", None, "Sao Mai", "0311111111"))], nv, expect=400)
    check("đã kê ở chứng từ MH" in e["message"], f"báo trùng hoá đơn mua hàng ({e['message']})")

    # 5) Lỗi nhập: hoá đơn ở dòng không phải thuế, MST sai.
    e = vou("PK", "2026-03-16", [("6428", "141", 100_000, "x", None, None, inv("1", None, None, "A", None))], nv, expect=400)
    check("chỉ ghi ở dòng thuế GTGT" in e["message"], "hoá đơn ở dòng chi phí bị từ chối")
    vou("PK", "2026-03-16", [("1331", "141", 100_000, "x", 10, 1_000_000, inv("1", None, None, "A", "12-34"))], nv, expect=400)

    # 6) Đầu ra: phiếu thu bán lẻ Có 33311 ghi người mua có MST.
    pt = vou("PT", "2026-03-18", [("1111", "5113", 3_000_000, "Dich vu", None, None, None),
                                  ("1111", "33311", 300_000, "Thue GTGT", 10, 3_000_000, inv("0000088", "C26TDV", "2026-03-18", "Cong ty Mua Hang", "0315555555"))], kh, "1111")
    out = vat_rows("out", pt)
    check(len(out) == 1 and out[0]["partner_name"] == "Cong ty Mua Hang" and out[0]["tax_code"] == "0315555555" and out[0]["invoice_no"] == "0000088"
          and out[0]["vat"] == 300_000, f"bảng kê bán ra kê theo người mua ghi ở dòng ({out})")
    # Dòng thuế không ghi hoá đơn riêng: vẫn theo đầu chứng từ như trước.
    plain = vou("PK", "2026-03-20", [("1331", "331", 50_000, "Thue", 10, 500_000, None)], ks)
    pr = vat_rows("in", plain)
    check(len(pr) == 1 and pr[0]["partner_name"] == "Khach san Bien Xanh" and pr[0]["tax_code"] == "0312345678" and pr[0]["invoice_no"] is None,
          "dòng thuế không có hoá đơn riêng kê theo đối tượng chứng từ")

    # 7) Bút toán huỷ phiếu kế toán của giấy thanh toán → kê lại hoá đơn ở chứng từ khác được.
    rv = call("POST", f"/vouchers/{ok_other}/reverse", {"date": "2026-03-25", "description": None})
    again = vou("PC", "2026-03-26", [("1331", None, 100_000, "Thue", 10, 1_000_000, inv("123", "C26TBB", None, "Khach san Bien Xanh", "0312345678"))], nv, "1111")
    check(again is not None, "chứng từ đã huỷ bằng bút toán huỷ không chặn kê lại hoá đơn")

    # 8) Bản in 04-TT ghi số hoá đơn, người bán.
    pdf = call("GET", f"/advances/settlements/{s['id']}/pdf")
    check(isinstance(pdf, bytes) and pdf[:4] == b"%PDF", "in 04-TT")
    try:
        from pypdf import PdfReader
        text = " ".join(p.extract_text() for p in PdfReader(io.BytesIO(pdf)).pages)
        check("C26TAB-0000123" in text and "Khach san Bien Xanh" in text, "04-TT ghi hoá đơn + người bán ở dòng thuế")
    except ImportError:
        print("    (bỏ qua đọc PDF: chưa cài pypdf)")

    # 9) Bút toán huỷ kê âm dòng thuế của chứng từ gốc; tổng bảng kê mua vào tháng 3 khớp số phát sinh thuần sổ 133.
    neg = vat_rows("in", rv["id"])
    check(len(neg) == 1 and neg[0]["vat"] == -100_000 and neg[0]["net"] == -1_000_000 and neg[0]["invoice_no"] == "123"
          and neg[0]["partner_name"] == "Khach san Bien Xanh", f"bút toán huỷ kê âm hoá đơn của chứng từ gốc ({neg})")
    allin = vat_rows("in")
    led = int(sql(f"select coalesce(sum(debit - credit),0)::bigint from ledger_entries where company_id = {cid} and account like '133%' "
                  f"and posting_date between '2026-03-01' and '2026-03-31'"))
    total = int(sum(r["vat"] for r in allin))
    print("    bảng kê vào:", [(r["voucher_no"], r["invoice_no"], r["partner_name"], r["vat"]) for r in allin], "sổ 133 thuần:", led)
    check(total == led == 200_000 + 40_000 + 100_000 - 100_000 + 100_000 + 100_000 + 50_000, f"tổng thuế bảng kê vào {total} = sổ 133 {led}")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from advance_settlements where company_id = {cid}; delete from debt_settlements where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)

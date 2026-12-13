# Thử live (157): chiết khấu thương mại theo doanh số — tuỳ chọn TK, thoả thuận (kiểm điều khoản, duyệt / bỏ duyệt / đóng, nhân bản), căn cứ (trừ trả lại,
# giảm giá trong kỳ; phạm vi hàng; bỏ dịch vụ bên mua), trích trước hằng tháng (bước cuối kỳ, ghi giảm, chặn chạy lại khi kỳ đã quyết toán), quyết toán
# bên bán bằng hoá đơn điều chỉnh kèm bảng kê (TK chiết khấu do đơn vị chọn, hoàn nhập trích trước) và trừ trên hoá đơn kỳ sau (không vượt giá trị theo
# thuế suất, hoá đơn điện tử có dòng chiết khấu thương mại), bên mua thành giảm giá hàng mua theo bảng kê, chốt kỳ không đạt, chặn sửa / xoá chứng từ liên
# quan, huỷ quyết toán, tiến độ, việc cần làm.
# Chạy: python -I tests/live/t204.py run | clean (run để lại dữ liệu cho ui/erp-204-shot.js).
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state204.json")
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


def trade(t, d, partner, lines, price_only=False, expect=200, inv=None):
    """lines: (item, qty, price, vat, src_line)."""
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": d, "posting_date": d, "partner_id": partner,
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {d}",
         "header_account": None, "invoice_series": "C26TAA" if inv else None, "invoice_no": inv, "invoice_date": d if inv else None, "due_date": None,
         "order_id": None, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "price_only": price_only,
         "lines": [{"item_id": it, "warehouse_id": None if price_only else st["wh"], "to_warehouse_id": None, "description": None, "vat_rate": vat,
                    "discount_rate": None, "discount_amount": None, "account": acc[0] if acc else None, "job_id": None, "quantity": q,
                    "unit_price": p, "order_line_id": None, "source_line_id": src} for it, q, p, vat, src, *acc in lines]}
    r = call("POST", "/trade-vouchers", b, expect=expect)
    return r["id"] if expect == 200 else r


def line_of(vid, n=0):
    return call("GET", f"/trade-vouchers/{vid}")["lines"][n]["id"]


def gl(vid):
    return sql(f"select coalesce(string_agg(debit_account||'/'||credit_account||':'||amount::bigint, ' ' order by debit_account, credit_account), '') from voucher_lines where voucher_id = {vid}")


def settings(**kw):
    s = call("GET", "/system/settings")
    s.update(kw)
    return call("PUT", "/system/settings", s)


def agreement(code, side, partner, frm, to, settle, basis, tm, vt, tiers, scope=None, deduct=True, expect=200):
    b = {"code": code, "name": f"Chiet khau {code}", "side": side, "partner_id": partner, "contract_id": None, "valid_from": frm, "valid_to": to,
         "settle_period": settle, "basis": basis, "deduct_returns": deduct, "tier_method": tm, "value_type": vt, "note": None,
         "tiers": [{"threshold": t, "value": v} for t, v in tiers], "scope": scope or []}
    r = call("POST", "/rebates", b, expect=expect)
    return r["id"] if expect == 200 else r


def accrual(action, m, expect=200):
    return call("POST", f"/period-end/{action}", {"job": "rebate-accrual", "year": 2026, "month": m}, expect)


def settle(aid, pf, method, expect=200, **kw):
    b = dict({"period_from": pf, "method": method, "settle_date": None, "invoice_voucher_id": None, "invoice_series": None, "invoice_no": None,
              "invoice_date": None, "note": None}, **kw)
    return call("POST", f"/rebates/{aid}/settle", b, expect)


if step == "run":
    cid = call("POST", "/companies", {"code": "T204", "name": "Don vi thu chiet khau doanh so", "tax_code": "0109999204", "address": "1 Duong Thu", "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    st["wh"] = int(sql(f"select min(id) from warehouses where company_id = {cid}"))
    P = {}
    for code, name, cus in (("KH01", "Khach hang 1", True), ("KH02", "Khach hang 2", True), ("NCC01", "Nha cung cap", False)):
        P[code] = call("POST", "/partners", {"code": code, "name": name, "is_customer": cus, "is_supplier": not cus, "is_active": True,
                                             "tax_code": "0300000001" if code == "KH01" else None,
                                             "address": "2 Duong Mua"})["id"]
    G1 = call("POST", "/item-groups", {"code": "G1", "name": "Nhom 1", "is_active": True})["id"]
    base = {"unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True, "cost_method": "average"}
    A = call("POST", "/items", dict(base, code="A", name="Hang A", group_id=G1))["id"]
    HB = call("POST", "/items", dict(base, code="HB", name="Hang HB", vat_rate=8))["id"]
    DV = call("POST", "/items", dict(base, code="DV", name="Dich vu", item_type="service"))["id"]
    st.update(P=P, A=A, HB=HB); save()

    # ---- Tuỳ chọn đơn vị: TK chiết khấu bên bán, TK trích trước (TK chi tiết đang dùng, đủ cặp, khác nhau).
    check(call("GET", "/system/settings")["rebate_sale_account"] is None, "đơn vị mới: chưa chọn TK chiết khấu thương mại")
    for kw in ({"rebate_sale_account": "521"}, {"rebate_sale_account": "9999"}, {"rebate_accrual_debit": "5211", "rebate_accrual_credit": None},
               {"rebate_accrual_debit": "3388", "rebate_accrual_credit": "3388"}):
        s = call("GET", "/system/settings"); s.update(kw)
        call("PUT", "/system/settings", s, expect=400)
    settings(rebate_sale_account="5211", rebate_accrual_debit="5211", rebate_accrual_credit="3388")
    check(call("GET", "/system/settings")["rebate_accrual_credit"] == "3388", "lưu TK chiết khấu 5211, trích trước Nợ 5211 / Có 3388")

    # ---- Số liệu: mua (NCC01), bán Q1 cho KH01 / KH02.
    mh1 = trade("MH", "2026-01-05", P["NCC01"], [(A, 300, 60_000, 10, None)], inv="0000011")
    mh2 = trade("MH", "2026-01-06", P["NCC01"], [(HB, 100, 120_000, 8, None)], inv="0000012")
    trade("MH", "2026-01-07", P["NCC01"], [(DV, 1, 1_000_000, 10, None, "6422")], inv="0000013")
    trade("TM", "2026-02-01", P["NCC01"], [(A, 20, 60_000, 10, line_of(mh1))])
    hd1 = trade("HD", "2026-01-15", P["KH01"], [(A, 100, 100_000, 10, None)])
    hd2 = trade("HD", "2026-02-10", P["KH01"], [(HB, 50, 200_000, 8, None)])
    trade("HD", "2026-03-05", P["KH01"], [(DV, 1, 5_000_000, 10, None)])            # dịch vụ: ngoài phạm vi
    trade("HD", "2026-02-20", P["KH02"], [(A, 60, 100_000, 10, None)])
    trade("TL", "2026-03-10", P["KH01"], [(A, 10, 100_000, 10, line_of(hd1))])      # trả lại 1.000.000
    trade("TL", "2026-03-12", P["KH01"], [(HB, 1, 500_000, 8, None)], price_only=True)  # giảm giá 500.000

    # ---- Thoả thuận: kiểm điều khoản.
    agreement("X1", "sale", P["KH01"], "2026-01-01", "2026-06-30", "quarter", "amount", "all", "per_unit", [(0, 1)], expect=400)   # tiền/đơn vị cần SL
    agreement("X1", "sale", P["KH01"], "2026-01-01", "2026-06-30", "quarter", "amount", "step", "lump", [(0, 1)], expect=400)      # cố định + luỹ tiến
    agreement("X1", "sale", P["KH01"], "2026-01-01", "2026-06-30", "quarter", "amount", "all", "percent", [], expect=400)          # không bậc
    agreement("X1", "sale", P["NCC01"], "2026-01-01", "2026-06-30", "quarter", "amount", "all", "percent", [(0, 1)], expect=400)   # không phải khách
    agreement("X1", "purchase", P["NCC01"], "2026-01-01", "2026-06-30", "quarter", "amount", "all", "percent", [(0, 1)],
              scope=[{"item_id": DV, "item_group_id": None}], expect=400)                                                          # dịch vụ bên mua
    agreement("X1", "sale", P["KH01"], "2026-01-01", "2026-06-30", "quarter", "amount", "all", "percent", [(0, 101)], expect=400)  # > 100%
    ck1 = agreement("CK1", "sale", P["KH01"], "2026-01-01", "2026-06-30", "quarter", "amount", "all", "percent",
                    [(10_000_000, 2), (20_000_000, 3)], scope=[{"item_id": None, "item_group_id": G1}, {"item_id": HB, "item_group_id": None}])
    agreement("CK1", "sale", P["KH02"], "2026-01-01", "2026-06-30", "quarter", "amount", "all", "percent", [(0, 1)], expect=400)   # trùng số
    ck2 = agreement("CK2", "sale", P["KH02"], "2026-01-01", "2026-12-31", "whole", "quantity", "step", "per_unit", [(10, 1_000), (50, 2_000)], deduct=False)
    ck3 = agreement("CK3", "sale", P["KH02"], "2026-01-01", "2026-03-31", "month", "amount", "all", "lump", [(1_000_000_000, 50_000_000)])
    ckm = agreement("CKM", "purchase", P["NCC01"], "2026-01-01", "2026-03-31", "whole", "amount", "all", "percent", [(0, 1)])
    st.update(ck1=ck1, ck2=ck2, ck3=ck3, ckm=ckm); save()
    settle(ck1, "2026-01-01", "adjust", expect=409, settle_date="2026-04-05")                       # chưa duyệt
    for a in (ck1, ck2, ck3, ckm):
        call("POST", f"/rebates/{a}/approve")
    b = call("GET", f"/rebates/{ck1}")
    call("PUT", f"/rebates/{ck1}", dict(b["agreement"], tiers=b["tiers"], scope=b["scope"]), expect=409)        # đã duyệt: không sửa
    check(call("POST", f"/rebates/{ck1}/unapprove")["status"] == "draft", "bỏ duyệt khi chưa quyết toán / trích trước")
    call("POST", f"/rebates/{ck1}/approve")
    check([p["from"][:10] for p in b["periods"]] == ["2026-01-01", "2026-04-01"] and b["periods"][0]["state"] == "due", "kỳ quý: Q1 đến hạn, Q2")

    # ---- Trích trước tháng 1–3 (Nợ 5211 / Có 3388 theo KH): T1 200.000 (bậc 2% trên 10tr); T2 +400.000 (3% trên 20tr) + CK2 60.000; T3 −230.000.
    pv = call("GET", "/period-end/preview?job=rebate-accrual&year=2026&month=1")
    check(pv["total"] == 200_000, f"trích trước T1 200.000 ({pv['total']}, {pv['notes']})")
    accrual("run", 1)
    accrual("run", 2)
    accrual("run", 3)
    v2 = sql(f"select voucher_id from period_jobs where company_id = {cid} and job = 'rebate-accrual' and month = 2")
    check(gl(v2) == "5211/3388:400000 5211/3388:60000", f"T2: CK1 +400.000, CK2 +60.000 ({gl(v2)})")
    v3 = sql(f"select voucher_id from period_jobs where company_id = {cid} and job = 'rebate-accrual' and month = 3")
    check(gl(v3) == "3388/5211:230000", f"T3: ghi giảm 230.000 ({gl(v3)})")
    check(sql(f"select voucher_type from vouchers where id = {v3}") == "CT", "chứng từ trích trước loại CT")
    accrual("undo", 2, expect=400)                                                                    # còn tháng 3

    # ---- Xem trước Q1 CK1: căn cứ 20tr − trả lại 1tr − giảm giá 0,5tr = 18,5tr → 2% = 370.000; chia 9tr : 10tr.
    pv = call("GET", f"/rebates/{ck1}/preview?periodFrom=2026-01-01")
    check(pv["basis_amount"] == 18_500_000 and pv["deduct"] == 1_500_000 and pv["rebate"] == 370_000 and pv["tier_threshold"] == 10_000_000,
          f"căn cứ {pv['basis_amount']}, trừ {pv['deduct']}, chiết khấu {pv['rebate']}")
    check(sorted((l["item_code"], l["rebate"], l["vat"]) for l in pv["lines"]) == [("A", 175_263, 17_526), ("HB", 194_737, 15_579)],
          f"bảng kê: {[(l['item_code'], l['rebate'], l['vat']) for l in pv['lines']]}")
    check(pv["accrued"] == 370_000 and pv["next_threshold"] == 20_000_000 and pv["to_next"] == 1_500_000, "đã trích 370.000; còn 1,5tr đến bậc 3%")
    settle(ck1, "2026-01-01", "none", expect=400, settle_date="2026-04-05")                       # đạt bậc: không chốt "không có"
    settle(ck1, "2026-01-01", "adjust", expect=400, settle_date="2026-02-01")                     # trước hoá đơn cuối bảng kê
    settle(ck1, "2026-01-01", "adjust", expect=400, settle_date="2026-03-20")                     # trước tháng trích trước cuối
    r = settle(ck1, "2026-01-01", "adjust", settle_date="2026-04-05")
    check(r["rebate"] == 370_000 and r["vat"] == 33_105 and len(r["vouchers"]) == 1 and r["reversal_voucher_id"], "quyết toán Q1: 370.000 + thuế 33.105")
    tl = r["vouchers"][0]
    check(gl(tl) == "33311/131:33105 5211/131:370000", f"giảm giá hàng bán ghi Nợ 5211 ({gl(tl)})")
    check(sql(f"select voucher_type||price_only||status from vouchers where id = {tl}") == "TLtrueposted", "chứng từ TL chỉ giảm giá, đã ghi sổ")
    check(gl(r["reversal_voucher_id"]) == "3388/5211:370000", f"hoàn nhập trích trước ({gl(r['reversal_voucher_id'])})")
    settle(ck1, "2026-01-01", "adjust", expect=409, settle_date="2026-04-05")
    sid1 = call("GET", f"/rebates/{ck1}")["periods"][0]["settlement"]["id"]
    bk = call("GET", f"/rebates/settlements/{sid1}")
    check(len(bk["lines"]) == 2 and bk["head"]["rebate_amount"] == 370_000 and bk["current_basis_amount"] == 18_500_000, "bảng kê lưu 2 dòng hoá đơn")
    # Bảng kê kèm hoá đơn điều chỉnh (điểm b khoản 5 Điều 10 TT 91/2026) — 178: số hoá đơn, chiết khấu, thuế điều chỉnh, cộng.
    wb = openpyxl.load_workbook(io.BytesIO(call("GET", f"/rebates/settlements/{sid1}/list.xlsx", raw=True)))
    vals = [list(row) for row in wb.active.iter_rows(values_only=True)]
    tot = next(row for row in vals if row[0] == "Cộng")
    check(vals[0][0] == "BẢNG KÊ CÁC HOÁ ĐƠN ĐIỀU CHỈNH DO CHIẾT KHẤU THƯƠNG MẠI" and "chưa phát hành" in vals[1][0]
          and sum(1 for row in vals if isinstance(row[0], int)) == 2 and tot[7] == 370_000 and tot[9] == 33_105 and tot[10] == 403_105
          and any("điểm b khoản 5 Điều 10" in str(row[0]) for row in vals), f"Excel bảng kê chiết khấu: 2 dòng, cộng 370.000 + 33.105 ({tot})")
    # Chặn: sửa / bỏ ghi sổ chứng từ do quyết toán lập, hoá đơn trong bảng kê; chạy lại trích trước tháng có kỳ đã quyết toán; bỏ duyệt.
    call("POST", f"/trade-vouchers/{tl}/unpost", expect=400)
    call("POST", f"/trade-vouchers/{hd2}/unpost", expect=409)
    accrual("undo", 3, expect=409)
    call("POST", f"/rebates/{ck1}/unapprove", expect=409)
    # Hoá đơn phát sinh sau quyết toán trong kỳ: căn cứ hiện nay lệch với lúc quyết toán.
    hd4 = trade("HD", "2026-03-25", P["KH01"], [(A, 10, 100_000, 10, None)])
    check(call("GET", f"/rebates/settlements/{sid1}")["current_basis_amount"] == 19_500_000, "căn cứ tính lại hiện nay 19,5tr (lệch sau quyết toán)")

    # ---- Huỷ quyết toán, quyết toán lại bằng cách trừ trên hoá đơn kỳ sau.
    call("DELETE", f"/rebates/settlements/{sid1}", expect=204)
    check(sql(f"select count(*) from vouchers where id in ({tl}, {r['reversal_voucher_id']})") == "0", "huỷ quyết toán xoá chứng từ giảm giá + hoàn nhập")
    hd5 = trade("HD", "2026-04-02", P["KH01"], [(A, 1, 100_000, 10, None)])
    hd6 = trade("HD", "2026-04-03", P["KH01"], [(A, 30, 100_000, 10, None), (HB, 20, 200_000, 8, None)])
    hdk2 = trade("HD", "2026-04-03", P["KH02"], [(A, 1, 100_000, 10, None)])
    settle(ck1, "2026-01-01", "next_invoice", expect=400, invoice_voucher_id=hdk2)              # khác khách
    settle(ck1, "2026-01-01", "next_invoice", expect=400, invoice_voucher_id=hd1)               # trước hoá đơn cuối bảng kê
    settle(ck1, "2026-01-01", "next_invoice", expect=400, invoice_voucher_id=hd5)               # không có hàng 8% để trừ
    call("PUT", "/einvoice/settings", {"provider": "sandbox", "environment": "test", "template_code": "1", "serial": "C26TAA",
                                       "api_url": None, "username": None, "secret_env": None, "payment_method": "TM/CK"})
    e5 = call("POST", "/einvoices/prepare", {"voucher_id": hd5})["id"]
    settle(ck1, "2026-01-01", "next_invoice", expect=409, invoice_voucher_id=hd5)               # đã có hoá đơn điện tử
    r = settle(ck1, "2026-01-01", "next_invoice", invoice_voucher_id=hd6)
    check(r["rebate"] == 390_000 and r["vat"] == 35_100, f"Q1 tính lại 19,5tr × 2% = 390.000, thuế 35.100 ({r['rebate']}, {r['vat']})")
    tl2 = r["vouchers"][0]
    check(sql(f"select voucher_date||'/'||rebate_invoice_id from vouchers where id = {tl2}") == f"2026-04-03/{hd6}", "chứng từ chiết khấu ngày hoá đơn, gắn hoá đơn HD6")
    check(gl(tl2) == "33311/131:35100 5211/131:390000", f"bút toán trừ trên hoá đơn ({gl(tl2)})")
    e6 = call("POST", "/einvoices/prepare", {"voucher_id": hd6})["id"]
    x = call("GET", f"/einvoices/{e6}/xml", raw=True).decode("utf-8")
    check(x.count("<TChat>3</TChat>") == 2 and x.count("<TChat>1</TChat>") == 2, "hoá đơn điện tử: 2 dòng hàng + 2 dòng chiết khấu thương mại")
    check("<ThTien>2805000</ThTien>" in x and "<ThTien>3805000</ThTien>" in x and "<TTCKTMai>390000</TTCKTMai>" in x,
          "tổng hợp thuế suất trừ chiết khấu (10%: 2.805.000; 8%: 3.805.000), tổng chiết khấu 390.000")
    call("POST", "/einvoices/adjust", {"voucher_id": tl2, "related_id": None}, expect=400)         # không điều chỉnh riêng
    sid2 = call("GET", f"/rebates/{ck1}")["periods"][0]["settlement"]["id"]
    call("DELETE", f"/rebates/settlements/{sid2}", expect=409)                                    # HD6 đã lập hoá đơn điện tử
    call("GET", f"/rebates/settlements/{sid2}/list.xlsx", expect=409)                             # trừ trên hoá đơn: không lập bảng kê điều chỉnh

    # ---- CK2 (số lượng, luỹ tiến, cả năm): 61 cái → (50−10)×1.000 + 11×2.000 = 62.000; kỳ chưa kết thúc.
    pv = call("GET", f"/rebates/{ck2}/preview?periodFrom=2026-01-01")
    check(pv["rebate"] == 62_000 and pv["basis_qty"] == 61 and any("chưa kết thúc" in w for w in pv["warnings"]),
          f"CK2: SL {pv['basis_qty']}, chiết khấu {pv['rebate']}, cảnh báo kỳ chưa kết thúc")
    # ---- CK3 (cố định khi đạt 1 tỷ, tháng): T1 không đạt → chốt kỳ không có chiết khấu.
    settle(ck3, "2026-01-01", "adjust", expect=400, settle_date="2026-02-01")
    r = settle(ck3, "2026-01-01", "none", settle_date="2026-02-01")
    check(r["rebate"] == 0 and r["vouchers"] == [], "CK3 T1: chốt kỳ không đạt, không chứng từ")

    # ---- Bên mua CKM: (300×60.000 + 100×120.000 − trả lại 20×60.000) × 1% = 288.000; dịch vụ không tính.
    pv = call("GET", f"/rebates/{ckm}/preview?periodFrom=2026-01-01")
    check(pv["basis_amount"] == 28_800_000 and pv["rebate"] == 288_000, f"căn cứ mua {pv['basis_amount']}, chiết khấu {pv['rebate']}")
    settle(ckm, "2026-01-01", "adjust", expect=400, settle_date="2026-04-10")                    # thiếu số hoá đơn NCC
    r = settle(ckm, "2026-01-01", "adjust", settle_date="2026-04-10", invoice_series="C26TNC", invoice_no="0000123", invoice_date="2026-04-10")
    check(len(r["vouchers"]) == 2 and r["vat"] == 26_400, f"giảm giá hàng mua: 2 chứng từ (10%, 8%), thuế 26.400 ({r['vat']})")
    ex = sql(f"select string_agg(t.source_line_id||':'||t.extra_cost::bigint, ' ' order by t.source_line_id) from trade_lines t where t.voucher_id in ({r['vouchers'][0]}, {r['vouchers'][1]})")
    check(ex == f"{line_of(mh1)}:-168000 {line_of(mh2)}:-120000", f"chia đúng bảng kê từng dòng hoá đơn mua ({ex})")
    tot = sql(f"select sum(amount)::bigint from voucher_lines where voucher_id in ({r['vouchers'][0]}, {r['vouchers'][1]}) and debit_account = '331'")
    check(tot == "314400", f"Nợ 331: 288.000 + 26.400 ({tot})")
    check(sql(f"select invoice_no from vouchers where id = {r['vouchers'][0]}") == "0000123", "số hoá đơn NCC trên chứng từ giảm giá")
    call("GET", f"/rebates/settlements/{call('GET', f'/rebates/{ckm}')['periods'][0]['settlement']['id']}/list.xlsx", expect=409)   # bên mua: NCC lập bảng kê
    call("POST", f"/trade-vouchers/{mh1}/unpost", expect=(400, 409))

    # ---- Tiến độ, việc cần làm, đóng / mở lại, nhân bản.
    pr = {x["code"]: x for x in call("GET", "/rebates/progress?side=sale&asOf=2026-05-15")}
    check(pr["CK1"]["basis_amount"] == 7_100_000 and pr["CK1"]["to_next"] == 2_900_000 and pr["CK1"]["rebate"] == 0, f"tiến độ CK1 Q2: {pr['CK1']}")
    todo = {t["key"]: t for t in call("GET", "/todo")["items"]}
    check("rebate-settle" in todo and todo["rebate-settle"]["count"] == 3, f"việc cần làm: CK1 Q2, CK3 T2, T3 chưa quyết toán ({todo.get('rebate-settle')})")
    call("POST", f"/rebates/{ck1}/close")
    call("POST", f"/rebates/{ck1}/close", expect=409)
    call("POST", f"/rebates/{ck1}/reopen")
    cp = call("POST", f"/rebates/{ck2}/copy", {"partner_ids": [P["KH01"]]})["ids"]
    check(call("GET", f"/rebates/{cp[0]}")["agreement"]["code"] == "CK2-KH01", "nhân bản: bản nháp CK2-KH01")
    call("DELETE", f"/rebates/{cp[0]}", expect=204)
    call("DELETE", f"/rebates/{ck2}", expect=409)
    lst = call("GET", "/rebates?side=sale")
    check(len(lst) == 3 and next(x for x in lst if x["code"] == "CK1")["settled"] == 1, "danh sách thoả thuận bên bán")
    check(len(call("GET", "/rebates/settlements?from=2026-01-01&to=2026-12-31")) == 3, "sổ quyết toán: 3 lần")
    st.update(e6=e6, hd6=hd6); save()
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from rebate_accrual_lines where company_id = {cid}; delete from rebate_settlements where company_id = {cid}; "
                  f"delete from einvoices where company_id = {cid}; delete from einvoice_settings where company_id = {cid}; "
                  f"delete from period_jobs where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from rebate_agreements where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from item_groups where company_id = {cid}; delete from warehouses where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)

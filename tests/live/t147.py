import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (109): hợp đồng mua / bán — số tự cấp, đơn hàng và chứng từ gắn hợp đồng (hoá đơn lập từ đơn tự thuộc hợp đồng của đơn),
# đã đặt hàng / đã xuất HĐ / đã thu (đối trừ công nợ, bán thu tiền ngay, trả lại) / còn phải thu / còn lại, số trước khi dùng phần mềm,
# phiếu thu / chi theo hợp đồng (tiền ứng trước, đặt cọc trước khi có hoá đơn), cảnh báo quá hạn / sắp hết hạn, các trường hợp bị chặn (khác đối tượng, khác loại, hợp đồng đã thanh lý, đổi hợp đồng của đơn đã lập HĐ, xoá khi đã gắn).
# Chạy: python -I tests/live/t147.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state147.json")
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


def trade(t, date, partner, lines, contract=None, header=None, order_id=None, expect=200, vid=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
         "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {date}",
         "header_account": header, "invoice_series": None, "invoice_no": None, "invoice_date": None, "due_date": None,
         "order_id": order_id, "attachments_count": 0, "post": True, "currency": "VND", "exchange_rate": 1, "contract_id": contract,
         "lines": [{"item_id": st["item"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10,
                    "discount_rate": None, "discount_amount": None, "account": None, "job_id": None, "quantity": q,
                    "unit_price": p, "order_line_id": ol} for q, p, ol in lines]}
    r = call("PUT" if vid else "POST", f"/trade-vouchers/{vid}" if vid else "/trade-vouchers", b, expect=expect)
    return r["id"] if expect == 200 and r and "id" in r else r


def gl(t, date, debit, credit, amount, partner):
    return call("POST", "/vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} {debit}/{credit}",
                                      "currency": "VND", "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0,
                                      "post": True, "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": None,
                                                               "partner_id": partner, "job_id": None}]})["id"]


def order(kind, partner, lines, contract=None, expect=200, oid=None):
    b = {"kind": kind, "order_no": None, "order_date": "2026-02-02", "delivery_date": None, "partner_id": partner, "description": f"{kind} thu 147",
         "status": "open", "currency": "VND", "exchange_rate": 1, "contract_id": contract,
         "lines": [{"item_id": st["item"], "description": None, "discount_rate": None, "discount_amount": None, "vat_rate": 10, "quantity": q, "unit_price": p}
                   for q, p in lines]}
    return call("PUT" if oid else "POST", f"/orders/{oid}" if oid else "/orders", b, expect=expect)


def contract(kind, partner, name, value, code=None, sign="2026-02-01", end=None, prior_inv=0, prior_paid=0, status="active", expect=200, cid=None, job=None):
    b = {"kind": kind, "code": code, "name": name, "partner_id": partner, "sign_date": sign, "start_date": None, "end_date": end, "value": value,
         "prior_invoiced": prior_inv, "prior_paid": prior_paid, "status": status, "job_id": job, "payment_terms": "Thanh toan 30 ngay", "note": None}
    return call("PUT" if cid else "POST", f"/contracts/{cid}" if cid else "/contracts", b, expect=expect)


def get_c(cid, as_of=None):
    return call("GET", f"/contracts/{cid}" + (f"?asOf={as_of}" if as_of else ""))


if step == "run":
    cid = call("POST", "/companies", {"code": "T147", "name": "Don vi thu hop dong", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng"],
                         [["NCC01", "Nha cung cap 1", "x", ""], ["KH01", "Khach 1", "", "x"], ["KH02", "Khach 2", "", "x"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["item"] = call("POST", "/items", {"code": "H147", "name": "Hang thu", "unit": "Cái", "item_type": "goods", "vat_rate": 10, "is_active": True,
                                         "cost_method": "average"})["id"]; save()
    gl("PT", "2026-01-05", "1111", "4111", 100_000_000, None)

    # Hợp đồng: số tự cấp theo loại + năm ký; trùng số, đã thanh toán > đã xuất HĐ, sai loại đối tượng bị chặn.
    c1 = contract("sale", pid["KH01"], "Ban hang nam 2026", 33_000_000, end="2026-12-31", prior_inv=5_500_000, prior_paid=2_200_000)
    check(c1["code"] == "HDB26-001", f"số hợp đồng bán tự cấp {c1['code']}")
    c3 = contract("sale", pid["KH01"], "Hop dong phu", 10_000_000)
    check(c3["code"] == "HDB26-002", f"hợp đồng thứ hai {c3['code']}")
    c2 = contract("purchase", pid["NCC01"], "Mua hang", 11_000_000, end="2026-06-30")
    check(c2["code"] == "HDM26-001", f"số hợp đồng mua {c2['code']}")
    contract("sale", pid["KH02"], "Trung so", 1, code="HDB26-001", expect=409)
    contract("sale", pid["KH02"], "Thu vuot", 1_000_000, prior_inv=100, prior_paid=200, expect=400)
    contract("sale", pid["NCC01"], "Sai doi tuong", 1_000_000, expect=400)
    c1, c2, c3 = c1["id"], c2["id"], c3["id"]

    # Mua theo hợp đồng mua; chứng từ mua không gắn được hợp đồng bán; trả 5tr → còn phải trả 6tr.
    mh = trade("MH", "2026-02-01", pid["NCC01"], [(100, 100_000, None)], contract=c2)
    trade("MH", "2026-02-01", pid["NCC01"], [(1, 100_000, None)], contract=c1, expect=400)
    gl("PC", "2026-02-15", "331", "1111", 5_000_000, pid["NCC01"])
    d2 = get_c(c2)["contract"]
    check((d2["invoiced"], d2["paid"], d2["outstanding"], d2["remaining_value"], d2["percent"]) == (11_000_000, 5_000_000, 6_000_000, 0, 100),
          f"hợp đồng mua: nhận HĐ 11tr, đã trả 5tr, còn phải trả 6tr, 100% ({d2['invoiced']}, {d2['paid']}, {d2['outstanding']}, {d2['percent']})")
    check(d2["alert"] == "expired" and d2["days_left"] < 0, f"hợp đồng mua hết hạn 30/06 → quá hạn ({d2['alert']}, {d2['days_left']})")

    # Đơn đặt hàng theo hợp đồng; đơn không gắn được hợp đồng mua / hợp đồng của khách khác.
    order("SO", pid["KH01"], [(1, 300_000)], contract=c2, expect=400)
    order("SO", pid["KH02"], [(1, 300_000)], contract=c1, expect=400)
    so = order("SO", pid["KH01"], [(50, 300_000)], contract=c1)["id"]
    ol = call("GET", f"/orders/{so}")["lines"][0]["id"]
    # Hoá đơn lập từ đơn: không chọn hợp đồng vẫn thuộc hợp đồng của đơn; chọn hợp đồng khác bị chặn.
    trade("HD", "2026-02-10", pid["KH01"], [(30, 300_000, ol)], contract=c3, order_id=so, expect=400)
    hd1 = trade("HD", "2026-02-10", pid["KH01"], [(30, 300_000, ol)], order_id=so)
    check(sql(f"select contract_id from vouchers where id = {hd1}") == str(c1), "hoá đơn từ đơn tự thuộc hợp đồng của đơn")
    # Đơn đã lập hoá đơn: không đổi hợp đồng.
    order("SO", pid["KH01"], [(50, 300_000)], contract=None, oid=so, expect=400)
    # Bán thu tiền ngay theo hợp đồng; khách khác không gắn được.
    trade("HD", "2026-02-12", pid["KH02"], [(1, 300_000, None)], contract=c1, expect=400)
    hd2 = trade("HD", "2026-02-12", pid["KH01"], [(10, 300_000, None)], contract=c1, header="1111")
    tl = trade("TL", "2026-02-20", pid["KH01"], [(2, 300_000, None)], contract=c1)
    gl("PT", "2026-03-10", "1111", "131", 4_000_000, pid["KH01"])

    d = get_c(c1)
    c = d["contract"]
    exp = dict(ordered=16_500_000, invoiced=18_040_000, paid=9_500_000, outstanding=8_540_000, remaining_value=14_960_000)
    got = {k: c[k] for k in exp}
    check(got == exp, f"hợp đồng bán: {got}")
    check(c["percent"] == 54.7 and c["alert"] == "expiring" and c["voucher_count"] == 3 and c["order_count"] == 1,
          f"54,7% thực hiện, sắp hết hạn 31/12 ({c['percent']}, {c['alert']}, {c['days_left']} ngày), 3 chứng từ + 1 đơn")
    v = {x["id"]: x for x in d["vouchers"]}
    check((v[hd1]["paid"], v[hd1]["remaining"]) == (4_660_000, 5_240_000) and (v[hd2]["paid"], v[hd2]["remaining"]) == (3_300_000, 0)
          and v[tl]["amount"] == -660_000, f"chi tiết: HĐ1 đã thu 4,66tr (gồm trả lại) còn 5,24tr; HĐ2 thu ngay; trả lại -0,66tr")
    # Đến ngày trước khi thu tiền: còn phải thu nhiều hơn 4tr.
    c_feb = get_c(c1, "2026-02-28")["contract"]
    check(c_feb["outstanding"] == 12_540_000 and c_feb["paid"] == 5_500_000, f"đến 28/02: còn phải thu 12,54tr, đã thu 5,5tr ({c_feb['outstanding']})")

    # Lãi lỗ hợp đồng bán: doanh thu 9 + 3 − 0,6 = 11,4tr; giá vốn (100.000 / cái) 3 + 1 − 0,2 = 3,8tr; chi phí bán hàng ghi vụ việc của hợp đồng 0,5tr.
    job = call("POST", "/jobs", {"code": "J147", "name": "Hop dong ban 2026", "is_active": True})["id"]
    contract("sale", pid["KH01"], "Ban hang nam 2026", 33_000_000, code="HDB26-001", end="2026-12-31", prior_inv=5_500_000, prior_paid=2_200_000, cid=c1, job=job)
    call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": "2026-02-25", "posting_date": "2026-02-25", "partner_id": None,
                               "partner_name": None, "partner_address": None, "contact_person": None, "description": "Chi phi ban hang HD", "currency": "VND",
                               "exchange_rate": 1, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                               "lines": [{"debit_account": "6417", "credit_account": "1111", "amount": 500_000, "description": None, "partner_id": None, "job_id": job}]})
    c = get_c(c1)["contract"]
    got = tuple(c[k] for k in ("revenue", "cogs", "gross_profit", "other_costs", "profit"))
    check(got == (11_400_000, 3_800_000, 7_600_000, 500_000, 7_100_000), f"lãi lỗ hợp đồng bán: {got}")
    check(get_c(c2)["contract"]["revenue"] is None, "hợp đồng mua: không tính lãi lỗ")

    # Danh sách theo loại / trạng thái.
    lst = call("GET", "/contracts?kind=sale&status=active")
    check(sorted(x["code"] for x in lst) == ["HDB26-001", "HDB26-002"], "danh sách hợp đồng bán đang thực hiện")
    check(len(call("GET", "/contracts/options?kind=purchase")) == 1, "ô chọn hợp đồng mua")

    # Phiếu chi / thu theo hợp đồng (tiền ứng trước): chi 8tr cho hợp đồng mua còn phải trả 6tr → trả trước chưa trừ 2tr.
    pc = call("POST", "/vouchers", {"voucher_type": "PC", "voucher_no": None, "voucher_date": "2026-03-01", "posting_date": "2026-03-01",
                                    "partner_id": pid["NCC01"], "partner_name": None, "partner_address": None, "contact_person": None,
                                    "description": "Tra tien HD mua", "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
                                    "header_account": None, "attachments_count": 0, "post": True, "contract_id": c2,
                                    "lines": [{"debit_account": "331", "credit_account": None, "amount": 8_000_000, "description": None,
                                               "partner_id": None, "job_id": None}]})["id"]
    d2 = get_c(c2)
    c = d2["contract"]
    check((c["invoiced"], c["outstanding"], c["advance"], c["paid"]) == (11_000_000, 0, 2_000_000, 13_000_000),
          f"hợp đồng mua: còn phải trả 0, trả trước chưa trừ 2tr, đã trả 13tr ({c['outstanding']}, {c['advance']}, {c['paid']})")
    pv = next(v for v in d2["vouchers"] if v["id"] == pc)
    check(pv["is_payment"] and pv["amount"] == 8_000_000 and pv["advance_left"] == 2_000_000, "chi tiết: phiếu chi 8tr, còn 2tr chưa trừ")
    # Đặt cọc trước khi có hoá đơn: hợp đồng bán KH02 nhận cọc 6tr → đã thu 6tr; xuất HĐ 5,5tr → cọc trừ vào HĐ, còn 0,5tr ứng trước.
    c4 = contract("sale", pid["KH02"], "Hop dong coc", 20_000_000)["id"]
    def receipt(partner, amount, contract_id, vtype="PT", expect=200):
        return call("POST", "/vouchers", {"voucher_type": vtype, "voucher_no": None, "voucher_date": "2026-03-05", "posting_date": "2026-03-05",
                                          "partner_id": partner, "partner_name": None, "partner_address": None, "contact_person": None,
                                          "description": "Thu coc", "currency": "VND", "exchange_rate": 1, "bank_account_id": None,
                                          "header_account": None, "attachments_count": 0, "post": True, "contract_id": contract_id,
                                          "lines": [{"debit_account": "1111" if vtype == "PK" else None, "credit_account": "131", "amount": amount,
                                                     "description": None, "partner_id": partner if vtype == "PK" else None, "job_id": None}]}, expect=expect)
    receipt(pid["KH01"], 1_000_000, c4, expect=400)
    receipt(pid["KH02"], 1_000_000, c4, vtype="PK", expect=400)
    receipt(pid["KH02"], 6_000_000, c4)
    c = get_c(c4)["contract"]
    check((c["invoiced"], c["advance"], c["paid"]) == (0, 6_000_000, 6_000_000), f"nhận cọc 6tr chưa có hoá đơn → đã thu 6tr ({c['advance']}, {c['paid']})")
    trade("HD", "2026-03-06", pid["KH02"], [(5, 1_000_000, None)], contract=c4)
    c = get_c(c4)["contract"]
    check((c["invoiced"], c["outstanding"], c["advance"], c["paid"]) == (5_500_000, 0, 500_000, 6_000_000),
          f"xuất HĐ 5,5tr: cọc trừ vào HĐ, còn ứng trước 0,5tr, đã thu 6tr ({c['outstanding']}, {c['advance']}, {c['paid']})")

    # Đổi đối tượng của hợp đồng đã gắn chứng từ bị chặn; xoá hợp đồng đã gắn bị chặn.
    contract("sale", pid["KH02"], "Ban hang nam 2026", 33_000_000, code="HDB26-001", cid=c1, expect=400)
    call("DELETE", f"/contracts/{c1}", expect=409)
    # Thanh lý hợp đồng: không gắn thêm chứng từ, chứng từ cũ vẫn sửa được (giữ liên kết).
    contract("sale", pid["KH01"], "Ban hang nam 2026", 33_000_000, code="HDB26-001", end="2026-12-31", prior_inv=5_500_000, prior_paid=2_200_000,
             status="done", cid=c1, job=job)
    trade("HD", "2026-02-25", pid["KH01"], [(1, 300_000, None)], contract=c1, expect=400)
    trade("HD", "2026-02-12", pid["KH01"], [(10, 300_000, None)], contract=c1, header="1111", vid=hd2)
    check(get_c(c1)["contract"]["alert"] is None, "hợp đồng đã thanh lý: không cảnh báo hạn")
    call("DELETE", f"/contracts/{c3}")
    check(sql(f"select count(*) from contracts where company_id = {cid}") == "3", "xoá hợp đồng chưa gắn chứng từ")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'contracts'") == "7", "nhật ký: thêm 4, sửa 2, xoá 1")
    # Đối trừ tự động ưu tiên cùng hợp đồng: KH02 có HĐ bán lẻ (hạn sớm hơn) và HĐ theo hợp đồng mới; phiếu thu gắn hợp đồng → hoá đơn cùng hợp đồng.
    c5 = contract("sale", pid["KH02"], "Hop dong thu 5", 5_000_000)["id"]
    ha = trade("HD", "2026-03-01", pid["KH02"], [(1, 1_000_000, None)])
    hb = trade("HD", "2026-03-02", pid["KH02"], [(1, 1_000_000, None)], contract=c5)
    pt5 = receipt(pid["KH02"], 1_100_000, c5)["id"]
    auto = call("POST", "/debt-settlements/auto", {"account": "131", "partner_id": pid["KH02"], "apply": True})
    mine = [(i["payment_voucher_id"], i["invoice_voucher_id"], i["amount"]) for i in auto["items"] if i["payment_voucher_id"] == pt5]
    check(mine == [(pt5, hb, 1_100_000)], f"phiếu thu theo hợp đồng trả hoá đơn cùng hợp đồng ({mine})")
    check(not [i for i in auto["items"] if i["invoice_voucher_id"] == ha and i["payment_voucher_id"] == pt5], "không trả hoá đơn ngoài hợp đồng dù hạn sớm hơn")
    c = get_c(c5)["contract"]
    check((c["invoiced"], c["outstanding"], c["paid"]) == (1_100_000, 0, 1_100_000), f"hợp đồng 5: đã thu đủ ({c['outstanding']})")
    print("XONG t147")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from orders where company_id = {cid}; delete from contracts where company_id = {cid}; "
                  f"delete from items where company_id = {cid}; delete from partners where company_id = {cid}; delete from jobs where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)

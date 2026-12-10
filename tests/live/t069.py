import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state069.json")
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
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


import pypdf

H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def vou(vtype, date, header, contra, amount, desc, currency="VND", rate=1, post=True):
    line = {"debit_account": None if vtype == "PT" else contra, "credit_account": contra if vtype == "PT" else None, "amount": amount,
            "description": desc, "partner_id": None, "job_id": None}
    return call("POST", "/vouchers", {"voucher_type": vtype, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
                                      "partner_address": None, "contact_person": "Nguoi nop", "description": desc, "currency": currency, "exchange_rate": rate,
                                      "bank_account_id": None, "header_account": header, "attachments_count": 0, "post": post, "lines": [line]})


def body(account, denoms, currency=None, rate=None, date="2026-12-08"):
    return {"count_date": date, "count_time": "16:30", "account": account, "currency": currency, "rate": rate,
            "members": [{"name": "Tran Ke Toan", "position": "Kế toán", "represent": "Kế toán"}, {"name": "Le Thu Quy", "position": "Thủ quỹ", "represent": "Thủ quỹ"}],
            "denominations": [{"value": v, "count": c} for v, c in denoms], "reason": None, "conclusion": None}


def ledger(vid):
    return sql(f"select string_agg(account||':'||trim(currency)||':'||debit_fc||'/'||credit_fc||':'||debit||'/'||credit, ';' order by account) from ledger_entries where voucher_id = {vid}")


def book(cid, acc, cur):
    return sql(f"select sum(debit_fc-credit_fc)||'|'||sum(debit-credit) from ledger_entries where company_id = {cid} and account = '{acc}' and currency = '{cur}'")



def pdftext(path):
    pdf = urllib.request.urlopen(urllib.request.Request(B + path, headers=H)).read()
    return pdf, "\n".join(p.extract_text() for p in pypdf.PdfReader(io.BytesIO(pdf)).pages)



def bvou(vtype, date, bank, contra, amount, desc, currency="VND", rate=1, post=True):
    line = {"debit_account": None if vtype == "BC" else contra, "credit_account": contra if vtype == "BC" else None, "amount": amount,
            "description": desc, "partner_id": None, "job_id": None}
    return {"voucher_type": vtype, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": currency, "exchange_rate": rate,
            "bank_account_id": bank, "header_account": None, "attachments_count": 0, "post": post, "lines": [line]}


def pk(date, debit, credit, amount, desc, currency="VND", rate=1):
    return {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None, "partner_name": None,
            "partner_address": None, "contact_person": None, "description": desc, "currency": currency, "exchange_rate": rate, "bank_account_id": None,
            "header_account": None, "attachments_count": 0, "post": True,
            "lines": [{"debit_account": debit, "credit_account": credit, "amount": amount, "description": desc, "partner_id": None, "job_id": None}]}


def bank(code, gl, cur, expect=200):
    return call("POST", "/bank-accounts", {"code": code, "account_no": "00" + code, "bank_name": "Ngan hang " + code, "branch": None, "gl_account": gl,
                                            "currency": cur, "is_active": True}, expect=expect)


def confirm(bank_id, confirmed, rate=None, date="2026-12-09", ref="Thu xac nhan 125/NH", expect=200):
    return call("POST", "/bank-confirmations", {"confirm_date": date, "bank_account_id": bank_id, "confirmed": confirmed, "rate": rate, "reference": ref,
                                                 "reason": None, "conclusion": None}, expect=expect)



def tpl(name, vtype, lines, cur="VND", mode=None, fixed=None, day=0, start="2026-10-01", auto=False, bank=None, header=None, desc="{ky}"):
    return {"name": name, "voucher_type": vtype, "partner_id": None, "contact_person": None, "description": desc, "header_account": header, "bank_account_id": bank,
            "frequency": "monthly", "day_of_month": day, "start_date": start, "end_date": None, "auto_post": True, "is_active": True, "lines": lines,
            "auto_generate": auto, "currency": cur, "rate_mode": mode, "fixed_rate": fixed}


def ln(d, c, a, desc=None):
    return {"debit_account": d, "credit_account": c, "amount": a, "description": desc, "partner_id": None, "job_id": None}


def vrow(vid):
    return sql(f"select voucher_type||'|'||voucher_date||'|'||trim(currency)||'|'||exchange_rate||'|'||total_amount||'|'||total_amount_vnd||'|'||status from vouchers where id = {vid}")


def runs(tid):
    return {r["period"]: r for r in call("GET", f"/voucher-templates/{tid}")["runs"]}



import openpyxl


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


def inv(name, vtype, partner, items, cur="VND", mode=None, day=0, start="2026-10-01", auto=False, post=True, header=None, desc="{ky}"):
    t = tpl(name, vtype, [], cur, mode, day=day, start=start, auto=auto, header=header, desc=desc)
    t.update({"partner_id": partner, "items": items, "auto_post": post})
    return t


def it(item, qty, price, vat=None, desc=None, disc=None, wh=None):
    return {"item_id": item, "warehouse_id": wh, "description": desc, "quantity": qty, "unit_price": price, "discount_rate": disc, "vat_rate": vat, "account": None, "job_id": None}


def trow(vid):
    return sql(f"select voucher_type||'|'||voucher_date||'|'||coalesce(invoice_date::text,'-')||'|'||coalesce(due_date::text,'-')||'|'||trim(currency)||'|'||total_amount_vnd||'|'||status from vouchers where id = {vid}")


import datetime as _dt
D = _dt.date.today().day   # kịch bản viết ngày 09/12/2026: mẫu "ngày 9" = hôm nay → ngày D (chạy trong tháng 12/2026, ngày 6–28)
TODAY = f"2026-12-{D:02d}"
TODAY_VN = f"{D:02d}/12/2026"
DUE30 = (_dt.date(2026, 12, D) + _dt.timedelta(days=30)).isoformat()

if step == "run":
    cid = call("POST", "/companies", {"code": "T069", "name": "Don vi thu hoa don dinh ky", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Khách hàng", "Nhà cung cấp", "Hạn thanh toán (ngày)", "Hạn mức nợ"],
                         [["KH01", "Khach thue van phong", "x", "", 15, 100_000_000], ["KH02", "Khach han muc thap", "x", "", None, 5_000_000],
                          ["NCC01", "Nha cung cap internet", "", "x", 30, None], ["KHUSD", "Khach USD", "x", "", None, None]]))
    imp("warehouses", xlsx(["Mã kho", "Tên kho"], [["K1", "Kho chinh"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT", "TK chi phí", "Giá bán", "Giá mua"],
                      [["DV01", "Dich vu cho thue van phong", "Tháng", "dịch vụ", 10, None, 20_000_000, None],
                       ["DV02", "Cuoc internet", "Tháng", "dịch vụ", 10, "6427", None, 1_000_000],
                       ["HH01", "Nuoc dong chai", "Thùng", "hàng hoá", 8, None, 100_000, None]]))
    P = dict((r.split("|")[0], int(r.split("|")[1])) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines())
    I = dict((r.split("|")[0], int(r.split("|")[1])) for r in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines())

    # Kiểm mẫu hoá đơn.
    call("POST", "/voucher-templates", inv("Thieu khach", "HD", None, [it(I["DV01"], 1, 1000)]), expect=400)
    call("POST", "/voucher-templates", inv("Thieu dong", "HD", P["KH01"], []), expect=400)
    call("POST", "/voucher-templates", inv("Sai ty gia", "HD", P["KHUSD"], [it(I["DV01"], 1, 100)], "USD", "book"), expect=400)
    call("POST", "/voucher-templates", inv("Hang la", "MH", P["NCC01"], [it(999999, 1, 100)]), expect=400)

    # 1. Hoá đơn bán dịch vụ cuối tháng (lập tay): 20.000.000 + VAT 10%, hạn thanh toán +15 ngày.
    a = call("POST", "/voucher-templates", inv("Cho thue van phong KH01", "HD", P["KH01"], [it(I["DV01"], 1, 20_000_000, 10, "Thue van phong {ky}")],
                                                desc="Tien thue van phong {ky}"))["id"]
    lst = {t["id"]: t for t in call("GET", "/voucher-templates")}
    check((lst[a]["voucher_type"], lst[a]["amount"], lst[a]["lines"], lst[a]["due"]) == ("HD", 22_000_000, 1, 2), "danh sách: HD 22.000.000 (gồm thuế), 1 dòng hàng, 2 kỳ đến hạn")
    det = call("GET", f"/voucher-templates/{a}")
    check(det["items"][0]["item_id"] == I["DV01"] and det["items"][0]["vat_rate"] == 10 and det["lines"] == [], "chi tiết mẫu: dòng hàng, không dòng hạch toán")
    r = call("POST", "/voucher-templates/generate", {"items": [{"template_id": a, "period": "2026-10"}, {"template_id": a, "period": "2026-11"}]})
    check(r["created"] == 2, "lập 2 hoá đơn: " + " | ".join(x["message"] for x in r["results"]))
    rr = runs(a)
    v10 = rr["2026-10"]["voucher_id"]
    check(trow(v10) == "HD|2026-10-31|2026-10-31|2026-11-15|VND|22000000.00|posted", "HD tháng 10: ngày HĐ = ngày lập, hạn TT +15 ngày, 22.000.000, đã ghi sổ")
    check(sql(f"select description from vouchers where id = {v10}") == "Tien thue van phong tháng 10/2026"
          and sql(f"select description from trade_lines where voucher_id = {v10}") == "Thue van phong tháng 10/2026", "diễn giải đầu phiếu / dòng hàng điền kỳ")
    check(sql(f"select string_agg(a||':'||n::bigint, ';' order by a) from (select account a, sum(debit-credit) n from ledger_entries where voucher_id = {v10} group by account) x")
          == "131:22000000;33311:-2000000;5113:-20000000", "sổ cái: Nợ 131 / Có 5113, 33311")

    # 2. Khách hạn mức 5.000.000, hoá đơn 22.000.000 ghi sổ → vượt hạn mức: tự lập báo lỗi; chuyển để nháp → lập được.
    call("PUT", "/credit/settings", {"mode": "block", "block_overdue": False, "grace_days": 0, "include_orders": False})
    r = call("POST", "/voucher-templates", inv("Phi dich vu KH02", "HD", P["KH02"], [it(I["DV01"], 1, 20_000_000, 10)], day=D, start="2026-12-01", auto=True))
    b = r["id"]
    check(len(r["auto"]) == 1 and not r["auto"][0]["ok"] and "hạn mức" in r["auto"][0]["message"], "vượt hạn mức nợ → kỳ lỗi: " + r["auto"][0]["message"])
    todo = [x for x in call("GET", "/todo")["items"] if x["key"] == "recurring-auto"]
    check(len(todo) == 1, "Việc cần làm báo mẫu không tự lập được")
    check(sql(f"select count(*) from vouchers where company_id = {cid} and partner_id = {P['KH02']}") == "0", "không để lại hoá đơn dở")
    r = call("PUT", f"/voucher-templates/{b}", inv("Phi dich vu KH02", "HD", P["KH02"], [it(I["DV01"], 1, 20_000_000, 10)], day=D, start="2026-12-01", auto=True, post=False))
    check(len(r["auto"]) == 1 and r["auto"][0]["ok"], "để nháp → tự lập được")
    check(trow(runs(b)["2026-12"]["voucher_id"]).endswith("|22000000.00|draft"), "HD nháp 22.000.000")

    # 3. Hoá đơn mua internet ngày 9, tự lập, để nháp: không số HĐ, hạn TT +30, TK chi phí 6427.
    r = call("POST", "/voucher-templates", inv("Cuoc internet", "MH", P["NCC01"], [it(I["DV02"], 1, 1_000_000, 10)], day=D, start="2026-12-01", auto=True, post=False))
    c = r["id"]
    check(r["auto"][0]["ok"], "MH tự lập kỳ 12")
    vm = runs(c)["2026-12"]["voucher_id"]
    check(trow(vm) == f"MH|{TODAY}|-|{DUE30}|VND|1100000.00|draft", "MH nháp: không ngày / số HĐ, hạn TT +30, 1.100.000")
    check(sql(f"select string_agg(debit_account||'/'||credit_account||':'||amount_vnd::bigint, ';' order by line_no) from voucher_lines where voucher_id = {vm}")
          == "6427/331:1000000;1331/331:100000", "bút toán dự kiến: Nợ 6427, 1331 / Có 331")

    # 4. Hoá đơn bán USD cuối tháng 11, tỷ giá danh mục: 2 × 500 USD = 1.000 USD × 25.400.
    d = call("POST", "/voucher-templates", inv("Phi tu van USD", "HD", P["KHUSD"], [it(I["DV01"], 2, 500, 0)], "USD", "day", start="2026-11-01"))["id"]
    r = call("POST", "/voucher-templates/generate", {"items": [{"template_id": d, "period": "2026-11"}]})
    check(r["created"] == 1 and "Tỷ giá USD 25.400" in r["results"][0]["message"], "HD USD: " + r["results"][0]["message"])
    check(trow(runs(d)["2026-11"]["voucher_id"]) == "HD|2026-11-30|2026-11-30|-|USD|25400000.00|posted", "HD 1.000 USD × 25.400 = 25.400.000")

    # 5. Hàng có quản lý kho nhưng chưa có tồn → kỳ lỗi, không lập, vẫn đến hạn.
    e = call("POST", "/voucher-templates", inv("Ban nuoc", "HD", P["KH01"], [it(I["HH01"], 10, 100_000, 8)], start="2026-11-01"))["id"]
    r = call("POST", "/voucher-templates/generate", {"items": [{"template_id": e, "period": "2026-11"}]})
    check(r["created"] == 0 and not r["results"][0]["ok"], "hàng chưa có tồn → lỗi kỳ: " + r["results"][0]["message"])
    check([x["period"] for x in call("GET", "/voucher-templates/due") if x["template_id"] == e] == ["2026-11"], "kỳ vẫn chờ lập")

    # 6. Tạo mẫu từ hoá đơn bán có sẵn.
    no = sql(f"select voucher_no from vouchers where id = {v10}")
    f = call("POST", "/voucher-templates/from-voucher", {"voucher_no": no, "name": None})["id"]
    det = call("GET", f"/voucher-templates/{f}")
    check((det["voucher_type"], det["partner_id"], len(det["items"]), det["items"][0]["unit_price"], det["items"][0]["vat_rate"], det["lines"])
          == ("HD", P["KH01"], 1, 20_000_000, 10, []), "tạo mẫu từ HD: chép khách hàng + dòng hàng")
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from voucher_templates where company_id = {cid}; delete from credit_settings where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from voucher_templates"),
          sql("select count(*) from voucher_template_items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)

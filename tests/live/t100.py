import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live ERP-COST-IMPORT: nhập chứng từ chi phí mua hàng (CP) từ Excel — tệp mẫu, gộp dòng cùng số, phân bổ theo giá trị / số lượng, nhiều chứng từ nhập
# (số chứng từ hoặc số hoá đơn), chỉ một mặt hàng, trả tiền ngay không cần NCC, bỏ dòng dịch vụ; kiểm tra không ghi, nhập + ghi sổ (sổ cái, giá trị kho);
# lỗi: chứng từ nhập không có / chưa ghi sổ / số hoá đơn khớp nhiều chứng từ, mặt hàng không có trên chứng từ, số lẻ, cách phân bổ lạ, khác NCC cùng số,
# ngày trước ngày nhập, thiếu NCC, hoá đơn chi phí trùng, số chứng từ trùng, thiếu cột, kỳ khoá; có lỗi thì không ghi gì.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state100.json")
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
        "Mã hàng", "Nội dung chi phí", "Số tiền", "Thuế suất GTGT", "Phân bổ theo"]


def costs(rows, apply=False, post=True, expect=200, cols=COLS):
    return call("POST", f"/cost-import?apply={str(apply).lower()}&post={str(post).lower()}", files=("chi-phi.xlsx", xlsx(cols, rows), "application/octet-stream"),
                expect=expect)


def errs(r):
    return {i["rows"]: i["message"] for i in r["items"] if i["action"] == "error"}


def trade(t, date, lines, partner=None, inv=None, post=True, header=None):
    return call("POST", "/trade-vouchers", {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                            "partner_name": None, "partner_address": None, "contact_person": None, "description": f"{t} thu 100", "header_account": header,
                                            "invoice_series": "C26TAA" if inv else None, "invoice_no": inv, "invoice_date": date if inv else None, "due_date": None,
                                            "order_id": None, "attachments_count": 0, "post": post, "currency": "VND", "exchange_rate": 1,
                                            "lines": [{"item_id": i, "warehouse_id": None, "to_warehouse_id": None, "description": None, "quantity": q, "unit_price": p,
                                                       "discount_rate": None, "discount_amount": None, "vat_rate": 10 if t == "MH" else None, "account": acc[0] if acc else None,
                                                       "job_id": None, "order_line_id": None} for i, q, p, *acc in lines]})["id"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T100", "name": "Don vi thu nhap chi phi mua", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp"],
                         [["NCC01", "Nha cung cap hang", "x"], ["NCC02", "Nha cung cap khac", "x"], ["VT01", "Cong ty van tai", "x"], ["BH01", "Bao hiem", "x"]]))
    imp("items", xlsx(["Mã hàng", "Tên hàng", "Đơn vị tính", "Loại", "Thuế suất GTGT"],
                      [["HANG1", "Hang mot", "Cái", "Hàng hoá", 10], ["HANG2", "Hang hai", "Cái", "Hàng hoá", 10], ["DV", "Dich vu lap dat", "Lần", "Dịch vụ", 10]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    iid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from items where company_id = {cid}").splitlines()}

    mh = trade("MH", "2026-03-05", [(iid["HANG1"], 10, 100_000), (iid["HANG2"], 30, 100_000), (iid["DV"], 1, 500_000, "6427")], pid["NCC01"], inv="1234")
    nk = trade("NK", "2026-03-06", [(iid["HANG1"], 5, 200_000)], header="3388")
    trade("MH", "2026-03-07", [(iid["HANG1"], 1, 100_000)], pid["NCC01"], inv="777")
    trade("MH", "2026-03-07", [(iid["HANG2"], 1, 100_000)], pid["NCC02"], inv="777")
    draft = trade("MH", "2026-03-08", [(iid["HANG1"], 1, 100_000)], pid["NCC01"], inv="888", post=False)
    mh_no = sql(f"select voucher_no from vouchers where id = {mh}")
    nk_no = sql(f"select voucher_no from vouchers where id = {nk}")
    draft_no = sql(f"select voucher_no from vouchers where id = {draft}")

    # 1) Tệp mẫu + danh sách cột.
    tpl = openpyxl.load_workbook(io.BytesIO(call("GET", "/cost-import/template", raw=True)))
    heads = [c.value for c in tpl.worksheets[0][1]]
    check(heads == COLS + ["Loại tiền", "Tỷ giá"] and tpl.sheetnames == ["Chi phi mua", "Huong dan"], f"tệp mẫu: cột + trang hướng dẫn ({heads})")
    cols = call("GET", "/cost-import/columns")
    check([c["title"] for c in cols if c["required"]] == ["Ngày chứng từ", "Chứng từ nhập", "Số tiền"], "cột bắt buộc: ngày, chứng từ nhập, số tiền")

    # 2) Kiểm tra (không ghi): 3 chứng từ — gộp 2 khoản cùng số; nhiều chứng từ nhập (số CT + số hoá đơn) theo số lượng, trả tiền ngay; chỉ HANG2.
    good = [
        ["CP-T3-01", "12/03/2026", "VT01", "C26TVV", "456", "12/03/2026", "", mh_no, "", "Cước vận chuyển", 2_400_000, 8, "giá trị"],
        ["CP-T3-01", "12/03/2026", "VT01", "C26TVV", "456", "12/03/2026", "", mh_no, "", "Bốc xếp", 600_000, 8, ""],
        ["", "15/03/2026", "", "", "", "", "1111", f"{nk_no}, 1234", "", "Phí kiểm định", 1_000_000, None, "số lượng"],
        ["", "20/03/2026", "BH01", "C26TBH", "78", "", "331", "1234", "HANG2", "Bảo hiểm hàng hoá", 350_000, 0, ""],
    ]
    r = costs(good)
    check(not r["applied"] and r["errors"] == 0 and r["vouchers"] == 3 and r["rows"] == 4, f"kiểm tra: 4 dòng → 3 chứng từ ({r['vouchers']}, lỗi {r['errors']})")
    check(r["amount"] == 3_240_000 + 1_000_000 + 350_000, f"tổng gồm thuế 4.590.000 ({r['amount']})")
    lines = [i["lines"] for i in r["items"]]
    check(lines == [2, 3, 1], f"số dòng nhập: CP1 2 (bỏ dịch vụ), CP2 3 (NK + MH), CP3 1 (chỉ HANG2) ({lines})")
    check("theo số lượng" in r["items"][1]["description"] and nk_no in r["items"][1]["description"] and mh_no in r["items"][1]["description"],
          f"diễn giải nêu chứng từ nhập + cách phân bổ ({r['items'][1]['description']})")
    check(sql(f"select count(*) from vouchers where company_id = {cid} and voucher_type = 'CP'") == "0", "kiểm tra: không ghi chứng từ nào")

    # 3) Nhập + ghi sổ.
    r = costs(good, apply=True)
    check(r["applied"] and r["posted"] and r["vouchers"] == 3 and all(i["voucher_id"] for i in r["items"]), "nhập: 3 chứng từ chi phí, ghi sổ")
    ids = [i["voucher_id"] for i in r["items"]]
    st["cp"] = ids; save()
    alloc = {r2.split("|")[0]: int(float(r2.split("|")[1])) for r2 in sql(
        "select v.voucher_no || ':' || coalesce(s.voucher_type, '') || coalesce(i.code, '') || '|' || t.extra_cost from trade_lines t join vouchers v on v.id = t.voucher_id "
        "join items i on i.id = t.item_id left join trade_lines sl on sl.id = t.source_line_id left join vouchers s on s.id = sl.voucher_id "
        f"where t.voucher_id in ({','.join(map(str, ids))})").splitlines()}
    no1, no2, no3 = [i["voucher_no"] for i in r["items"]]
    check(no1 == "CP-T3-01" and alloc[f"{no1}:MHHANG1"] == 750_000 and alloc[f"{no1}:MHHANG2"] == 2_250_000, f"CP1 theo giá trị 1:3 ({alloc})")
    q = [alloc[f"{no2}:NKHANG1"], alloc[f"{no2}:MHHANG1"], alloc[f"{no2}:MHHANG2"]]
    check(sum(q) == 1_000_000 and abs(q[0] - 111_111) <= 1 and abs(q[1] - 222_222) <= 1, f"CP2 theo số lượng 5:10:30 ({q})")
    check(alloc == {**{k: v for k, v in alloc.items() if not k.startswith(no3)}, f"{no3}:MHHANG2": 350_000}, "CP3 chỉ vào HANG2")
    led = sql("select string_agg(account || ':' || d || '/' || c, ' ' order by account) from (select account, sum(debit)::bigint d, sum(credit)::bigint c "
              f"from ledger_entries where voucher_id = {ids[0]} group by account) x")
    check("1331:240000/0" in led and "331:0/3240000" in led and "1561:3000000/0" in led, f"sổ cái CP1: Nợ 1561 3.000.000, Nợ 1331 240.000 / Có 331 ({led})")
    led = sql(f"select string_agg(distinct account, ',') from ledger_entries where voucher_id = {ids[1]} and credit > 0")
    check(led == "1111", f"CP2 trả tiền ngay: Có 1111 ({led})")
    check(sql(f"select partner_id from vouchers where id = {ids[0]}") == str(pid["VT01"]) and
          sql(f"select invoice_series || '-' || invoice_no || ' ' || invoice_date from vouchers where id = {ids[0]}") == "C26TVV-456 2026-03-12",
          "CP1: nhà cung cấp + hoá đơn chi phí")
    val = sql(f"select sum(value_in - value_out)::bigint from stock_entries where company_id = {cid} and voucher_type = 'CP'")
    check(val == "4350000", f"giá trị kho tăng đúng tổng chi phí chưa thuế 4.350.000 ({val})")
    val = sql(f"select sum(value_in - value_out)::bigint from stock_entries where company_id = {cid} and item_id = {iid['HANG1']}")
    check(val == str(2_100_000 + 750_000 + alloc[f"{no2}:NKHANG1"] + alloc[f"{no2}:MHHANG1"]), f"giá trị tồn HANG1 đã cộng chi phí ({val})")
    log = sql(f"select detail from audit_log where company_id = {cid} and action = 'import' and entity = 'purchase-costs'")
    check("3 chứng từ chi phí mua, ghi sổ" in log, f"nhật ký nhập ({log})")

    # 4) Lỗi — có lỗi thì không ghi gì (kể cả dòng đúng).
    bad = [
        ["", "21/03/2026", "VT01", "", "", "", "", "ZZZ999", "", "Không có chứng từ nhập", 100_000, 8, ""],            # 2
        ["", "21/03/2026", "VT01", "", "", "", "", mh_no, "HANG9", "Mặt hàng không có", 100_000, 8, ""],              # 3
        ["", "21/03/2026", "VT01", "", "", "", "", mh_no, "", "Số lẻ", 100_000.5, 8, ""],                              # 4
        ["", "21/03/2026", "VT01", "", "", "", "", mh_no, "", "Phân bổ lạ", 100_000, 8, "trọng lượng"],                # 5
        ["CP-X", "21/03/2026", "VT01", "", "", "", "", mh_no, "", "a", 100_000, 8, ""],                                # 6
        ["CP-X", "21/03/2026", "BH01", "", "", "", "", mh_no, "", "b", 100_000, 8, ""],                                # 7
        ["", "01/03/2026", "VT01", "", "", "", "", mh_no, "", "Trước ngày nhập", 100_000, 8, ""],                      # 8
        ["", "21/03/2026", "", "", "", "", "", mh_no, "", "Thiếu NCC", 100_000, 8, ""],                                # 9
        ["", "21/03/2026", "VT01", "C26TVV", "456", "", "", mh_no, "", "Hoá đơn chi phí trùng", 100_000, 8, ""],       # 10
        ["CP-T3-01", "21/03/2026", "VT01", "", "", "", "", mh_no, "", "Số chứng từ trùng", 100_000, 8, ""],            # 11
        ["", "21/03/2026", "VT01", "", "", "", "", "777", "", "Số hoá đơn khớp 2 chứng từ", 100_000, 8, ""],           # 12
        ["", "21/03/2026", "VT01", "", "", "", "", draft_no, "", "Chưa ghi sổ", 100_000, 8, ""],                       # 13
        ["", "21/03/2026", "VT01", "", "", "", "", "DV", "", "Thuế suất lạ", 100_000, 7, ""],                          # 14
        ["", "22/03/2026", "VT01", "C26TVV", "999", "", "", mh_no, "", "Dòng đúng", 100_000, 8, ""],                   # 15
    ]
    before = sql(f"select count(*) from vouchers where company_id = {cid}")
    r = costs(bad, apply=True)
    e = errs(r)
    check(not r["applied"] and r["errors"] == 12 and r["vouchers"] == 1, f"12 chứng từ lỗi (dòng 6–7 cùng số), 1 đúng, không ghi ({r['errors']}/{r['vouchers']})")
    expect = {"2": "không thấy hoá đơn mua / phiếu nhập kho", "3": "không có mặt hàng mã \"HANG9\"", "4": "không có số lẻ", "5": "cách phân bổ",
              "6–7": "cùng một nhà cung cấp", "8": "trước ngày nhập hàng", "9": "cần mã nhà cung cấp", "10": "đã nhập ở chứng từ CP-T3-01",
              "11": "đã có trong phần mềm", "12": "khớp nhiều chứng từ", "13": "không thấy hoá đơn mua / phiếu nhập kho", "14": "thuế suất GTGT"}
    wrong = {k: e.get(k) for k, v in expect.items() if v not in (e.get(k) or "")}
    check(not wrong, f"thông báo lỗi từng dòng ({wrong or 'đủ'})")
    check(e["4"].startswith("Dòng 4:") and e["2"].startswith("Dòng 2:") and e["8"].startswith("Dòng 8:"), f"lỗi nêu dòng Excel (không phải dòng nhập trong chứng từ: {e['8']})")
    check(sql(f"select count(*) from vouchers where company_id = {cid}") == before, "có lỗi: không ghi chứng từ nào")

    # 5) Thiếu cột bắt buộc; kỳ khoá.
    e = costs([["", "21/03/2026", "VT01", 100_000]], cols=["Số chứng từ", "Ngày chứng từ", "Mã nhà cung cấp", "Số tiền"], expect=400)
    check("Chứng từ nhập" in e["message"], f"thiếu cột Chứng từ nhập ({e['message']})")
    call("PUT", "/periods/2026/3", {"locked": True})
    r = costs([good[3][:4] + ["", "", "331", "1234", "HANG2", "Bảo hiểm lại", 350_000, 0, ""]])
    check(r["errors"] == 1 and "khoá sổ" in r["items"][0]["message"], f"kỳ khoá: lỗi ({r['items'][0]['message']})")
    call("PUT", "/periods/2026/3", {"locked": False})

    # 6) Tệp cho ảnh giao diện: một tệp đúng (chưa nhập) + tệp có lỗi.
    os.makedirs(OUT, exist_ok=True)
    open(f"{OUT}/t100-good.xlsx", "wb").write(xlsx(COLS, [
        ["CP-T3-05", "25/03/2026", "VT01", "C26TVV", "501", "25/03/2026", "", f"{mh_no}, {nk_no}", "", "Cước vận chuyển tháng 3", 1_500_000, 8, ""],
        ["CP-T3-05", "25/03/2026", "VT01", "C26TVV", "501", "25/03/2026", "", mh_no, "", "Bốc xếp", 300_000, 8, ""],
        ["", "26/03/2026", "BH01", "C26TBH", "79", "", "", "1234", "HANG1", "Bảo hiểm HANG1", 120_000, 0, "số lượng"]]))
    open(f"{OUT}/t100-bad.xlsx", "wb").write(xlsx(COLS, bad))
    print("DONE")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from fiscal_periods where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"),
          sql("select count(*) from vouchers where voucher_type = 'CP'"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)

# Thử live: khai thuế — lập / cập nhật / nộp / huỷ nộp / xoá tờ khai 01/GTGT, bổ sung lần n (chênh lệch với lần trước, số liệu sổ đổi sau khi nộp),
# [22] lấy từ [43] tờ khai kỳ trước đã nộp, XML có lần bổ sung + cơ quan thuế + đại lý; 05/KK-TNCN từ lương chi tiết. Chạy: python -I tests/live/t173.py run | clean.
import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

# Thử live: nhập hoá đơn bán từ tệp XML (hoá đơn đơn vị xuất ngoài phần mềm) — chỉ hoá đơn của đơn vị, khách theo MST / tạo mới / khách lẻ, ghép mặt hàng
# (mã, tên, nhớ lần trước), dịch vụ mới, chặn trùng, bút toán + giá vốn, màn hoá đơn điện tử không phát hành lại. Chạy: python -I tests/live/t164.py run | clean.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state173.json")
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


def tv(t, date, partner, price, header, inv=None):
    b = {"voucher_type": t, "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
         "partner_address": None, "contact_person": None, "description": f"{t} {date}", "header_account": header, "invoice_series": "C26TAA" if inv else None,
         "invoice_no": inv, "invoice_date": date if inv else None, "due_date": None, "order_id": None, "attachments_count": 0, "post": True, "currency": "VND",
         "exchange_rate": 1, "cost_method": "value", "costs": None, "invoice_later": False,
         "lines": [{"item_id": st["dv"], "warehouse_id": None, "to_warehouse_id": None, "description": None, "vat_rate": 10, "discount_rate": None,
                    "discount_amount": None, "account": "6427" if t == "MH" else None, "job_id": None, "quantity": 1, "unit_price": price, "order_line_id": None}]}
    return call("POST", "/trade-vouchers", b)["id"]


def det(fid):
    return call("GET", f"/tax-filings/{fid}")


def mine(year=2026):
    return {(x["filing"]["form"], x["filing"]["period_kind"], x["filing"]["period"], x["filing"]["version"]): x for x in call("GET", f"/tax-filings?year={year}")}


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T173", "name": "Don vi thu khai thue", "tax_code": "0101112223", "address": "1 Duong Thu", "phone": None,
                                      "email": None, "director": "Giam Doc", "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    imp("partners", xlsx(["Mã đối tượng", "Tên đối tượng", "Nhà cung cấp", "Khách hàng", "Mã số thuế"],
                         [["KH01", "Khach mot", "", "x", "0300000001"], ["NCC01", "Nha cung cap", "x", "", "0109999998"]]))
    pid = {r.split("|")[0]: int(r.split("|")[1]) for r in sql(f"select code||'|'||id from partners where company_id = {cid}").splitlines()}
    st["dv"] = call("POST", "/items", {"code": "DV173", "name": "Dich vu", "unit": "Lan", "item_type": "service", "vat_rate": 10, "is_active": True,
                                       "cost_method": "average"})["id"]; save()
    call("PUT", "/tax-filings/settings", {"tax_office_code": "abc", "tax_office_name": None, "tax_agent_tax_code": None, "tax_agent_name": None,
                                          "tax_agent_contract": None, "tax_signer": None}, expect=400)
    call("PUT", "/tax-filings/settings", {"tax_office_code": "10101", "tax_office_name": "Chi cuc Thue khu vuc I", "tax_agent_tax_code": "0109999999",
                                          "tax_agent_name": "Dai ly Thue A", "tax_agent_contract": "HD 01/2026", "tax_signer": "Nguyen Van Ky"})
    check(call("GET", "/tax-filings/settings")["tax_office_code"] == "10101", "thiết lập cơ quan thuế")
    tv("HD", "2026-07-10", pid["KH01"], 10_000_000, "131")
    tv("MH", "2026-07-12", pid["NCC01"], 20_000_000, "331", inv="0000123")
    # 1) Quý 3 lần đầu: [43] = 1tr; [22] theo 133 (chưa có kỳ trước).
    q3 = call("POST", "/tax-filings", {"form": "01/GTGT", "period_kind": "Q", "year": 2026, "period": 3})["id"]
    d = det(q3)
    check(d["values"]["43"] == 1_000_000 and d["values"]["25"] == 2_000_000 and d["values"]["28"] == 1_000_000 and "TK 133" in d["warnings"][0]
          and d["filing"]["version_label"] == "Lần đầu" and d["live_diff"] == [], f"Q3 lần đầu: [43] 1tr ({d['values'].get('43')})")
    if step == "ui":
        # Dữ liệu cho tests/live/ui/erp-173-shot.js: Q3 lần đầu đã nộp, sau đó thêm hoá đơn bán tháng 9 (sổ khác tờ khai).
        call("POST", f"/tax-filings/{q3}/file", {"filed_at": "2026-10-20", "transaction_no": "11320261020000123", "note": None})
        tv("HD", "2026-09-15", pid["KH01"], 5_000_000, "131")
        print("cid", cid)
        sys.exit(0)
    call("POST", "/tax-filings", {"form": "01/GTGT", "period_kind": "Q", "year": 2026, "period": 3}, expect=409)       # đang có bản chưa nộp
    call("POST", "/tax-filings", {"form": "01/GTGT", "period_kind": "M", "year": 2026, "period": 7}, expect=400)       # năm đã khai theo quý
    call("POST", f"/tax-filings/{q3}/file", {"filed_at": "2026-09-30", "transaction_no": None, "note": None}, expect=400)
    call("POST", f"/tax-filings/{q3}/file", {"filed_at": "2026-10-20", "transaction_no": "11320261020000123", "note": None})
    call("POST", f"/tax-filings/{q3}/refresh", expect=409)
    call("DELETE", f"/tax-filings/{q3}", expect=409)
    # 2) Quý 4: [22] lấy [43] Q3 đã nộp (1tr), không phải dư 133 (2tr).
    tv("HD", "2026-10-05", pid["KH01"], 30_000_000, "131")
    q4 = call("POST", "/tax-filings", {"form": "01/GTGT", "period_kind": "Q", "year": 2026, "period": 4})["id"]
    d4 = det(q4)
    check(d4["values"]["22"] == 1_000_000 and d4["values"]["40"] == 2_000_000 and "Quý 3 năm 2026" in d4["warnings"][0], f"Q4: [22] = [43] Q3 ({d4['warnings'][0]})")
    live = call("GET", "/tax/vat-return?from=2026-10-01&to=2026-12-31")
    check(live["values"]["22"] == 1_000_000 and "Quý 3" in live["carry_source"], "màn tờ khai GTGT cũng lấy [22] từ tờ khai đã nộp")
    # 3) Sổ đổi sau khi nộp Q3 → báo chênh lệch, lập bổ sung lần 1.
    tv("HD", "2026-09-15", pid["KH01"], 5_000_000, "131")
    ld = {x["key"]: x for x in det(q3)["live_diff"]}
    check(ld["28"]["declared"] == 1_000_000 and ld["28"]["adjusted"] == 1_500_000, "Q3 đã nộp: báo chênh lệch với sổ")
    b1 = call("POST", "/tax-filings", {"form": "01/GTGT", "period_kind": "Q", "year": 2026, "period": 3})
    check(b1["version"] == 1, "lập bổ sung lần 1")
    df = {x["key"]: x for x in det(b1["id"])["diff"]}
    check(df["43"]["declared"] == 1_000_000 and df["43"]["adjusted"] == 500_000 and df["43"]["difference"] == -500_000, f"bổ sung: [43] 1tr → 0,5tr ({df.get('43')})")
    call("POST", f"/tax-filings/{q3}/unfile", expect=409)                       # đã có bổ sung sau
    call("POST", f"/tax-filings/{b1['id']}/file", {"filed_at": "2026-11-02", "transaction_no": "11320261102000456", "note": "Bo sung doanh thu thang 9"})
    call("POST", f"/tax-filings/{q4}/refresh")
    check(det(q4)["values"]["22"] == 500_000, "Q4 cập nhật: [22] = [43] bổ sung lần 1")
    x = call("GET", f"/tax-filings/{b1['id']}/xml", raw=True).decode("utf-8")
    check("<loaiTKhai>B</loaiTKhai>" in x and "<soLan>1</soLan>" in x and "<maCQTNoiNop>10101</maCQTNoiNop>" in x
          and "<mstDLyThue>0109999999</mstDLyThue>" in x and "<ct43>500000</ct43>" in x, "XML bổ sung lần 1")
    lst = mine()
    check(lst[("01/GTGT", "Q", 3, 1)]["filing"]["transaction_no"] == "11320261102000456" and lst[("01/GTGT", "Q", 4, 0)]["payable"] == 2_500_000,
          "danh sách tờ khai")
    call("POST", f"/tax-filings/{b1['id']}/unfile")
    call("POST", f"/tax-filings/{b1['id']}/file", {"filed_at": "2026-11-02", "transaction_no": "11320261102000456", "note": None})
    call("DELETE", f"/tax-filings/{q4}")
    # 4) 05/KK-TNCN: chưa có lương chi tiết → lỗi; có thì lấy số liệu.
    call("POST", "/tax-filings", {"form": "05/KK-TNCN", "period_kind": "Q", "year": 2026, "period": 3}, expect=400)
    call("POST", "/payroll/mappings", {"department": "VP", "expense_account": "6421", "job_id": None, "deduct_account": None, "deduct_partner_id": None})
    e = {"employee_code": "NV1", "employee_name": "A", "tax_code": None, "id_card_no": None, "department": "VP", "residency": None, "work_days": None,
         "base_salary": 0, "gross": 30_000_000, "taxable": None, "emp_si": 0, "emp_hi": 0, "emp_ui": 0, "emp_union": 0, "dependents": 0, "family_deduction": 15_500_000,
         "assessable": None, "pit": 1_225_000, "other_deduct": 0, "net": None, "co_si": 0, "co_hi": 0, "co_ui": 0, "co_union": 0}
    call("POST", "/payroll/batches", {"year": 2026, "month": 8, "lines": None, "employees": [e]})
    k = call("POST", "/tax-filings", {"form": "05/KK-TNCN", "period_kind": "Q", "year": 2026, "period": 3})["id"]
    dk = det(k)
    check(dk["values"]["employees"] == 1 and dk["values"]["pit"] == 1_225_000 and dk["values"]["taxable"] == 30_000_000, "05/KK-TNCN quý 3")
    call("GET", f"/tax-filings/{k}/xml", expect=400)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from tax_filings where company_id = {cid}; delete from payroll_batches where company_id = {cid}; delete from payroll_mappings where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from items where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)

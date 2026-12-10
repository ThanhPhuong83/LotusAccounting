import io, json, os, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state077.json")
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


def xlsx(headers, rows):
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.append(headers)
    for r in rows:
        ws.append(r)
    b = io.BytesIO()
    wb.save(b)
    return b.getvalue()



def imp(kind, content, apply=True):
    return call("POST", f"/import/{kind}?apply={'true' if apply else 'false'}&replace=false", files=(f"{kind}.xlsx", content))


def raw_get(path):
    req = urllib.request.Request(B + path, headers=H)
    with urllib.request.urlopen(req) as r:
        return r.status, r.read()


HD = ["Loại chứng từ", "Số chứng từ", "Ngày chứng từ", "Mã đối tượng", "Ký hiệu hoá đơn", "Số hoá đơn", "Ngày hoá đơn", "TK công nợ / thanh toán",
      "Mã hàng", "Mã kho", "Số lượng", "Đơn giá", "Tỷ lệ chiết khấu (%)", "Thuế suất GTGT", "Diễn giải"]


def ti(content, apply, post=True, expect=200):
    return call("POST", f"/trade-import?apply={'true' if apply else 'false'}&post={'true' if post else 'false'}", files=("hd.xlsx", content), expect=expect)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1]


def ln(resource, qty, price, rate, tax=None, account=None, unit="m3"):
    return {"resource": resource, "unit": unit, "quantity": qty, "price": price, "rate": rate, "tax": tax, "account": account}


if step == "run":
    check(sql("select count(*) from companies c where not exists (select 1 from accounts a where a.company_id = c.id and a.code = '3336')") == "0",
          "migration: mọi đơn vị có TK 3336")
    cid = call("POST", "/companies", {"code": "T077", "name": "Don vi thu thue tai nguyen", "tax_code": None, "address": None, "phone": None, "email": None,
                                      "director": None, "chief_accountant": None, "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    check(sql(f"select name from accounts where company_id = {cid} and code = '3336'") == "Thuế tài nguyên", "đơn vị mới có TK 3336")
    imp("opening-balances", xlsx(["Tài khoản", "Dư Nợ", "Dư Có"], [["1111", 100_000_000, ""], ["4111", "", 100_000_000]]))

    call("POST", "/resource-tax", {"period": "2026-03-15", "lines": [ln("Đá xây dựng", 1250.5, 180_000, 150)]}, expect=400)
    r = call("POST", "/resource-tax", {"period": "2026-03-15", "lines": [ln("Đá xây dựng", 1250.5, 180_000, 7), ln("Nước mặt", 300, 12_500, 1, account="6277")]})
    rid, v1 = r["id"], r["voucher_id"]
    st["rid"] = rid; save()
    check(r["total_tax"] == 15_793_800 and r["voucher_no"], f"tờ khai tháng 03: 15.756.300 + 37.500 = 15.793.800, lập {r['voucher_no']}")
    pk = sql(f"select voucher_type||' '||posting_date||' '||status||' '||string_agg(debit_account||'/'||credit_account||':'||amount_vnd::bigint, ' ' order by line_no) "
             f"from vouchers v join voucher_lines l on l.voucher_id = v.id where v.id = {v1} group by v.id")
    check(pk == "PK 2026-03-31 posted 6278/3336:15756300 6277/3336:37500", f"phiếu kế toán cuối tháng ({pk})")
    call("POST", "/resource-tax", {"period": "2026-03-01", "lines": [ln("Cát", 1, 1, 1)]}, expect=409)
    call("DELETE", f"/vouchers/{v1}", expect=400)
    call("POST", f"/vouchers/{v1}/unpost", expect=(400, 404, 405))

    # Sửa: thuế suất đá 7% → 10%, số thuế nước ghi tay → lập lại phiếu.
    r = call("PUT", f"/resource-tax/{rid}", {"period": "2026-03-01", "description": "Thue tai nguyen T3 (dieu chinh)",
                                             "lines": [ln("Đá xây dựng", 1250.5, 180_000, 10), ln("Nước mặt", 300, 12_500, 1, tax=40_000, account="6277")]})
    v2 = r["voucher_id"]
    check(r["total_tax"] == 22_509_000 + 40_000 and v2 != v1 and sql(f"select count(*) from vouchers where id = {v1}") == "0", "sửa: lập lại phiếu, xoá phiếu cũ")
    check(sql(f"select (sum(credit) - sum(debit))::bigint from ledger_entries where company_id = {cid} and account = '3336'") == "22549000", "sổ cái 3336 = 22.549.000")
    lst = call("GET", "/resource-tax?year=2026")
    check(len(lst) == 1 and lst[0]["total_tax"] == 22_549_000 and lst[0]["line_count"] == 2 and lst[0]["resources"] == "Đá xây dựng, Nước mặt", "danh sách năm 2026")
    d = call("GET", f"/resource-tax/{rid}")
    # Tệp XML 01/TAIN (chưa đối chiếu XSD chính thức): cần mã số thuế đơn vị.
    call("GET", f"/resource-tax/{rid}/xml", expect=400)
    sql(f"update companies set tax_code = '0101077077' where id = {cid}")
    import xml.etree.ElementTree as ET
    with urllib.request.urlopen(urllib.request.Request(B + f"/resource-tax/{rid}/xml", headers=H)) as rr:
        root = ET.fromstring(rr.read())
    ns = {"t": "http://kekhaithue.gdt.gov.vn/TKhaiThue"}
    xr = root.findall(".//t:ChiTietTaiNguyen", ns)
    print("   XML 01/TAIN:", [(x.find("t:ct2", ns).text, x.find("t:ct7", ns).text) for x in xr], root.find(".//t:tongCong/t:ct7", ns).text)
    check(len(xr) == len(d["lines"]) and root.find(".//t:kyKKhai", ns).text == "03/2026"
          and int(root.find(".//t:tongCong/t:ct7", ns).text) == round(sum(float(l["tax"]) for l in d["lines"])), "XML 01/TAIN: dòng tài nguyên + tổng thuế khớp tờ khai")
    check(d["header"]["description"] == "Thue tai nguyen T3 (dieu chinh)" and float(d["lines"][1]["tax"]) == 40_000, "chi tiết tờ khai")

    s = call("GET", "/tax/payment-status?asOf=2026-04-30")
    R = [x for x in s["rows"] if x["kind"] == "resource"]
    check(len(R) == 1 and R[0]["period"] == "Tháng 03/2026" and R[0]["due"].startswith("2026-04-20") and R[0]["unpaid"] == 22_549_000, f"nộp thuế: tài nguyên tháng 03 hạn 20/04 ({R})")
    call("POST", "/tax/payments", {"kind": "resource", "amount": 22_549_000, "date": "2026-04-18", "cash_account": "1111"})
    S = {x["kind"]: x for x in call("GET", "/tax/payment-status?asOf=2026-04-30")["summary"]}
    check(S["resource"]["unpaid"] == 0 and S["resource"]["used"], "đã nộp đủ thuế tài nguyên")

    cal = call("GET", "/tax/calendar?year=2026")
    check(not any(x["kind"] == "fee" for x in cal) and any(x["title"] == "Tờ khai, nộp thuế tài nguyên tháng 03/2026" and x["due_date"].startswith("2026-04-20") for x in cal),
          "lịch 2026: không còn lệ phí môn bài, có hạn tờ khai tài nguyên hằng tháng")
    check(any(x["kind"] == "fee" for x in call("GET", "/tax/calendar?year=2025")), "lịch 2025 vẫn có lệ phí môn bài")
    check(not any("TTĐB" in x["title"] for x in cal), "chưa bán hàng chịu TTĐB → không nhắc tờ khai TTĐB")

    call("DELETE", f"/resource-tax/{rid}")
    check(sql(f"select count(*) from vouchers where id = {v2}") == "0" and sql(f"select count(*) from resource_tax_returns where company_id = {cid}") == "0", "xoá tờ khai xoá luôn phiếu")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from vouchers where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from items"), sql("select count(*) from exchange_rates"))
    if cid and sql(f"select count(*) from companies where id = {cid}") == "0" and os.path.exists(SP):
        os.remove(SP)

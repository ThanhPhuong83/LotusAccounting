# Thử live (143): doanh thu chưa thực hiện 3387 phân bổ nhiều kỳ — danh mục khoản (TK, số tháng, đã phân bổ trước khi dùng phần mềm, lập từ chứng từ ghi Có
# 3387), nghiệp vụ cuối kỳ "Phân bổ doanh thu chưa thực hiện" (Nợ 3387 / Có 511x, luỹ kế theo lịch, tháng cuối nhận phần còn lại, bù tháng bỏ sót, chạy theo
# thứ tự tháng, huỷ / chạy lại), khoá sửa / xoá khoản đã phân bổ, ngừng theo dõi. Chạy: python -I tests/live/t185.py run | ui | clean.
import io, json, os, re, subprocess, sys, urllib.request, urllib.error, uuid
import openpyxl
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state185.json")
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



def pk(date, lines, desc="Thu truoc tien thue"):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": None,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": desc,
                                      "currency": None, "exchange_rate": None, "bank_account_id": None, "header_account": None,
                                      "attachments_count": 0, "post": True, "lines": lines})["id"]


def bal(acc, until=None):
    w = f" and posting_date <= '{until}'" if until else ""
    return float(sql(f"select coalesce(sum(debit - credit), 0) from ledger_entries where company_id = {st['cid']} and account like '{acc}%'{w}") or 0)


def dr(body, expect=200, oid=None):
    b = dict({"code": "DT01", "name": "Cho thue van phong 3 thang", "partner_id": None, "source_voucher_id": None, "start_month": "2026-01-01",
              "months": 3, "amount": 10_000_000, "allocated_before": 0, "deferred_account": "3387", "revenue_account": "5113", "job_id": None,
              "description": None, "is_active": True}, **body)
    r = call("PUT" if oid else "POST", f"/deferred-revenues/{oid}" if oid else "/deferred-revenues", b, expect)
    return r["id"] if isinstance(r, dict) and "id" in r else None


def run(m, expect=200, y=2026):
    return call("POST", "/period-end/run", {"job": "deferred-revenue", "year": y, "month": m}, expect)


def undo(m, expect=200, y=2026):
    return call("POST", "/period-end/undo", {"job": "deferred-revenue", "year": y, "month": m}, expect)


def code(line):
    return re.search(r"DT\d\d", line["description"]).group(0)


def preview(m, y=2026):
    return call("GET", f"/period-end/preview?job=deferred-revenue&year={y}&month={m}")


if step in ("run", "ui"):
    cid = call("POST", "/companies", {"code": "T185", "name": "Don vi thu doanh thu chua thuc hien", "tax_code": None, "address": None,
                                      "phone": None, "email": None, "director": None, "chief_accountant": None, "cashier": None,
                                      "start_date": "2025-01-01", "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    call("POST", "/partners", {"code": "KH01", "name": "Khach thue", "is_customer": True, "is_supplier": False, "is_active": True})
    kh = int(sql(f"select id from partners where company_id = {cid} and code = 'KH01'"))
    # Thu trước 10 tr tiền thuê 3 tháng: Nợ 1111 / Có 3387.
    v = pk("2026-01-05", [{"debit_account": "1111", "credit_account": "3387", "amount": 10_000_000, "description": "Thu truoc tien thue", "partner_id": kh,
                           "job_id": None}])
    src = call("GET", "/deferred-revenues/sources")
    check(len(src) == 1 and src[0]["voucher_id"] == v and float(src[0]["amount"]) == 10_000_000, "chứng từ ghi Có 3387 chưa gắn khoản")

    # 1) Danh mục: kiểm tra TK / số tháng; khoản 1 từ chứng từ; khoản 2 bắt đầu 11/2025, đã phân bổ 200.000 trước khi dùng phần mềm.
    dr({"revenue_account": "3387"}, expect=400)
    dr({"deferred_account": "5113"}, expect=400)
    dr({"months": 0}, expect=400)
    dr({"revenue_account": "9999"}, expect=400)
    d1 = dr({"partner_id": kh, "source_voucher_id": v})
    d2 = dr({"code": "DT02", "name": "Dich vu bao tri 12 thang", "start_month": "2025-11-01", "months": 12, "amount": 1_200_000, "allocated_before": 200_000})
    st["d"] = [d1, d2]; save()
    dr({"code": "DT01"}, expect=400)                                       # trùng mã
    check(call("GET", "/deferred-revenues/sources") == [], "chứng từ đã gắn khoản → hết trong danh sách lập từ chứng từ")

    # 2) Tháng 01: DT01 3.333.333 (10 tr / 3), DT02 luỹ kế 3 tháng 300.000 − 200.000 đã phân bổ = 100.000.
    p = preview(1)
    amt = {code(l): float(l["amount"]) for l in p["lines"]}
    check(amt == {"DT01": 3_333_333, "DT02": 100_000} and all(l["debit"] == "3387" and l["credit"] == "5113" for l in p["lines"]),
          f"xem trước tháng 01 ({amt})")
    if step == "ui":
        run(1)
        print("cid", cid)
        sys.exit(0)
    r = run(1)
    check(float(r["total"]) == 3_433_333 and bal("3387") == -(10_000_000 - 3_433_333) and bal("5113") == -3_433_333, "chạy tháng 01: Nợ 3387 / Có 5113")
    check(sql(f"select voucher_type from vouchers where id = {r['voucher_id']}") == "DT"
          and sql(f"select partner_id from ledger_entries where voucher_id = {r['voucher_id']} and account = '3387' and debit = 3333333") == str(kh),
          "chứng từ DT, dòng 3387 theo khách hàng")
    # 3) Bỏ sót tháng 02, chạy tháng 03: bù luỹ kế (DT01 hết phần còn lại 6.666.667, DT02 200.000); chạy lại tháng 02 sau đó → chặn.
    r3 = run(3)
    check(float(r3["total"]) == 6_666_667 + 200_000, f"tháng 03 bù tháng 02 ({r3['total']})")
    run(2, expect=400)
    undo(3)
    r2 = run(2)
    check(float(r2["total"]) == 3_333_334 + 100_000, f"tháng 02: 3.333.334 + 100.000 ({r2['total']})")
    r3 = run(3)
    check(float(r3["total"]) == 3_333_333 + 100_000, f"tháng 03: 3.333.333 + 100.000 ({r3['total']})")
    check(bal("5113") == -10_300_000 and bal("3387") == -10_000_000 + 10_300_000, f"5113 = 10 tr (DT01) + 300.000 (DT02 trên sổ) ({bal('5113')})")
    lst = {x["id"]: x for x in call("GET", "/deferred-revenues")}
    check(float(lst[d1]["remaining"]) == 0 and float(lst[d2]["allocated"]) == 500_000 and float(lst[d2]["remaining"]) == 700_000
          and lst[d1]["line_count"] == 3, "danh sách: DT01 hết, DT02 đã phân bổ 500.000 còn 700.000")
    sch = call("GET", f"/deferred-revenues/{d2}")["schedule"]
    check(len(sch) == 12 and float(sch[0]["before"]) == 100_000 and float(sch[1]["before"]) == 100_000 and sch[2]["voucher_no"]
          and float(sch[2]["allocated"]) == 100_000 and sch[5]["voucher_no"] is None, "lịch DT02: 2 tháng trước phần mềm, tháng 01–03 trên sổ")
    check(code(preview(4)["lines"][0]) == "DT02" and len(preview(4)["lines"]) == 1, "tháng 04 chỉ còn DT02")

    # 4) Khoản đã phân bổ: không đổi TK / tháng bắt đầu, không giảm dưới số đã phân bổ, không xoá; ngừng theo dõi → không phân bổ.
    dr({"revenue_account": "5118", "partner_id": kh, "source_voucher_id": v}, oid=d1, expect=400)
    dr({"amount": 9_000_000, "partner_id": kh, "source_voucher_id": v}, oid=d1, expect=400)
    call("DELETE", f"/deferred-revenues/{d1}", expect=409)
    base2 = {"code": "DT02", "name": "Dich vu bao tri 12 thang", "start_month": "2025-11-01", "months": 12, "amount": 1_200_000, "allocated_before": 200_000}
    dr(dict(base2, amount=2_400_000), oid=d2)
    stt = {j["job"]: j for j in call("GET", "/period-end/status?year=2026&month=3")["jobs"]}
    check(stt["deferred-revenue"]["stale"] is True and stt["deferred-revenue"]["run"]["voucher_no"], "đổi số tiền → tháng 03 báo số liệu đã đổi")
    dr(dict(base2, is_active=False), oid=d2)
    check(preview(4)["lines"] == [], "ngừng theo dõi → tháng 04 không phân bổ")
    # 5) Huỷ hết → xoá được.
    undo(3); undo(2); undo(1)
    check(bal("3387") == -10_000_000 and bal("5113") == 0, "huỷ hết: 3387 về số thu trước")
    call("DELETE", f"/deferred-revenues/{d1}")
    call("DELETE", f"/deferred-revenues/{d2}")
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from deferred_revenue_lines where company_id = {cid}; delete from period_jobs where company_id = {cid}; "
                  f"delete from vouchers where company_id = {cid}; delete from deferred_revenues where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from partners"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)

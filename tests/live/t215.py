# Thử live (168): hợp đồng xây dựng theo Chuẩn mực kế toán số 15, TK 337.
#   Thiết lập trên hợp đồng bán + vụ việc (kiểm hợp đồng mua, TK sai); dự toán theo lần điều chỉnh; chi phí 621 / 622 / 627 chưa kết chuyển → chặn ghi nhận;
#   thanh toán theo tiến độ kế hoạch + tỷ lệ chi phí: hoá đơn Nợ 131 / Có 337, ghi nhận Nợ 337 / Có 5112 + Nợ 632 / Có 154 theo luỹ kế; chi phí loại trừ (đoạn 31);
#   khoản thưởng chờ / chấp thuận (người lập không tự duyệt); điều chỉnh dự toán sau kỳ cuối (đoạn 36); xoá kỳ cuối; kỳ đã khoá; hợp đồng theo khối lượng
#   thực hiện (doanh thu theo hoá đơn) + không ước tính đáng tin cậy (đoạn 32–34); danh sách / phải thu – phải trả theo tiến độ; Excel; B01; việc cần làm; quyền.
# Chạy: python -I tests/live/t215.py run | clean (run để lại dữ liệu cho ui/erp-215-shot.js).
import json, os, subprocess, sys, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state215.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
M = 1_000_000


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, h=None, raw=False):
    data, headers = None, dict(h or H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, out = r.status, r.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    if raw and code == expect:
        print(f"OK  {method} {path} -> {code} ({len(out)} byte)")
        return out
    txt = out.decode("utf-8", "replace")
    ok = code == expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:400] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if code >= 400:
        return json.loads(txt).get("message", txt) if txt.startswith("{") else txt
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(user, pw):
    return "Bearer " + call("POST", "/auth/login", {"username": user, "password": pw})["token"]


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]


def pk(date, lines, desc, partner=None, contract=None, expect=200):
    r = call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner, "partner_name": None,
                                   "partner_address": None, "contact_person": None, "description": desc, "currency": None, "exchange_rate": None,
                                   "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True, "contract_id": contract,
                                   "lines": [{"debit_account": d, "credit_account": c, "amount": a, "description": desc, "partner_id": p, "job_id": j}
                                             for d, c, a, p, j in lines]}, expect=expect)
    return r["id"] if isinstance(r, dict) else r


def setup_body(contract, job, billing="plan", method="cost", revenue="5112", **kw):
    b = {"contract_id": contract, "job_id": job, "billing_method": billing, "progress_method": method, "revenue_account": revenue, "billing_account": None,
         "wip_account": None, "cost_account": None, "direct_accounts": None, "physical_unit": None, "physical_total": None, "prior_cost": 0, "prior_revenue": 0,
         "prior_cost_recognized": 0, "prior_billed": 0, "status": "active", "note": None}
    b.update(kw)
    return b


def period(cc, end, reliable=True, excluded=0, note=None, survey=None, done=None, evidence=None, recoverable=None, preview=False, expect=200, h=None):
    return call("POST", f"/construction/{cc}/{'preview' if preview else 'periods'}",
                {"period_end": end, "reliable": reliable, "excluded_cost": excluded, "excluded_note": note, "survey_percent": survey, "physical_done": done,
                 "evidence": evidence, "recoverable_cost": recoverable}, expect=expect, h=h)


def lines_of(vid):
    return sql(f"select string_agg(debit_account || '/' || credit_account || ':' || (amount / 1000000)::int, ',' order by line_no) from voucher_lines where voucher_id = {vid}")


def row(asof, code):
    return next(x for x in call("GET", f"/construction?asOf={asof}") if x["contract_code"] == code)


if step == "run":
    cid = call("POST", "/companies", {"code": "T215", "name": "Nha thau xay dung thu VAS 15", "tax_code": "0109215215", "address": "Ha Noi", "phone": None,
                                      "email": None, "director": "Giam doc 215", "chief_accountant": "KTT 215", "cashier": None, "start_date": "2026-01-01",
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    check(sql(f"select nature || track_partner from accounts where company_id = {cid} and code = '337'") == "Btrue", "đơn vị mới có TK 337 lưỡng tính, theo dõi đối tượng")
    KH = call("POST", "/partners", {"code": "CDT", "name": "Chu dau tu A", "is_customer": True, "is_active": True})["id"]
    KH2 = call("POST", "/partners", {"code": "CDT2", "name": "Chu dau tu B", "is_customer": True, "is_active": True})["id"]
    NCC = call("POST", "/partners", {"code": "NCC", "name": "Nha cung cap vat lieu", "is_supplier": True, "is_active": True})["id"]
    J1 = call("POST", "/jobs", {"code": "CT01", "name": "Cong trinh nha xuong", "is_active": True})["id"]
    J2 = call("POST", "/jobs", {"code": "CT02", "name": "Cong trinh duong noi bo", "is_active": True})["id"]
    def contract(kind, partner, code, value, job=None):
        return call("POST", "/contracts", {"kind": kind, "code": code, "name": f"Hop dong {code}", "partner_id": partner, "sign_date": "2026-01-02", "start_date": None,
                                           "end_date": "2026-12-31", "value": value, "prior_invoiced": 0, "prior_paid": 0, "status": "active", "job_id": job,
                                           "payment_terms": None, "note": None})["id"]
    K1 = contract("sale", KH, "HDXD01", 1100 * M)
    K2 = contract("sale", KH2, "HDXD02", 550 * M)
    KP = contract("purchase", NCC, "HDM01", 100 * M)
    st.update(K1=K1, K2=K2, J1=J1, J2=J2, KH=KH); save()

    # ---------------- Thiết lập ----------------
    msg = call("POST", "/construction", setup_body(KP, J1), expect=400)
    check("hợp đồng bán" in msg, f"hợp đồng mua không lập hợp đồng xây dựng: {msg}")
    msg = call("POST", "/construction", setup_body(K1, J1, revenue="711"), expect=400)
    check("TK 511" in msg, f"TK doanh thu phải 511: {msg}")
    msg = call("POST", "/construction", setup_body(K1, J1, method="physical"), expect=400)
    check("tổng khối lượng" in msg, f"phương pháp khối lượng cần tổng khối lượng: {msg}")
    C1 = call("POST", "/construction", setup_body(K1, J1))["id"]
    msg = call("POST", "/construction", setup_body(K2, J1), expect=409)
    check("đã gắn" in msg, f"một vụ việc một hợp đồng xây dựng: {msg}")
    C2 = call("POST", "/construction", setup_body(K2, J2, billing="volume", method="survey"))["id"]
    st.update(C1=C1, C2=C2); save()
    opts = call("GET", "/construction/options")
    check(all(c["id"] not in (K1, K2) for c in opts["contracts"]) and all(c["id"] != KP for c in opts["contracts"]), "danh sách chọn bỏ hợp đồng đã thiết lập / hợp đồng mua")
    msg = call("POST", f"/construction/{C1}/estimates", {"effective_date": "2026-01-01", "base_revenue": 1000 * M, "total_cost": 800 * M, "reason": "ngắn"}, expect=400)
    check("lý do" in msg, "dự toán phải ghi căn cứ")
    call("POST", f"/construction/{C1}/estimates", {"effective_date": "2026-01-01", "base_revenue": 1000 * M, "total_cost": 800 * M, "reason": "Du toan theo hop dong ky 02/01"})

    # ---------------- Tháng 1: chi phí chưa kết chuyển → chặn ----------------
    pk("2026-01-20", [("621", "331", 120 * M, NCC, J1), ("622", "3341", 60 * M, None, J1), ("6277", "331", 20 * M, NCC, J1)], "Chi phi thang 1 CT01")
    pv = period(C1, "2026-01-31", preview=True)
    check(pv["cost_incurred"] == 200 * M and pv["unallocated"] == 200 * M and "chưa kết chuyển" in pv["warnings"][0], "xem trước: 200 tr chi phí chưa kết chuyển vào 154")
    msg = period(C1, "2026-01-31", expect=409)
    check("kết chuyển" in msg, f"chặn ghi nhận khi còn chi phí trực tiếp chưa kết chuyển: {msg}")
    pk("2026-01-31", [("154", "621", 120 * M, None, J1), ("154", "622", 60 * M, None, J1), ("154", "6277", 20 * M, None, J1)], "Ket chuyen chi phi CT01")
    pk("2026-01-25", [("131", "337", 300 * M, KH, J1), ("131", "33311", 30 * M, KH, None)], "Hoa don theo tien do dot 1", KH)
    pv = period(C1, "2026-01-31", preview=True)
    check((pv["percent"], pv["cum_revenue"], pv["cum_cost"], pv["billed"]) == (25, 250 * M, 200 * M, 300 * M),
          f"tỷ lệ chi phí 200/800 = 25% → doanh thu 250, giá vốn 200; hoá đơn 300 ({pv['percent']}, {pv['cum_revenue']}, {pv['billed']})")
    check(pv["progress_payable"] == 50 * M and pv["progress_receivable"] == 0, "hoá đơn vượt doanh thu → phải trả theo tiến độ kế hoạch 50 tr")
    p1 = period(C1, "2026-01-31")
    check(lines_of(p1["voucher_id"]) == "337/5112:250,632/154:200", f"phiếu ghi nhận tháng 1: {lines_of(p1['voucher_id'])}")
    check(sql(f"select string_agg(distinct partner_id || '|' || job_id, ',') from voucher_lines where voucher_id = {p1['voucher_id']}") == f"{KH}|{J1}", "dòng phiếu ghi nhận gắn khách hàng + vụ việc của hợp đồng")
    msg = period(C1, "2026-01-31", expect=409)
    check("sau kỳ cuối" in msg, "kỳ ghi nhận phải sau kỳ cuối")

    # ---------------- Tháng 2: vật liệu tại công trường chưa lắp đặt (đoạn 31) ----------------
    pk("2026-02-20", [("154", "331", 240 * M, NCC, J1)], "Chi phi thang 2 CT01 gom vat lieu chua lap dat")
    msg = period(C1, "2026-02-28", excluded=40 * M, note="ngắn", expect=400)
    check("đoạn 31" in msg, "chi phí loại trừ phải ghi nội dung")
    p2 = period(C1, "2026-02-28", excluded=40 * M, note="Thep tai cong truong chua lap dat 40 tr")
    check((p2["revenue_this"], p2["cost_this"]) == (250 * M, 200 * M), f"tháng 2: (440 − 40) / 800 = 50% → doanh thu kỳ 250, giá vốn kỳ 200 ({p2['revenue_this']}, {p2['cost_this']})")

    # ---------------- Khoản thưởng, điều chỉnh dự toán (đoạn 14, 36) ----------------
    v1 = call("POST", f"/construction/{C1}/variations", {"kind": "bonus", "description": "Thuong hoan thanh som 1 thang", "amount": 100 * M, "cost_change": 0})["id"]
    v2 = call("POST", f"/construction/{C1}/variations", {"kind": "variation", "description": "Phat sinh them hang muc mai che", "amount": 50 * M, "cost_change": 40 * M})["id"]
    msg = call("POST", f"/construction/variations/{v1}/decide", {"status": "approved", "date": "2026-02-15", "note": "Bien ban chap thuan so 05"}, expect=409)
    check("sau kỳ ghi nhận cuối" in msg, f"ngày chấp thuận phải sau kỳ cuối: {msg}")
    call("POST", f"/construction/variations/{v1}/decide", {"status": "approved", "date": "2026-03-05", "note": "Bien ban chap thuan thuong so 05"})
    msg = call("POST", f"/construction/{C1}/estimates", {"effective_date": "2026-02-01", "base_revenue": 1000 * M, "total_cost": 1000 * M, "reason": "Truot gia vat lieu"}, expect=409)
    check("đoạn 36" in msg, "điều chỉnh dự toán phải có hiệu lực sau kỳ cuối")
    call("POST", f"/construction/{C1}/estimates", {"effective_date": "2026-03-01", "base_revenue": 1000 * M, "total_cost": 1000 * M, "reason": "Truot gia vat lieu thep quy 1"})
    pk("2026-03-20", [("154", "331", 100 * M, NCC, J1)], "Chi phi thang 3 CT01")
    pv = period(C1, "2026-03-31", excluded=40 * M, note="Thep tai cong truong chua lap dat 40 tr", preview=True)
    check((pv["total_revenue"], pv["total_cost"], pv["percent"]) == (1100 * M, 1000 * M, 50),
          f"tháng 3: doanh thu 1000 + thưởng 100 (khoản chờ duyệt không tính), chi phí 1000; (540 − 40) / 1000 = 50% ({pv['total_revenue']}, {pv['percent']})")
    check((pv["revenue_this"], pv["cost_this"]) == (50 * M, 100 * M), f"kỳ này: doanh thu 550 − 500 = 50, giá vốn 500 − 400 = 100 ({pv['revenue_this']}, {pv['cost_this']})")
    p3 = period(C1, "2026-03-31", excluded=40 * M, note="Thep tai cong truong chua lap dat 40 tr")
    msg = call("DELETE", f"/construction/{C1}/periods/{p2['id']}", expect=409)
    check("cuối cùng" in msg, "chỉ xoá kỳ cuối")
    call("DELETE", f"/construction/{C1}/periods/{p3['id']}")
    check(sql(f"select count(*) from vouchers where id = {p3['voucher_id']}") == "0", "xoá kỳ cuối xoá phiếu ghi nhận")
    p3 = period(C1, "2026-03-31", excluded=40 * M, note="Thep tai cong truong chua lap dat 40 tr")
    st["p3"] = p3["id"]; save()
    msg = call("DELETE", f"/construction/{C1}/estimates/{sql(f'select id from construction_estimates where construction_id = {C1} and effective_date = date \'2026-03-01\'')}", expect=409)
    check("đã dùng" in msg, "dự toán đã dùng cho kỳ ghi nhận không xoá được")

    # ---------------- Kỳ đã khoá ----------------
    pk("2026-04-10", [("154", "331", 50 * M, NCC, J1)], "Chi phi thang 4 CT01")
    call("PUT", "/periods/2026/4", {"locked": True})
    msg = period(C1, "2026-04-30", excluded=40 * M, note="Thep tai cong truong chua lap dat 40 tr", expect=400)
    check("khoá sổ" in msg, f"tháng 4 đã khoá → không ghi nhận được: {msg}")
    check(call("GET", f"/construction/{C1}")["periods"][-1]["period_end"].startswith("2026-03-31"), "không lưu kỳ khi lập phiếu lỗi")
    call("PUT", "/periods/2026/4", {"locked": False})

    # ---------------- Hợp đồng theo khối lượng thực hiện, không ước tính đáng tin cậy ----------------
    call("POST", f"/construction/{C2}/estimates", {"effective_date": "2026-01-01", "base_revenue": 500 * M, "total_cost": 400 * M, "reason": "Du toan duong noi bo"})
    pk("2026-03-10", [("154", "331", 100 * M, NCC, J2)], "Chi phi CT02")
    pk("2026-03-25", [("131", "5112", 80 * M, KH2, J2), ("131", "33311", 8 * M, KH2, None)], "Hoa don khoi luong xac nhan dot 1", KH2)
    msg = period(C2, "2026-03-31", reliable=False, evidence="ngắn", expect=400)
    check("lý do" in msg, "không đáng tin cậy phải ghi lý do")
    pu = period(C2, "2026-03-31", reliable=False, evidence="Chua xac dinh duoc tong chi phi do dieu chinh thiet ke", recoverable=90 * M)
    check(lines_of(pu["voucher_id"]) == "632/154:100" and any("đoạn 34" in w for w in pu["warnings"]),
          f"khối lượng + không đáng tin cậy: chỉ giá vốn = chi phí đã phát sinh 100, doanh thu theo hoá đơn, báo 10 tr không thu hồi ({lines_of(pu['voucher_id'])})")
    pk("2026-04-25", [("131", "5112", 120 * M, KH2, J2), ("131", "33311", 12 * M, KH2, None)], "Hoa don khoi luong xac nhan dot 2", KH2)
    pv = period(C2, "2026-04-30", preview=True)
    check((pv["percent"], pv["cum_revenue"], pv["cum_cost"], pv["cost_this"]) == (40, 200 * M, 100 * M, 0),
          f"đáng tin cậy: hoá đơn 200 / 500 = 40% → giá vốn 160 nhưng chỉ bằng chi phí đã phát sinh 100 ({pv['percent']}, {pv['cum_cost']})")
    check(not any(e["credit"] == "5112" for e in pv["entries"]), "theo khối lượng: không ghi doanh thu lần hai")

    # ---------------- Danh sách, trình bày, Excel, B01 ----------------
    r1 = row("2026-03-31", "HDXD01")
    print("   ", {k: r1[k] for k in ("percent", "cum_revenue", "cum_cost", "billed", "progress_receivable", "progress_payable", "wip", "expected_profit", "pending_variations")})
    check((r1["cum_revenue"], r1["cum_cost"], r1["billed"], r1["progress_receivable"], r1["wip"]) == (550 * M, 500 * M, 300 * M, 250 * M, 40 * M),
          "luỹ kế 31/03: doanh thu 550, giá vốn 500, hoá đơn 300 → phải thu theo tiến độ 250; dở dang 40 (vật liệu chưa lắp đặt)")
    check(r1["expected_profit"] == 100 * M and r1["pending_variations"] == 1 and r1["stale"] is False, "lãi dự kiến 100, 1 khoản chờ duyệt")
    check(sql(f"select sum(debit - credit) / 1000000 from ledger_entries where company_id = {cid} and account = '337'") == "250.0000000000000000"
          or sql(f"select (sum(debit - credit) / 1000000)::int from ledger_entries where company_id = {cid} and account = '337'") == "250", "dư Nợ 337 = 250 tr")
    xl = call("GET", "/construction/export?asOf=2026-03-31", raw=True)
    check(xl[:2] == b"PK", f"Excel ({len(xl)} byte)")
    b01 = call("GET", "/reports/financial?code=B01&from=2026-01-01&to=2026-03-31")
    L = {l["code"]: l for l in b01["lines"] if l["code"]}
    cur = lambda c: L[c].get("current", L[c].get("value"))
    print("    B01 136 =", cur("136"), " 270 =", cur("270"), " 440 =", cur("440"))
    check(cur("136") >= 250 * M and cur("270") == cur("440"), "B01: phải thu theo tiến độ (dư Nợ 337) vào phải thu ngắn hạn khác; tổng tài sản = tổng nguồn vốn")

    # ---------------- Việc cần làm, khoá sổ ----------------
    todo = {i["key"]: i for i in call("GET", "/todo")["items"]}
    check("construction-period" in todo and "HDXD01" in todo["construction-period"]["detail"], f"việc cần làm: {todo.get('construction-period', {}).get('title')}")
    cc = {i["key"]: i for i in call("GET", "/periods/2026/4/close-check")["items"]}
    check(cc.get("construction", {}).get("count") == 2, f"kiểm tra khoá sổ tháng 4: {cc.get('construction', {}).get('title')}")

    # ---------------- Quyền ----------------
    rr = call("POST", "/roles", {"code": "XEM215", "name": "Xem 215", "permissions": ["report.view", "voucher.view", "voucher.edit", "cat.view"]})
    st["roles"] = [rr["id"]]; save()
    u = call("POST", "/users", {"must_change_password": False, "username": "xem215", "full_name": "Ke toan 215", "email": None, "password": "Thu@123456", "role_id": rr["id"], "is_admin": False,
                                "is_active": True, "company_ids": [cid]})
    st["users"] = [u["id"]]; save()
    hu = {"X-Company-Id": str(cid), "Authorization": login("xem215", "Thu@123456")}
    check(len(call("GET", "/construction?asOf=2026-03-31", h=hu)) == 2, "người dùng xem được danh sách")
    period(C1, "2026-04-30", excluded=40 * M, note="Thep tai cong truong chua lap dat 40 tr", expect=403, h=hu)
    v3 = call("POST", f"/construction/{C1}/variations", {"kind": "claim", "description": "Boi thuong do chu dau tu cham ban giao mat bang", "amount": 30 * M,
                                                          "cost_change": 0}, h=hu)["id"]
    call("POST", f"/construction/variations/{v3}/decide", {"status": "approved", "date": "2026-04-30", "note": "Van ban dong y boi thuong so 9"}, expect=403, h=hu)
    msg = call("DELETE", f"/construction/{C1}", expect=409)
    check("kỳ ghi nhận" in msg, "hợp đồng đã có kỳ ghi nhận không xoá được")
    n = int(sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'construction'"))
    check(n >= 12, f"nhật ký hợp đồng xây dựng ({n})")
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from construction_contracts where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from contracts where company_id = {cid}; delete from jobs where company_id = {cid}; delete from fiscal_periods where company_id = {cid}; "
                  f"delete from partners where company_id = {cid}; delete from audit_log where company_id = {cid}; "
                  f"delete from company_settings where company_id = {cid}; delete from companies where id = {cid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid} or (entity = 'user' and entity_id = '{uid}'); delete from user_companies where user_id = {uid}; "
                  f"delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)

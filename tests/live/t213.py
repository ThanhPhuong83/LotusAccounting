# Thử live (166): giao dịch liên kết theo Nghị định 255/2026/NĐ-CP.
#   Danh mục bên liên kết (hình thức A–M, quốc gia, MST hoặc lý do, thuế suất / ưu đãi, gắn đối tượng — một đối tượng một bên liên kết);
#   gom giao dịch từ sổ cái theo đối tượng + ánh xạ TK (bán ra / mua vào, chỉ đối ứng TK thanh toán — giá vốn không tính), sửa ánh xạ, chỉnh tay từng dòng;
#   khống chế lãi vay 30% (lãi vay gắn khế ước, khoản vay ODA điểm c không chịu khống chế, lãi tiền gửi theo TK khai, khấu hao), chuyển kỳ 5 năm
#   (số đầu kỳ, hết hạn, năm cũ trừ trước), miễn trừ Điều 20 (khoản 1, điểm a, c; ngưỡng là tham số), Mục III hồ sơ + phương pháp → B6;
#   chốt → điều chỉnh 03/TNDN (B4 / B6 / B11), chốt theo thứ tự năm, bỏ chốt có lý do, chặn khi đã lập bút toán chênh lệch quyết toán,
#   khoá sửa khi đã chốt, số liệu đổi sau chốt, kết xuất Excel / PDF Phụ lục I + bộ hồ sơ quyết toán; quyền.
# Chạy: python -I tests/live/t213.py run | clean (run để lại dữ liệu cho ui/erp-213-shot.js — năm 2026 đã chốt, 2027 bản nháp).
import io, json, os, subprocess, sys, urllib.request, urllib.error, zipfile
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state213.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
M = 1_000_000


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, h=None):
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
    txt = out.decode("utf-8", "replace")
    ok = code == expect if isinstance(expect, int) else code in expect
    print(f"{'OK ' if ok else 'BAD'} {method} {path} -> {code} {txt[:400] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    if code >= 400:
        return json.loads(txt).get("message", txt) if txt.startswith("{") else txt
    return json.loads(txt) if txt and txt[0] in "[{" else None


def raw(path):
    req = urllib.request.Request(B + path, headers=H)
    with urllib.request.urlopen(req) as r:
        return r.read()


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(user, pw):
    return "Bearer " + call("POST", "/auth/login", {"username": user, "password": pw})["token"]


H["Authorization"] = login("admin", "Admin@123")
step = sys.argv[1]


def user(code, perms, cid):
    r = call("POST", "/roles", {"code": code, "name": f"Vai tro {code}", "permissions": perms})
    st.setdefault("roles", []).append(r["id"]); save()
    u = call("POST", "/users", {"must_change_password": False, "username": code.lower(), "full_name": f"Nguoi dung {code}", "email": None, "password": "Thu@123456", "role_id": r["id"],
                                "is_admin": False, "is_active": True, "company_ids": [cid]})
    st.setdefault("users", []).append(u["id"]); save()
    return u["id"]


def hdr(code):
    return {"X-Company-Id": str(st["cid"]), "Authorization": login(code.lower(), "Thu@123456")}


def pk(date, dr, cr, amount, desc, partner=None, loan=None):
    return call("POST", "/vouchers", {"voucher_type": "PK", "voucher_no": None, "voucher_date": date, "posting_date": date, "partner_id": partner,
                                      "partner_name": None, "partner_address": None, "contact_person": None, "description": desc, "currency": None,
                                      "exchange_rate": None, "bank_account_id": None, "header_account": None, "attachments_count": 0, "post": True,
                                      "lines": [{"debit_account": dr, "credit_account": cr, "amount": amount, "description": desc, "partner_id": partner,
                                                 "job_id": None, "loan_id": loan}]})["id"]


def drop_voucher(vid):
    call("POST", f"/vouchers/{vid}/unpost")
    call("DELETE", f"/vouchers/{vid}")


def loan(code, partner, cap_exempt=None, lend=False, expect=200):
    b = {"code": code, "contract_no": f"HD-{code}", "lender_id": partner, "account": "1283" if lend else "3411", "currency": "VND", "amount": 500 * M,
         "interest_rate": 8, "start_date": "2026-01-01", "end_date": "2028-12-31", "opening_balance": 0, "repayment_method": "none", "term_months": None,
         "payment_day": None, "accrue_interest": False, "note": None, "is_active": True}
    if not lend:
        b["cap_exempt"] = cap_exempt
    r = call("POST", "/lendings" if lend else "/loans", b, expect=expect)
    return r["id"] if isinstance(r, dict) else r


def party(code, name, country, forms, partners, tax="MST" , reason=None, rate=20, individual=False, expect=200, pid=None, incentive=False):
    b = {"code": code, "name": name, "country": country, "tax_code": tax, "no_tax_code_reason": reason, "is_individual": individual, "forms": forms,
         "valid_from": None, "valid_to": None, "cit_rate": rate, "has_incentive": incentive, "note": None, "is_active": True, "partner_ids": partners}
    r = call("PUT" if pid else "POST", f"/rpt/parties/{pid}" if pid else "/rpt/parties", b, expect=expect)
    return r["id"] if isinstance(r, dict) else r


def decl(year, expect=200, **kw):
    b = {"sector": None, "has_intangible": False, "company_incentive": False, "apa": False, "ex1": False, "ex2a": False, "ex2b": False, "ex2c": False,
         "include_b4": True, "include_b6": True, "include_b11": True, "profit_inputs": {}, "rates": [], "dossier": []}
    b.update(kw)
    return call("PUT", f"/rpt/declaration/{year}", b, expect=expect)


def get(year):
    return call("GET", f"/rpt/declaration?year={year}")


def cell(d, party_id, cat):
    return next((c for c in d["cells"] if c["party_id"] == party_id and c["category"] == cat), None)


def prow(d, code):
    return next(r for r in d["profit"] if r["code"] == code)


def settings_body(**kw):
    s = call("GET", "/rpt/settings")
    b = {k: s["settings"][k] for k in ("is_credit_or_insurance", "interest_expense_accounts", "interest_expense_contra", "interest_income_accounts",
                                       "purchase_contra", "sale_contra", "cap_percent", "carry_years", "ex2a_revenue", "ex2a_rpt", "ex2c_revenue",
                                       "margin_distribution", "margin_production", "margin_processing")}
    b["map"] = s["map"]
    b.update(kw)
    return b


def cit_line(year, code):
    return next(l for l in call("GET", f"/tax/cit-annual?year={year}")["lines"] if l["code"] == code)["value"]


if step == "run":
    cid = call("POST", "/companies", {"code": "T213", "name": "Don vi thu giao dich lien ket", "tax_code": "0109213213", "address": "Ha Noi", "phone": "0243",
                                      "email": "kt@t213.vn", "director": "Giam doc 213", "chief_accountant": None, "cashier": None, "start_date": "2026-01-01",
                                      "is_active": True})["id"]
    st["cid"] = cid; save()
    H["X-Company-Id"] = str(cid)
    P = {}
    for code, name, kind in [("ME", "Cong ty me Singapore", "is_supplier"), ("CON", "Cong ty con Viet Nam", "is_customer"), ("GD", "Ong Giam doc", "is_employee"),
                             ("KH", "Khach hang doc lap", "is_customer"), ("BANK", "Ngan hang doc lap", "is_supplier"), ("CON2", "Chi nhanh cong ty con", "is_customer")]:
        P[code] = call("POST", "/partners", {"code": code, "name": name, kind: True, "is_active": True})["id"]
    st["P"] = P; save()
    RO = user("XEM213", ["report.view", "voucher.view", "cat.view"], cid)
    hro = hdr("XEM213")

    # ---------------- Khế ước: vay ngân hàng, vay ODA (điểm c), vay giám đốc; cho vay công ty con ----------------
    msg = loan("KV-X", P["BANK"], cap_exempt="khac", expect=400)
    check("không áp dụng khống chế" in msg, f"loại khoản vay điểm c không hợp lệ: {msg}")
    K = {"BANK": loan("KV-BANK", P["BANK"]), "ODA": loan("KV-ODA", P["BANK"], "oda"), "GD": loan("KV-GD", P["GD"]), "CV": loan("KCV-CON", P["CON"], lend=True)}
    check(next(x for x in call("GET", "/loans") if x["code"] == "KV-ODA")["cap_exempt"] == "oda", "khế ước vay lưu loại điểm c")
    st["K"] = K; save()

    # ---------------- Sổ năm 2026 ----------------
    pk("2026-03-10", "131", "5111", 200 * M, "Ban hang cho cong ty con", P["CON"])
    pk("2026-03-10", "632", "1561", 150 * M, "Gia von ban cho cong ty con", P["CON"])
    pk("2026-04-10", "131", "5113", 50 * M, "Dich vu cho cong ty me", P["ME"])
    pk("2026-04-15", "1561", "331", 300 * M, "Mua hang cua cong ty me", P["ME"])
    pk("2026-05-15", "2112", "331", 100 * M, "Mua may cua cong ty con", P["CON"])
    st["mgmt"] = pk("2026-06-30", "6427", "331", 40 * M, "Phi quan ly tap doan", P["ME"])
    pk("2026-06-30", "6428", "331", 10 * M, "Phi quang cao tap doan", P["ME"])
    pk("2026-09-30", "635", "1121", 30 * M, "Lai vay giam doc", P["GD"], K["GD"])
    pk("2026-09-30", "635", "1121", 200 * M, "Lai vay ngan hang", P["BANK"], K["BANK"])
    pk("2026-09-30", "635", "1121", 20 * M, "Lai vay ODA", P["BANK"], K["ODA"])
    pk("2026-06-30", "1121", "515", 5 * M, "Lãi tiền gửi tháng 6", None)
    pk("2026-02-01", "1283", "1121", 300 * M, "Cho cong ty con vay", P["CON"], K["CV"])
    pk("2026-12-31", "1388", "515", 10 * M, "Lai cho vay cong ty con", P["CON"], K["CV"])
    pk("2026-12-31", "6424", "2141", 12 * M, "Khau hao TSCD", None)
    pk("2026-08-01", "131", "5111", 1000 * M, "Ban hang khach doc lap", P["KH"])
    pk("2026-08-01", "632", "1561", 600 * M, "Gia von khach doc lap", P["KH"])

    # ---------------- Danh mục bên liên kết ----------------
    msg = party("X", "Thieu hinh thuc", "Việt Nam", [], [], expect=400)
    check("hình thức" in msg, f"phải chọn hình thức A–M: {msg}")
    msg = party("X", "Hinh thuc sai", "Việt Nam", ["f"], [], expect=400)
    check("không hợp lệ" in msg, f"hình thức ngoài A–M: {msg}")
    msg = party("X", "Khong MST", "Việt Nam", ["a"], [], tax=None, expect=400)
    check("lý do" in msg, f"không có MST thì phải ghi lý do: {msg}")
    ME = party("ME", "Cong ty me Singapore", "Singapore", ["a"], [P["ME"]], tax="SG-201912345K", rate=17)
    CON = party("CON", "Cong ty con Viet Nam", "Việt Nam", ["đ", "a"], [P["CON"], P["CON2"]], tax="0109000001")
    GD = party("GD", "Ong Giam doc", "Việt Nam", ["l"], [P["GD"]], tax=None, reason="Ca nhan chua dang ky ma so thue", individual=True)
    msg = party("X2", "Trung doi tuong", "Việt Nam", ["b"], [P["CON"]], expect=409)
    check("đã gắn với bên liên kết" in msg, f"một đối tượng một bên liên kết: {msg}")
    msg = party("ME", "Trung ma", "Việt Nam", ["b"], [], expect=409)
    check("đã có" in msg, f"trùng mã: {msg}")
    call("POST", "/rpt/parties", {"code": "Z", "name": "z", "country": None, "tax_code": "1", "no_tax_code_reason": None, "is_individual": False, "forms": ["a"],
                                  "valid_from": None, "valid_to": None, "cit_rate": None, "has_incentive": False, "note": None, "is_active": True,
                                  "partner_ids": []}, expect=403, h=hro)
    lst = {p["code"]: p for p in call("GET", "/rpt/parties", h=hro)}
    check(lst["CON"]["forms"] == ["đ", "a"][::-1] and len(lst["CON"]["partners"]) == 2, f"hình thức sắp theo thứ tự a…m, 2 đối tượng: {lst['CON']}")
    check(lst["GD"]["tax_code"] is None and lst["GD"]["no_tax_code_reason"], "cá nhân không MST lưu lý do")
    st.update(ME=ME, CON=CON, GD=GD); save()

    # ---------------- Gom giao dịch + ánh xạ ----------------
    tx = call("GET", f"/rpt/transactions?year=2026&partyId={CON}")
    accs = sorted({(t["account"], t["side"], t["category"]) for t in tx})
    check(accs == [("2112", "purchase", "1.1"), ("5111", "sale", "1.2"), ("515", "sale", "2.4.2")], f"giao dịch CON (giá vốn, cho vay gốc không tính): {accs}")
    d = get(2026)
    check(d["totals"]["book_sale"] == 260 * M and d["totals"]["book_purchase"] == 480 * M, f"tổng bán ra / mua vào: {d['totals']}")
    check(cell(d, ME, "2.5")["purchase"] == 50 * M and cell(d, ME, "2.5")["sale"] == 50 * M, "ME: phí quản lý + quảng cáo vào dịch vụ khác (mặc định)")
    check(cell(d, GD, "2.4.2")["purchase"] == 30 * M, "lãi vay giám đốc → lãi vay")
    msg = call("PUT", "/rpt/settings", settings_body(map=[{"side": "sale", "prefix": "33a", "category": None}]), expect=400)
    check("chỉ chữ số" in msg, f"TK ánh xạ sai: {msg}")
    call("PUT", "/rpt/settings", settings_body(cap_percent=0), expect=400)
    mp = settings_body()["map"] + [{"side": "purchase", "prefix": "6428", "category": "2.2"}]
    call("PUT", "/rpt/settings", settings_body(map=mp))
    d = get(2026)
    check(cell(d, ME, "2.2")["purchase"] == 10 * M and cell(d, ME, "2.5")["purchase"] == 40 * M, "ánh xạ 6428 → quảng cáo, tiếp thị")
    line_id = int(sql(f"select id from voucher_lines where voucher_id = {st['mgmt']}"))
    msg = call("PUT", f"/rpt/overrides/{line_id}", {"category": "2.3", "exclude": False, "reason": "ngan"}, expect=400)
    check("Lý do" in msg, f"chỉnh tay cần lý do: {msg}")
    call("PUT", f"/rpt/overrides/{line_id}", {"category": "2.3", "exclude": False, "reason": "Phi quan ly tap doan theo hop dong dich vu quan ly"})
    d = get(2026)
    check(cell(d, ME, "2.3")["purchase"] == 40 * M and cell(d, ME, "2.5")["purchase"] == 0, "chỉnh tay dòng phí quản lý → quản lý kinh doanh, tư vấn")
    t = next(x for x in call("GET", f"/rpt/transactions?year=2026&partyId={ME}") if x["line_id"] == line_id)
    check(t["overridden"] and t["map_category"] == "2.5" and t["category"] == "2.3", f"chi tiết giao dịch có dấu chỉnh tay: {t}")

    # ---------------- Lãi vay: trước / sau khai TK lãi tiền gửi ----------------
    i0 = d["interest"]
    check(i0["interest"] == 250 * M and i0["interest_exempt"] == 20 * M and i0["interest_income"] == 10 * M and i0["depreciation"] == 12 * M,
          f"9.1 gồm lãi vay gắn khế ước, 8.1 chỉ lãi cho vay theo khế ước: {i0}")
    check(any("chưa tính vào lãi tiền gửi" in w for w in d["warnings"]), "cảnh báo Có 515 diễn giải 'lãi' chưa khai TK")
    call("PUT", "/rpt/settings", settings_body(interest_income_accounts=["515"]))
    call("PUT", "/rpt/interest-opening", {"lines": [{"origin_year": 2020, "amount": 7 * M, "note": "Het han"},
                                                    {"origin_year": 2024, "amount": 10 * M, "note": "Theo quyet toan 2024"}]})
    call("PUT", "/rpt/interest-opening", {"lines": [{"origin_year": 2024, "amount": 1, "note": None}, {"origin_year": 2024, "amount": 2, "note": None}]}, expect=400)
    d = get(2026)
    it = d["interest"]
    check(it["interest_income"] == 15 * M and it["ebitda"] == 450 * M and it["cap"] == 135 * M and it["net_subject"] == 215 * M and it["disallowed"] == 80 * M,
          f"(13) 450tr, trần 30% 135tr, thuần chịu khống chế 215tr (trừ ODA) → không được trừ 80tr: {it}")
    check(it["ratio14"] == 52.22 and it["ratio16"] == 54.44 and it["carry_in"] == 10 * M and [c["origin"] for c in it["carry"]] == [2024],
          f"tỷ lệ (14), (16); 2020 hết hạn, 2024 còn chuyển: {it}")
    check(prow(d, "13")["c6"] == 450 * M and prow(d, "9.1.b")["c6"] == 80 * M and prow(d, "15.2")["c6"] == 10 * M and prow(d, "11")["c6"] == 203 * M
          and prow(d, "12")["c6"] == 438 * M, "Mục IV: dòng 11, 12, 13, 9.1.b, 15.2")
    check(d["cit"]["b4"] == 80 * M and d["cit"]["b11"] == 0, f"B4 80tr, không còn chỗ trừ lãi năm trước: {d['cit']}")

    # ---------------- Miễn trừ Điều 20 ----------------
    ex = {e["key"]: e for e in d["exemptions"]}
    check(not ex["ex1"]["met"] and "Singapore" in ex["ex1"]["reason"], f"khoản 1: có bên liên kết nước ngoài: {ex['ex1']}")
    check(ex["ex2a"]["met"], f"điểm a: doanh thu < 50 tỷ, GDLK < 30 tỷ: {ex['ex2a']}")
    check(not ex["ex2c"]["met"] and "lĩnh vực" in ex["ex2c"]["reason"], "điểm c: chưa chọn lĩnh vực")
    call("PUT", "/rpt/settings", settings_body(ex2a_revenue=1_000_000_000))
    check(not {e["key"]: e for e in get(2026)["exemptions"]}["ex2a"]["met"], "ngưỡng điểm a là tham số (1 tỷ → không đạt)")
    call("PUT", "/rpt/settings", settings_body(ex2a_revenue=50_000_000_000))
    decl(2026, sector="distribution", ex2a=True)
    d = get(2026)
    ex = {e["key"]: e for e in d["exemptions"]}
    check(ex["ex2c"]["met"] and "35.04" in ex["ex2c"]["reason"].replace(",", "."), f"điểm c: tỷ suất (12)/(3) 35,04% ≥ 5%: {ex['ex2c']}")
    check(all(c["sale_arm"] is None and c["sale_method"] is None for c in d["cells"]) and prow(d, "1")["c3"] is None,
          "miễn điểm a: Mục III chỉ cột (3)/(7), Mục IV không cột (3)–(5)")
    decl(2026, sector="distribution", ex1=True)
    msg = call("POST", "/rpt/declaration/2026/confirm", expect=409)
    check("khoản 1 Điều 20" in msg, f"đánh dấu miễn khoản 1 khi chưa đủ điều kiện → không chốt: {msg}")

    # ---------------- Mục III hồ sơ, Mục IV cột (3)–(5), tỷ suất ----------------
    msg = decl(2026, sector="distribution", dossier=[{"party_id": CON, "category": "1.1", "sale_arm": None, "sale_method": None, "purchase_arm": 100 * M,
                                                      "purchase_method": None, "collection": None, "apa": False}], expect=400)
    check("phương pháp" in msg, f"nhập giá trị hồ sơ phải chọn phương pháp: {msg}")
    dossier = [{"party_id": CON, "category": "1.2", "sale_arm": 220 * M, "sale_method": "PP1", "purchase_arm": None, "purchase_method": None, "collection": None, "apa": False},
               {"party_id": ME, "category": "2.3", "sale_arm": None, "sale_method": None, "purchase_arm": 40 * M, "purchase_method": "PP2-2", "collection": 1 * M, "apa": False}]
    decl(2026, sector="distribution", dossier=dossier, profit_inputs={"1": [200 * M, None, 1050 * M], "2": [0, None, 0], "4": [150 * M, None, 600 * M]},
         rates=[{"label": "loi nhuan thuan tren doanh thu thuan (PP2-3)", "hs": 4.5, "apa": None, "actual": None}])
    d = get(2026)
    c = cell(d, CON, "1.2")
    check(c["sale_diff"] == 20 * M and c["profit"] == 20 * M and c["sale_method"] == "PP1", f"(5)=(4)-(3) = 20tr, (11) = 20tr: {c}")
    check(cell(d, ME, "2.3")["profit"] == 0 and cell(d, ME, "2.3")["collection"] == 1 * M, "ME quản lý: (9) = 0, cột (12) thu hộ")
    check(d["cit"]["b6"] == 20 * M, f"B6 = tổng (11) = 20tr: {d['cit']}")
    check(any("chưa nhập giá trị mua vào" in w and "Cong ty me" in w for w in d["warnings"]), "cảnh báo dòng chưa nhập giá trị theo hồ sơ")
    check(prow(d, "3")["c3"] == 200 * M and prow(d, "5")["c3"] == 50 * M and prow(d, "5")["c5"] == 450 * M and prow(d, "17.1")["c3"] == 4.5,
          "Mục IV cột (3)/(5) theo kế toán nhập, dòng (3), (5) tự tính; tỷ suất 17.1")
    w = call("GET", "/tax/cit-annual?year=2026")["warnings"]
    check(any("chưa chốt kê khai Phụ lục I" in x for x in w), "quyết toán TNDN cảnh báo chưa chốt Phụ lục I")

    # ---------------- Năm 2027 + thứ tự chốt ----------------
    pk("2027-03-10", "131", "5111", 100 * M, "Ban hang cho cong ty con 2027", P["CON"])
    pk("2027-09-30", "635", "1121", 10 * M, "Lai vay ngan hang 2027", P["BANK"], K["BANK"])
    decl(2027, sector="distribution")
    msg = call("POST", "/rpt/declaration/2027/confirm", expect=409)
    check("2026 chưa chốt" in msg, f"chốt theo thứ tự năm: {msg}")
    r = call("POST", "/rpt/declaration/2026/confirm")
    check(r["b4"] == 80 * M and r["b6"] == 20 * M and r["b11"] == 0, f"chốt 2026: {r}")
    adj = {a["source"]: a for a in call("GET", "/tax/cit-adjustments?year=2026")["rows"] if a["source"]}
    check(adj["rpt:2026:interest"]["kind"] == "nondeductible" and adj["rpt:2026:interest"]["amount"] == 80 * M and adj["rpt:2026:arm"]["kind"] == "rpt_adjust",
          f"dòng điều chỉnh 03/TNDN: {list(adj)}")
    check(cit_line(2026, "B4") == 80 * M and cit_line(2026, "B6") == 20 * M, "tờ khai 03/TNDN: B4 80tr, B6 20tr")
    msg = call("DELETE", f"/tax/cit-adjustments/{adj['rpt:2026:interest']['id']}", expect=409)
    check("bỏ chốt" in msg, f"không xoá tay dòng do kê khai lập: {msg}")
    call("PUT", f"/tax/cit-adjustments/{adj['rpt:2026:arm']['id']}", {"year": 2026, "quarter": 4, "kind": "rpt_adjust", "description": "x", "amount": 1,
                                                                     "account": None, "source": None}, expect=409)
    call("POST", "/tax/cit-adjustments", {"year": 2026, "quarter": 4, "kind": "add_other", "description": "x", "amount": 1, "account": None, "source": "rpt:2026:x"},
         expect=400)
    decl(2026, sector="distribution", expect=409)
    call("PUT", f"/rpt/overrides/{line_id}", {"category": "2.5", "exclude": False, "reason": "Doi lai phan loai sau khi chot"}, expect=409)
    msg = call("DELETE", f"/rpt/parties/{ME}", expect=409)
    check("đã chốt" in msg, f"không xoá bên liên kết có trong kê khai đã chốt: {msg}")
    z = party("Z", "Ben lien ket khong giao dich", "Việt Nam", ["b"], [], tax="0109999999")
    call("DELETE", f"/rpt/parties/{z}")
    msg = call("PUT", "/rpt/interest-opening", {"lines": [{"origin_year": 2026, "amount": 1 * M, "note": None}]}, expect=400)
    check("đã chốt" in msg, f"không khai đầu kỳ năm đã chốt: {msg}")

    d7 = get(2027)
    i7 = d7["interest"]
    check(i7["cap"] == 30 * M and i7["room"] == 20 * M and i7["used_total"] == 20 * M
          and [(c["origin"], c["used_now"]) for c in i7["carry"]] == [(2024, 10 * M), (2026, 10 * M)], f"2027: trừ thêm 20tr, năm cũ trước: {i7}")
    check(prow(d7, "15.1")["c6"] == 80 * M and prow(d7, "15.3")["c6"] == 10 * M, "2027 Mục IV 15.1 (2026) 80tr, 15.3 (2024) 10tr")
    r = call("POST", "/rpt/declaration/2027/confirm")
    check(r["b11"] == 20 * M and cit_line(2027, "B11") >= 20 * M, f"chốt 2027: B11 20tr: {r}")
    check(sql(f"select string_agg(origin_year||':'||amount::bigint, ',' order by origin_year) from rpt_interest_usage where company_id = {cid}")
          == f"2024:{10 * M},2026:{10 * M}", "ghi phần lãi vay năm trước đã trừ theo năm phát sinh")
    msg = call("POST", "/rpt/declaration/2026/unconfirm", {"reason": "Sua lai so lieu ho so xac dinh gia"}, expect=409)
    check("2027 đã chốt" in msg, f"không bỏ chốt năm trước khi năm sau đã chốt: {msg}")
    call("POST", "/rpt/declaration/2027/unconfirm", {"reason": "ngan"}, expect=400)
    call("POST", "/rpt/declaration/2027/unconfirm", {"reason": "Thu bo chot nam 2027 de kiem tra"})
    check(sql(f"select count(*) from rpt_interest_usage where company_id = {cid}") == "0"
          and sql(f"select count(*) from cit_adjustments where company_id = {cid} and source like 'rpt:2027:%'") == "0", "bỏ chốt 2027 xoá điều chỉnh + số đã trừ")

    # ---------------- Bút toán chênh lệch quyết toán chặn bỏ chốt ----------------
    s = call("POST", "/tax/cit-annual/settle", {"year": 2026})
    msg = call("POST", "/rpt/declaration/2026/unconfirm", {"reason": "Sua lai so lieu ho so xac dinh gia"}, expect=409)
    check("chênh lệch quyết toán" in msg, f"đã lập bút toán chênh lệch quyết toán → không bỏ chốt: {msg}")
    drop_voucher(s["voucher_id"])
    call("POST", "/rpt/declaration/2026/unconfirm", {"reason": "Sua lai so lieu ho so xac dinh gia"})
    check(sql(f"select count(*) from cit_adjustments where company_id = {cid} and source like 'rpt:%'") == "0", "bỏ chốt 2026 xoá dòng điều chỉnh")
    check(sql(f"select count(*) from audit_log where company_id = {cid} and entity = 'rpt-declaration' and action = 'unconfirm'") == "2", "nhật ký bỏ chốt")
    call("POST", "/rpt/declaration/2026/confirm")

    # ---------------- Số liệu đổi sau chốt ----------------
    extra = pk("2026-12-20", "131", "5111", 5 * M, "Ban them cho cong ty con", P["CON2"])
    check(any("Tổng giá trị giao dịch liên kết" in x for x in get(2026)["drift"]), "báo số liệu đổi sau khi chốt (đối tượng thứ hai của bên liên kết)")
    drop_voucher(extra)
    check(get(2026)["drift"] == [], "xoá chứng từ thêm → hết chênh lệch")

    # ---------------- Kết xuất ----------------
    x = raw("/rpt/declaration/2026/export?format=xlsx")
    wb = zipfile.ZipFile(io.BytesIO(x)).read("xl/workbook.xml").decode()
    check("PL I GDLK" in wb, "Excel Phụ lục I")
    check(raw("/rpt/declaration/2026/export?format=pdf")[:4] == b"%PDF", "PDF Phụ lục I")
    full = zipfile.ZipFile(io.BytesIO(raw("/tax/cit-annual/export?year=2026&format=xlsx"))).read("xl/workbook.xml").decode()
    check("03-TNDN" in full and "PL I GDLK" in full, "bộ hồ sơ quyết toán TNDN kèm Phụ lục I")
    check(call("GET", "/rpt/declaration?year=2026", h=hro)["declaration"]["status"] == "confirmed", "người chỉ xem đọc được kê khai")
    call("POST", "/rpt/declaration/2026/unconfirm", {"reason": "Nguoi chi xem thu bo chot"}, expect=403, h=hro)
    call("GET", "/rpt/declaration?year=2025", expect=400)

    st.update(line_id=line_id); save()
    print("TẤT CẢ OK")

elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from rpt_parties where company_id = {cid}; delete from rpt_declarations where company_id = {cid}; "
                  f"delete from cit_adjustments where company_id = {cid}; delete from vouchers where company_id = {cid}; "
                  f"delete from loan_contracts where company_id = {cid}; delete from partners where company_id = {cid}; "
                  f"delete from audit_log where company_id = {cid}; delete from company_settings where company_id = {cid}; delete from companies where id = {cid}"))
    for uid in st.get("users", []):
        print(sql(f"delete from audit_log where user_id = {uid} or (entity = 'user' and entity_id = '{uid}'); delete from user_companies where user_id = {uid}; "
                  f"delete from users where id = {uid}"))
    for rid in st.get("roles", []):
        print(sql(f"delete from audit_log where entity = 'role' and entity_id = '{rid}'; delete from roles where id = {rid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"), sql("select count(*) from users"))
    if (not cid or sql(f"select count(*) from companies where id = {cid}") == "0") and os.path.exists(SP):
        os.remove(SP)

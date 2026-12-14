# Thử live: văn bản pháp luật + soát tham số (205) — danh mục văn bản (kiểm dữ liệu, trùng số hiệu, thay thế, tìm / lọc), tham số có sẵn đọc từ phần mềm,
# gắn văn bản căn cứ, đánh dấu soát + hạn soát tiếp, cảnh báo quá hạn / văn bản bị thay thế / giá trị hết hạn trong phần mềm, mục tự theo dõi, quyền (người thường chỉ xem văn bản).
# Chỉ chạy khi CSDL chưa có văn bản / soát tham số; clean xoá sạch hai bảng. Chạy: python -I tests/live/t247.py run | clean.
import datetime, json, os, subprocess, sys, time, urllib.parse, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

B = "http://localhost:5190/api"
HERE = os.path.dirname(os.path.abspath(__file__))
SP = os.path.join(HERE, "state247.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    return subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q],
                          capture_output=True, text=True, encoding="utf-8").stdout.strip()


def call(method, path, body=None, expect=200, token=None, cid=None, headers=None):
    h = {"User-Agent": "t247-script", "X-Company-Id": str(cid or st.get("cid", 1))}
    h["Authorization"] = "Bearer " + (token or A)
    h.update(headers or {})
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        h["Content-Type"] = "application/json"
    r = urllib.request.Request(B + urllib.parse.quote(path, safe="/?=&:%,*"), method=method, headers=h, data=data)
    try:
        with urllib.request.urlopen(r) as resp:
            code, out = resp.status, resp.read()
    except urllib.error.HTTPError as e:
        code, out = e.code, e.read()
    ok = code == expect
    txt = out.decode("utf-8", "replace")
    print(f"{'OK ' if ok else 'BAD'} {method} {path[:150]} -> {code} {txt[:200] if not ok or code >= 400 else ''}")
    if not ok:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def login(u, p):
    r = urllib.request.Request(B + "/auth/login", method="POST", headers={"Content-Type": "application/json"},
                               data=json.dumps({"username": u, "password": p}).encode())
    with urllib.request.urlopen(r) as resp:
        return json.loads(resp.read())["token"]




step = sys.argv[1]

if step == "run":
    A = login("admin", "Admin@123")
    if sql("select count(*) from legal_documents") != "0" or sql("select count(*) from legal_param_reviews") != "0":
        print("CSDL đã có văn bản / soát tham số — t247 chỉ chạy trên CSDL chưa dùng chức năng này."); sys.exit(1)
    st.update({"cl_from": int(sql("select coalesce(max(id), 0) from change_log")), "audit_from": int(sql("select coalesce(max(id), 0) from audit_log"))}); save()
    # 1. Danh mục văn bản: kiểm dữ liệu, thêm, thay thế, tìm.
    doc = {"doc_no": "T247/2026/TT-BTC", "title": "Thong tu thu nghiem 247", "doc_type": "circular", "issuer": "Bo Tai chinh", "issued_on": "2026-01-10",
           "effective_from": "2026-02-01", "effective_to": None, "status": "active", "replaced_by": None, "url": "https://vanban.example/t247", "summary": "Tom tat thu",
           "areas": ["vat", "khong-co"]}
    for bad, why in ((dict(doc_no=" "), "thiếu số hiệu"), (dict(doc_type="memo"), "loại lạ"), (dict(effective_to="2026-01-01"), "hết hiệu lực trước có hiệu lực"),
                     (dict(effective_from="2026-01-01"), "hiệu lực trước ban hành"), (dict(url="javascript:alert(1)"), "đường dẫn lạ"),
                     (dict(status="replaced"), "bị thay thế không chọn văn bản thay"), (dict(status="gone"), "trạng thái lạ")):
        e = call("POST", "/legal/documents", {**doc, **bad}, expect=400)
        check(bool(e.get("message")), f"văn bản sai ({why}) → 400: {e['message'][:60]}")
    d1 = call("POST", "/legal/documents", doc)["id"]
    call("POST", "/legal/documents", {**doc, "doc_no": "t247/2026/tt-btc"}, expect=400)
    d2 = call("POST", "/legal/documents", {**doc, "doc_no": "T247B/2026/TT-BTC", "title": "Thong tu thay the 247", "effective_from": "2026-12-01", "areas": ["vat"]})["id"]
    st["docs"] = [d1, d2]; save()
    lst = call("GET", "/legal/documents?q=thay the")["items"]
    check(len(lst) == 1 and lst[0]["id"] == d2, "tìm văn bản theo trích yếu")
    check(call("GET", f"/legal/documents?area=vat")["items"][0]["areas"] == ["vat"], "lọc theo lĩnh vực; lĩnh vực lạ bị bỏ")
    # 2. Soát tham số: tham số có sẵn đọc từ phần mềm; gắn văn bản; đánh dấu soát; quá hạn; văn bản bị thay thế → cần xem.
    ps = {p["code"]: p for p in call("GET", "/legal/params?today=2026-12-14")["items"]}
    check({"vat.reduction", "einvoice.xml_version", "tax.late_rate"} <= set(ps) and ps["einvoice.xml_version"]["value"] == "2.1.1"
          and "Chưa soát lần nào" in ps["vat.rates"]["issues"], "tham số có sẵn: giá trị từ phần mềm, chưa soát")
    check(any("theo dõi văn bản gia hạn" in i for i in ps["vat.reduction"]["issues"]), "giảm thuế GTGT áp dụng đến 31/12/2026 → nhắc theo dõi")
    after = {p["code"]: p for p in call("GET", "/legal/params?today=2027-01-05")["items"]}
    check(any("cần cập nhật phiên bản" in i for i in after["vat.reduction"]["issues"]), "sau 31/12/2026 → cần cập nhật phiên bản")
    call("PUT", "/legal/params/vat.rates", {"label": None, "area": None, "current_value": None, "legal_document_id": d1, "review_months": 6, "note": "Doi chieu TT"})
    call("PUT", "/legal/params/vat.rates", {"label": None, "area": None, "current_value": None, "legal_document_id": 999999, "review_months": 6, "note": None}, expect=400)
    call("PUT", "/legal/params/vat.rates", {"label": None, "area": None, "current_value": None, "legal_document_id": d1, "review_months": 61, "note": None}, expect=400)
    call("PUT", "/legal/params/khong.co", {"label": "x", "area": None, "current_value": None, "legal_document_id": None, "review_months": 12, "note": None}, expect=404)
    r = call("POST", "/legal/params/vat.rates/review", {"note": None, "reviewed_on": "2026-06-01"})
    check(r["next_review_on"][:10] == "2026-12-01", "soát 01/6/2026, chu kỳ 6 tháng → hạn 01/12/2026")
    call("POST", "/legal/params/vat.rates/review", {"note": None, "reviewed_on": "2099-01-01"}, expect=400)
    p = {x["code"]: x for x in call("GET", "/legal/params?today=2026-12-14")["items"]}["vat.rates"]
    check(p["document"]["doc_no"] == "T247/2026/TT-BTC" and p["note"] == "Doi chieu TT" and p["reviewed_by"] and any("Quá hạn soát" in i for i in p["issues"]),
          f"gắn văn bản, quá hạn soát: {p['issues']}")
    call("PUT", f"/legal/documents/{d1}", {**doc, "status": "replaced", "replaced_by": d2, "effective_to": "2026-11-30", "areas": ["vat"]})
    call("POST", "/legal/params/vat.rates/review", {"note": "Da soat lai", "reviewed_on": None})
    p = {x["code"]: x for x in call("GET", "/legal/params")["items"]}["vat.rates"]
    check(p["issues"] == ["Văn bản căn cứ đã bị thay thế"] and p["document"]["replaced_by_no"] == "T247B/2026/TT-BTC" and p["note"] == "Da soat lai",
          "văn bản căn cứ bị thay thế → cần xem dù đã soát")
    e = call("DELETE", f"/legal/documents/{d1}", expect=400)
    check("căn cứ" in e["message"], "không xoá văn bản đang làm căn cứ")
    # Mục tự thêm.
    call("PUT", "/legal/params/user.Bad Code", {"label": "x", "area": "tax", "current_value": None, "legal_document_id": None, "review_months": 12, "note": None}, expect=400)
    call("PUT", "/legal/params/user.luong_toi_thieu", {"label": None, "area": "tax", "current_value": None, "legal_document_id": None, "review_months": 12, "note": None}, expect=400)
    call("PUT", "/legal/params/user.luong_toi_thieu", {"label": "Muc luong toi thieu vung", "area": "other", "current_value": "theo HRM", "legal_document_id": d2,
                                                        "review_months": 12, "note": None})
    u = {x["code"]: x for x in call("GET", "/legal/params")["items"]}["user.luong_toi_thieu"]
    check(not u["built_in"] and u["value"] == "theo HRM" and u["document"]["id"] == d2, "mục tự theo dõi")
    # 3. Quyền: người không quản trị xem văn bản, không sửa / không soát tham số.
    rid = call("POST", "/roles", {"code": "T247", "name": "Xem 247", "permissions": ["report.view"]})["id"]
    uid = call("POST", "/users", {"must_change_password": False, "username": "t247a", "full_name": "T247A", "email": None, "password": "T247@pass1",
                                  "role_id": rid, "is_admin": False, "is_active": True, "company_ids": [1]})["id"]
    st.update({"roles": [rid], "users": [uid]}); save()
    U = login("t247a", "T247@pass1")
    check(len(call("GET", "/legal/documents", token=U)["items"]) == 2, "người dùng thường xem danh mục văn bản")
    call("POST", "/legal/documents", {**doc, "doc_no": "X"}, token=U, expect=403)
    call("GET", "/legal/params", token=U, expect=403)
    call("POST", "/legal/params/vat.rates/review", {"note": None, "reviewed_on": None}, token=U, expect=403)
    # 4. Nhật ký thay đổi; xoá.
    check(int(sql(f"select count(*) from change_log where id > {st['cl_from']} and table_name in ('legal_documents', 'legal_param_reviews')")) >= 5, "ghi nhật ký thay đổi")
    call("DELETE", "/legal/params/user.luong_toi_thieu")
    call("DELETE", "/legal/params/vat.rates")
    call("DELETE", f"/legal/documents/{d1}")
    call("DELETE", f"/legal/documents/{d2}")
    check(sql("select count(*) from legal_documents") == "0" and sql("select count(*) from legal_param_reviews") == "0", "xoá văn bản, thông tin soát")
    print("DONE")

elif step == "clean":
    sql("delete from legal_param_reviews; delete from legal_documents")
    for u in st.get("users", []):
        sql(f"delete from login_sessions where user_id = {u}; delete from login_failures where user_id = {u}; delete from user_companies where user_id = {u}; delete from users where id = {u}")
    for r in st.get("roles", []):
        sql(f"delete from roles where id = {r}")
    if "audit_from" in st:
        sql(f"delete from audit_log where id > {st['audit_from']} and entity in ('role', 'user')")
    if "cl_from" in st:
        sql(f"delete from change_log where id > {st['cl_from']} and table_name in ('roles', 'users', 'user_companies', 'legal_documents', 'legal_param_reviews')")
    if os.path.exists(SP):
        os.remove(SP)
    print(sql("select count(*) from users"), sql("select count(*) from roles"), sql("select count(*) from legal_documents"),
          sql("select count(*) from change_log where table_name like 'legal%'"))

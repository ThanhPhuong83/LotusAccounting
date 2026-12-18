import datetime, io, json, os, subprocess, sys, urllib.parse, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (296 — tổ trưởng duyệt sản lượng tại trạm): đánh dấu tổ trưởng (phải có tổ), nhập Excel cột Tổ trưởng, nút ở trạm, mở sổ duyệt bằng mã + PIN
# (không phải tổ trưởng, sai PIN, khoá 5 phút), phạm vi cùng tổ / 7 ngày / tháng chưa chốt, không tự duyệt, xác nhận / bỏ xác nhận / sửa có lý do,
# văn phòng thấy người xác nhận (tổ trưởng, trạm), lịch sử, văn phòng xác nhận lại thì xoá dấu tổ trưởng, không xoá được tổ trưởng đã duyệt.
# Chạy: python tests/live/t351.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-361-shot.js). Đơn vị T351. Cần openpyxl.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state351.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, h=None, raw=None, ctype=None):
    data, headers = None, dict(h or H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    if raw is not None:
        data, headers["Content-Type"] = raw, ctype
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8", "replace")
    good = code in expect if isinstance(expect, tuple) else code == expect
    print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300] if not good or code >= 400 else ''}")
    if not good:
        save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); sys.exit(1)


def xlsx(rows):
    import openpyxl
    wb = openpyxl.Workbook(); ws = wb.active
    for r in rows: ws.append(r)
    b = io.BytesIO(); wb.save(b); return b.getvalue()


def multipart(name, content):
    bd = "----t351" + uuid.uuid4().hex
    body = (f"--{bd}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + content + f"\r\n--{bd}--\r\n".encode()
    return body, f"multipart/form-data; boundary={bd}"


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
N = lambda x: float(x or 0)
TODAY = datetime.date.today()
D = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
NOW = datetime.datetime.now(datetime.timezone.utc)
# Lượt làm trong một ngày giờ Việt Nam: từ 08:00 hôm qua (trạm nhận thao tác cũ tới 3 ngày), để không vắt qua nửa đêm.
VN = datetime.timezone(datetime.timedelta(hours=7))
YD = datetime.datetime.now(VN).date() - datetime.timedelta(days=1)
T0 = datetime.datetime(YD.year, YD.month, YD.day, 8, 0, tzinfo=VN)
AT = lambda h: (T0 + datetime.timedelta(hours=h)).isoformat()
U = lambda: str(uuid.uuid4())
MONTH1 = YD.replace(day=1).isoformat()
WD = YD.isoformat()
OUT = lambda: call("GET", f"/shopfloor/output?from={D(-3)}&to={D(0)}")["rows"]

if step == "run":
    cid = call("POST", "/companies", {"code": "T351", "name": "Đơn vị thử tổ trưởng duyệt tại trạm", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    ghe = call("POST", "/items", {"code": "GHE", "name": "Ghế", "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    cat = call("POST", "/work-centers", {"code": "CAT", "name": "Tổ cắt", "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0,
                                         "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    call("PUT", f"/routings/{ghe}", {"operations": [{"seq": 10, "name": "Cắt", "work_center_id": cat, "setup_hours": 0, "run_hours": 0.01, "crew": 1, "machines": 1, "move_days": 0, "note": None,
                                                      "alternatives": [], "pay_code": "CAT-01", "tool_ids": []}]})
    mo = call("POST", "/production-orders", {"code": None, "order_date": D(-1), "due_date": D(10), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None, "lines": [{"item_id": ghe, "quantity": 200, "note": None}]})["id"]
    op10 = call("GET", f"/production-orders/{mo}")["operations"][0]["id"]
    call("PUT", "/shopfloor/settings", {"enabled": True})

    # ---- Công nhân, tổ trưởng
    W = lambda code, name, team, pin, leader=False, e=200: call("POST", "/shopfloor/workers", {"code": code, "name": name, "team": team, "pin": pin, "is_active": True, "badge_no": None, "is_leader": leader}, expect=e)
    W("TT0", "Tổ trưởng không tổ", None, "1111", True, e=400)
    tt1 = W("TT1", "Trưởng Một", "Tổ A", "1111", True)["id"]; a1 = W("A1", "Công nhân A1", "Tổ A", "2222")["id"]
    b1 = W("B1", "Công nhân B1", "Tổ B", "4444")["id"]; tt2 = W("TT2", "Trưởng Hai", "Tổ A", "5555", True)["id"]
    wk = {w["code"]: w for w in call("GET", "/shopfloor/workers")}; check(wk["TT1"]["is_leader"] and not wk["A1"]["is_leader"], "danh sách công nhân có cột Tổ trưởng")
    b, ct = multipart("cn.xlsx", xlsx([["Mã nhân viên", "Họ tên", "Tổ", "PIN", "Tổ trưởng"], ["X9", "Mới không tổ", "", "9999", "x"]]))
    r = call("POST", "/shopfloor/workers/import", raw=b, ctype=ct); check(r["applied"] is False and "Tổ trưởng phải có tổ" in r["rows"][0]["message"], "nhập Excel: tổ trưởng phải có tổ")
    b, ct = multipart("cn.xlsx", xlsx([["Mã nhân viên", "Họ tên", "Tổ", "PIN", "Tổ trưởng"], ["B9", "Trưởng B", "Tổ B", "9999", "x"], ["A1", "Công nhân A1", "", "", ""]]))
    r = call("POST", "/shopfloor/workers/import", raw=b, ctype=ct); wk = {w["code"]: w for w in call("GET", "/shopfloor/workers")}
    check(r["applied"] and wk["B9"]["is_leader"] and not wk["A1"]["is_leader"] and wk["A1"]["team"] == "Tổ A", "nhập Excel: cột Tổ trưởng x; ô trống giữ như cũ")
    b, ct = multipart("cn.xlsx", xlsx([["Mã nhân viên", "Họ tên", "Tổ trưởng"], ["B9", "Trưởng B", "không"]]))
    call("POST", "/shopfloor/workers/import", raw=b, ctype=ct); check(not {w["code"]: w for w in call("GET", "/shopfloor/workers")}["B9"]["is_leader"], "nhập Excel: 'không' bỏ tổ trưởng")

    # ---- Trạm, hai lượt làm
    s = call("POST", "/shopfloor/stations", {"code": "TCAT", "name": "Trạm cắt", "kind": "station", "work_center_id": cat, "asset_id": None})
    tc = {"X-Station-Token": s["token"]}
    bd = call("POST", "/shopfloor/stations", {"code": "TV", "name": "Màn tổng", "kind": "board", "work_center_id": None, "asset_id": None})
    check(call("GET", "/station/me", h=tc)["has_leaders"] is True, "trạm biết đơn vị có tổ trưởng: hiện nút Tổ trưởng duyệt")
    LG = lambda code, pin: call("POST", "/station/login", {"code": code, "pin": pin}, h=tc)
    LG("A1", "2222"); LG("TT1", "1111"); sql(f"update shopfloor_logins set login_at = '{AT(0)}' where worker_id in ({a1}, {tt1}) and logout_at is null")
    k = U(); call("POST", "/station/runs", {"client_id": k, "operation_id": op10, "at": AT(1)}, h=tc)
    call("POST", f"/station/runs/{k}/finish", {"client_id": U(), "at": AT(2), "good": 40, "scrap": 0, "rework": 0, "defects": [], "note": None}, h=tc)
    call("POST", "/station/logout", {"worker_id": a1}, h=tc); call("POST", "/station/logout", {"worker_id": tt1}, h=tc)
    sql(f"update shopfloor_logins set logout_at = '{AT(2.2)}' where worker_id in ({a1}, {tt1})")
    LG("B1", "4444"); sql(f"update shopfloor_logins set login_at = '{AT(2.5)}' where worker_id = {b1} and logout_at is null")
    k = U(); call("POST", "/station/runs", {"client_id": k, "operation_id": op10, "at": AT(3)}, h=tc)
    call("POST", f"/station/runs/{k}/finish", {"client_id": U(), "at": AT(4), "good": 30, "scrap": 0, "rework": 0, "defects": [], "note": None}, h=tc)
    out = {x["worker_code"]: x for x in OUT()}
    la, lt, lb = out["A1"]["id"], out["TT1"]["id"], out["B1"]["id"]
    check((N(out["A1"]["qty"]), N(out["TT1"]["qty"]), N(out["B1"]["qty"])) == (20, 20, 30) and all(x["status"] == "draft" and x["confirmed_name"] is None for x in out.values()), "ba dòng sản lượng chưa xác nhận")

    # ---- Mở sổ duyệt
    LL = lambda code, pin, e=200, hh=tc: call("POST", "/station/leader/lines", {"code": code, "pin": pin}, h=hh, expect=e)
    LL("A1", "2222", 403); LL("TT1", "0000", 401); LL("", "", 400); LL("TT1", "1111", 400, {"X-Station-Token": bd["token"]})
    d = LL("TT1", "1111")
    rows = {x["worker_code"]: x for x in d["rows"]}
    check(d["leader"]["team"] == "Tổ A" and d["days"] == 7 and set(rows) == {"A1", "TT1"} and rows["TT1"]["self"] and not rows["A1"]["self"], "sổ duyệt: chỉ người cùng tổ, dòng của chính tổ trưởng đánh dấu")
    check("sent_hash" not in json.dumps(d), "sổ duyệt không lộ dấu gửi HRM")

    # ---- Xác nhận, bỏ xác nhận
    CF = lambda code, pin, ids, undo=False, e=200: call("POST", "/station/leader/confirm", {"code": code, "pin": pin, "ids": ids, "undo": undo}, h=tc, expect=e)
    CF("TT1", "1111", [], e=400); CF("TT1", "9999", [la], e=401)
    r = CF("TT1", "1111", [la, lt, lb]); check((r["count"], r["skipped"]) == (1, 2), "xác nhận 3 dòng: chỉ 1 dòng (bỏ dòng của mình, dòng tổ khác)")
    o = {x["worker_code"]: x for x in OUT()}
    check(o["A1"]["status"] == "confirmed" and o["A1"]["confirmed_name"] == "Trưởng Một (tổ trưởng, trạm TCAT)" and o["A1"]["confirmed_at"] and o["B1"]["status"] == "draft", "văn phòng thấy người xác nhận: tổ trưởng, trạm")
    check(sql(f"select confirmed_by is null and confirmed_worker_id = {tt1} from production_report_workers where id = {la}") == "t", "lưu tổ trưởng, không lưu người dùng")
    h = call("GET", f"/shopfloor/output/{la}/history"); check([x["kind"] for x in h] == ["confirm"] and h[0]["user_name"] == "Trưởng Một (tổ trưởng, trạm TCAT)", "lịch sử ghi tổ trưởng tại trạm")
    r = CF("TT1", "1111", [la], undo=True); check(r["count"] == 1 and sql(f"select status || coalesce(confirmed_worker_id::text, '-') from production_report_workers where id = {la}") == "draft-", "bỏ xác nhận tại trạm")
    CF("TT1", "1111", [la]); r = CF("TT2", "5555", [lt]); check(r["count"] == 1, "tổ trưởng khác xác nhận dòng của tổ trưởng")

    # ---- Sửa có lý do
    ED = lambda code, pin, lid, q, e=200, reason="Đếm lại cuối ca": call("POST", "/station/leader/edit", {"code": code, "pin": pin, "id": lid, "qty": q, "defect_qty": 0, "hours": 1, "reason": reason}, h=tc, expect=e)
    ED("TT1", "1111", la, 21, 400, ""); ED("TT1", "1111", lt, 21, 403); ED("TT1", "1111", lb, 21, 404)
    call("POST", "/station/leader/edit", {"code": "TT1", "pin": "1111", "id": la, "qty": 1, "defect_qty": 2, "hours": 3, "reason": "Sai số"}, h=tc, expect=400)
    check(ED("TT1", "1111", la, N(o["A1"]["qty"]))["changed"] is False, "sửa không đổi số: không ghi")
    check(ED("TT1", "1111", la, 21)["changed"] is True, "tổ trưởng sửa số A1 thành 21")
    x = [r for r in OUT() if r["id"] == la][0]
    check((N(x["qty"]), x["status"], x["edited"], x["confirmed_name"]) == (21, "draft", True, None), "sửa xong: về chưa xác nhận, đánh dấu đã sửa")
    h = call("GET", f"/shopfloor/output/{la}/history"); check(h[-1]["kind"] == "edit" and h[-1]["reason"] == "Đếm lại cuối ca" and "Trưởng Một" in h[-1]["user_name"] and N(h[-1]["new_qty"]) == 21, "lịch sử sửa: tổ trưởng, lý do, số cũ / mới")

    # ---- Văn phòng xác nhận: bỏ dấu tổ trưởng
    call("POST", "/shopfloor/output/confirm", {"ids": [la]})
    x = [r for r in OUT() if r["id"] == la][0]
    check(x["confirmed_name"] and "tổ trưởng" not in x["confirmed_name"] and sql(f"select confirmed_worker_id is null and confirmed_station_id is null from production_report_workers where id = {la}") == "t", "văn phòng xác nhận: người xác nhận là người dùng")
    call("POST", "/shopfloor/output/confirm", {"ids": [la], "undo": True})

    # ---- Phạm vi: 7 ngày, tháng đã chốt
    sql(f"update production_report_workers set work_date = '{D(-7)}' where id = {la}")
    check(la not in [x["id"] for x in LL("TT1", "1111")["rows"]] and CF("TT1", "1111", [la])["count"] == 0, "dòng cũ hơn 7 ngày: ngoài sổ duyệt")
    sql(f"update production_report_workers set work_date = '{WD}' where id = {la}")
    sql(f"insert into shopfloor_output_closes(company_id, month) values ({cid}, '{MONTH1}')")
    check(LL("TT1", "1111")["rows"] == [] and CF("TT1", "1111", [la])["count"] == 0, "tháng đã chốt: không duyệt ở trạm")
    ED("TT1", "1111", la, 22, 404)
    sql(f"delete from shopfloor_output_closes where company_id = {cid}")

    # ---- Không xoá tổ trưởng đã duyệt; bỏ tổ trưởng
    call("DELETE", f"/shopfloor/workers/{tt2}", expect=409)
    if len(sys.argv) > 2 and sys.argv[2] == "ui": save(); print(f"UI cid={cid}|{s['token']}", flush=True); input(); sys.exit(0)
    call("PUT", f"/shopfloor/workers/{tt2}", {"code": "TT2", "name": "Trưởng Hai", "team": "Tổ A", "pin": None, "is_active": True, "badge_no": None, "is_leader": False})
    LL("TT2", "5555", 403)
    # ---- Sai PIN 5 lần: khoá
    for _ in range(4): LL("TT1", "0000", 401)
    LL("TT1", "0000", 401); LL("TT1", "1111", 429)
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from shopfloor_output_closes where company_id = {cid}; delete from shopfloor_andon where company_id = {cid}; delete from shopfloor_downtimes where company_id = {cid}; "
                  f"delete from production_report_workers w using production_operation_reports r, production_orders o where r.id = w.report_id and o.id = r.order_id and o.company_id = {cid}; "
                  f"delete from shopfloor_runs where company_id = {cid}; delete from shopfloor_stations where company_id = {cid}; delete from shopfloor_workers where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "work_centers", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T351'") == "0" and os.path.exists(SP):
        os.remove(SP)

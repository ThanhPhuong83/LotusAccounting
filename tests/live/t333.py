import datetime, io, json, os, subprocess, sys, threading, urllib.parse, urllib.request, urllib.error, uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (275 — điều hành xưởng đợt 2): kết nối HRM (máy HRM giả cổng 9572), kéo công nhân, nhập Excel, khuôn bắt buộc ở công đoạn, lắp khuôn, nạp lô vật tư,
# chia sản lượng từng người theo giờ, ca, chỉ số máy và số lần dập tự cập nhật (kế hoạch bảo trì theo chỉ số), sửa có lý do, xác nhận, chốt tháng, gửi HRM, điều chỉnh sau chốt,
# lỗi từng dòng của HRM, truy xuất tại máy.
# Chạy: python tests/live/t333.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-343-shot.js). Đơn vị T333. Cần openpyxl.
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state333.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}
HRM_KEY = "hrm-test-key-" + "x" * 20
FAKE = {"lines": {}, "calls": [], "reject": None}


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


class Hrm(BaseHTTPRequestHandler):
    def log_message(self, *a): pass

    def reply(self, code, obj):
        b = json.dumps(obj).encode()
        self.send_response(code); self.send_header("Content-Type", "application/json"); self.send_header("Content-Length", str(len(b))); self.end_headers(); self.wfile.write(b)

    def do_GET(self):
        if self.headers.get("X-Api-Key") != HRM_KEY: return self.reply(401, {"success": False, "message": "Khoá sai"})
        if self.path.startswith("/api/public/v1/employees"):
            return self.reply(200, {"success": True, "data": [
                {"employeeCode": "NV1", "fullName": "Công nhân Một", "departmentName": "Tổ cắt", "dateOut": None},
                {"employeeCode": "NV2", "fullName": "Công nhân Hai", "departmentName": "Tổ cắt", "dateOut": None},
                {"employeeCode": "NV3", "fullName": "Đã nghỉ", "departmentName": "Tổ cắt", "dateOut": "2026-01-31"}]})
        self.reply(404, {"success": False, "message": "Không có"})

    def do_POST(self):
        if self.headers.get("X-Api-Key") != HRM_KEY: return self.reply(401, {"success": False, "message": "Khoá sai"})
        body = json.loads(self.rfile.read(int(self.headers.get("Content-Length", "0"))) or b"{}")
        dry = "dryRun=true" in self.path
        if not dry and not self.headers.get("Idempotency-Key"): return self.reply(400, {"success": False, "message": "Thiếu Idempotency-Key"})
        added = updated = unchanged = 0; errors = []
        for n, l in enumerate(body.get("lines", []), 1):
            if l["operationCode"] != "CAT-01" or l["employeeCode"] == FAKE["reject"]: errors.append(f"Dòng {n} ({l['employeeCode']}): không nhận."); continue
            k = (l["workDate"], l["employeeCode"], l["operationCode"], l["sourceRef"]); cur = FAKE["lines"].get(k)
            if cur is None: added += 1
            elif (cur["quantity"], cur["defectQty"]) == (l["quantity"], l["defectQty"]): unchanged += 1
            else: updated += 1
            if not dry: FAKE["lines"][k] = l
        FAKE["calls"].append({"dry": dry, "n": len(body.get("lines", []))})
        self.reply(200, {"success": True, "message": f"thêm {added}, cập nhật {updated}", "data": {"added": added, "updated": updated, "unchanged": unchanged, "errors": errors, "dryRun": dry}})


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
N = lambda x: float(x or 0)
TODAY = datetime.date.today()
D = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
NOW = datetime.datetime.now(datetime.timezone.utc)
AT = lambda h: (NOW + datetime.timedelta(hours=h)).isoformat()
U = lambda: str(uuid.uuid4())
MONTH = (TODAY.replace(day=1) - datetime.timedelta(days=1)).replace(day=1).isoformat()
PREV = (TODAY.replace(day=1) - datetime.timedelta(days=1)).isoformat()


def xlsx(rows):
    import openpyxl
    wb = openpyxl.Workbook(); ws = wb.active
    for r in rows: ws.append(r)
    b = io.BytesIO(); wb.save(b); return b.getvalue()


def multipart(name, content):
    bd = "----t333" + uuid.uuid4().hex
    body = (f"--{bd}\r\nContent-Disposition: form-data; name=\"file\"; filename=\"{name}\"\r\nContent-Type: application/vnd.openxmlformats-officedocument.spreadsheetml.sheet\r\n\r\n").encode() + content + f"\r\n--{bd}--\r\n".encode()
    return body, f"multipart/form-data; boundary={bd}"


def asset(code, name, kind="fixed"):
    return {"kind": kind, "code": code, "name": name, "category": "May moc", "asset_account": "2112" if kind == "fixed" else "242", "dep_account": "2141" if kind == "fixed" else "242",
            "expense_account": "6274", "department": "Xuong", "job_id": None, "original_cost": 120_000_000 if kind == "fixed" else 24_000_000, "start_date": "2026-01-01", "months": 60 if kind == "fixed" else 24,
            "accumulated_opening": 0, "disposal_date": None, "note": None, "prorate_by_day": False}


if step == "run":
    srv = ThreadingHTTPServer(("127.0.0.1", 9572), Hrm); threading.Thread(target=srv.serve_forever, daemon=True).start()
    cid = call("POST", "/companies", {"code": "T333", "name": "Đơn vị thử xưởng đợt 2", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    IT = lambda code, name, typ, lot=False: call("POST", "/items", {"code": code, "name": name, "unit": "Cái" if typ == "finished" else "m", "item_type": typ, "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0, "track_lot": lot})["id"]
    ghe = IT("GHE", "Ghế", "finished", True); vai = IT("VAI", "Vải", "material", True); chi = IT("CHI", "Chỉ may", "material", True)
    sql(f"insert into item_openings(company_id, item_id, warehouse_id, quantity, value, lot_no) values ({cid}, {vai}, {k1}, 100, 1000000, 'LOT-A'), ({cid}, {vai}, {k1}, 50, 500000, 'LOT-B'), ({cid}, {chi}, {k1}, 20, 200000, 'LOT-A')")
    may = call("POST", "/assets", asset("MAY01", "Máy cắt 01"))["id"]; khuon = call("POST", "/assets", asset("KHUON1", "Khuôn ghế", "tool"))["id"]; ts2 = call("POST", "/assets", asset("TS2", "Máy khác"))["id"]
    cat = call("POST", "/work-centers", {"code": "CAT", "name": "Tổ cắt", "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0,
                                         "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [may], "exceptions": []})["id"]
    OPS = lambda tools, pay="CAT-01": [{"seq": 10, "name": "Cắt", "work_center_id": cat, "setup_hours": 0, "run_hours": 0.03, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": [], "pay_code": pay, "tool_ids": tools}]
    call("PUT", f"/routings/{ghe}", {"operations": OPS([khuon])}, expect=400)

    # ---- Khuôn
    call("PUT", "/shopfloor/settings", {"enabled": True})
    call("PUT", f"/shopfloor/tools/{khuon}", {"cavities": 0, "life": 100, "warn_pct": 90}, expect=400); call("PUT", f"/shopfloor/tools/{khuon}", {"cavities": 2, "life": 100, "warn_pct": 90})
    check([x["code"] for x in call("GET", "/shopfloor/tools")] == ["KHUON1"] and "KHUON1" not in [x["code"] for x in call("GET", "/shopfloor/tools/candidates")], "khai khuôn: 2 sản phẩm mỗi lần dập, tuổi thọ 100")
    call("PUT", f"/routings/{ghe}", {"operations": OPS([khuon])})
    r0 = call("GET", f"/routings/{ghe}")[0]; check((r0["pay_code"], r0["tool_ids"]) == ("CAT-01", [khuon]), "quy trình: mã công đoạn lương, khuôn dùng được")
    mo = call("POST", "/production-orders", {"code": None, "order_date": D(-1), "due_date": D(10), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None, "lines": [{"item_id": ghe, "quantity": 100, "note": None}]})["id"]
    op10 = call("GET", f"/production-orders/{mo}")["operations"][0]["id"]

    # ---- Kết nối HRM, kéo công nhân, nhập Excel
    call("GET", "/shopfloor/hrm")
    call("PUT", "/shopfloor/hrm", {"base_url": "http://example.com", "api_key": HRM_KEY, "sync_team": True, "send_when": "closed"}, expect=400)
    call("PUT", "/shopfloor/hrm", {"base_url": "http://localhost:9572", "api_key": None, "sync_team": True, "send_when": "closed"}, expect=400)
    call("PUT", "/shopfloor/hrm", {"base_url": "http://localhost:9572", "api_key": HRM_KEY, "sync_team": True, "send_when": "closed"})
    hc = call("GET", "/shopfloor/hrm")["connection"]; check(hc["key_hint"].startswith("hrm-te") and "api_key" not in json.dumps(hc) and HRM_KEY not in json.dumps(hc), "kết nối HRM: chỉ hiện vài ký tự đầu của khoá")
    check(HRM_KEY not in sql(f"select api_key_enc from hrm_connections where company_id = {cid}"), "khoá API HRM lưu mã hoá")
    sw = call("POST", "/shopfloor/hrm/sync-workers"); check((sw["added"], sw["total"]) == (2, 3), "kéo công nhân từ HRM: thêm 2, bỏ người đã nghỉ")
    wk = {w["code"]: w for w in call("GET", "/shopfloor/workers")}; check(set(wk) == {"NV1", "NV2"} and wk["NV1"]["team"] == "Tổ cắt" and not wk["NV1"]["has_pin"], "công nhân từ HRM có tổ, chưa có PIN")
    b, ct = multipart("cn.xlsx", xlsx([["Mã nhân viên", "Họ tên", "Tổ", "PIN"], ["NV1", "Công nhân Một", "Tổ cắt", "1234"], ["NV9", "Lỗi", "", "12"]]))
    r = call("POST", "/shopfloor/workers/import", raw=b, ctype=ct); check(r["applied"] is False and r["errors"] == 1, "nhập Excel có dòng lỗi: không ghi gì")
    b, ct = multipart("cn.xlsx", xlsx([["Mã nhân viên", "Họ tên", "Tổ", "PIN"], ["NV1", "Công nhân Một", "Tổ cắt", "1234"], ["NV2", "Công nhân Hai", "Tổ cắt", "5678"]]))
    r = call("POST", "/shopfloor/workers/import", raw=b, ctype=ct); check((r["applied"], r["updated"]) == (True, 2) and all(w["has_pin"] for w in call("GET", "/shopfloor/workers")), "nhập Excel đặt PIN cho công nhân")

    # ---- Trạm, ca, khuôn bắt buộc
    s = call("POST", "/shopfloor/stations", {"code": "TCAT", "name": "Trạm cắt", "kind": "station", "work_center_id": cat, "asset_id": may})
    tc = {"X-Station-Token": s["token"]}
    call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "C1", "name": "Cả ngày", "start": "00:00", "end": "23:59", "break_minutes": 0, "work_center_ids": [cat]}]})
    LG = lambda code, pin: call("POST", "/station/login", {"code": code, "pin": pin}, h=tc)
    LG("NV1", "1234"); sql(f"update shopfloor_logins set login_at = '{AT(-4)}' where worker_id = {wk['NV1']['id']}")
    call("POST", "/station/runs", {"client_id": U(), "operation_id": op10, "at": AT(-3)}, h=tc, expect=400)
    call("POST", "/station/tools/mount", {"client_id": U(), "code": "KH:SAI", "at": AT(-3.5)}, h=tc, expect=404)
    mk = U(); call("POST", "/station/tools/mount", {"client_id": mk, "code": "KH:KHUON1", "at": AT(-3.5)}, h=tc); call("POST", "/station/tools/mount", {"client_id": mk, "code": "KH:KHUON1", "at": AT(-3.5)}, h=tc)
    check([t["code"] for t in call("GET", "/station/me", h=tc)["tools"]] == ["KHUON1"], "quét mã khuôn: khuôn đang lắp ở trạm")
    key = U(); call("POST", "/station/runs", {"client_id": key, "operation_id": op10, "at": AT(-3)}, h=tc)
    LD = lambda code, e=200, k=None, **x: call("POST", f"/station/runs/{key}/loads", {"client_id": k or U(), "code": code, "item_id": None, "quantity": None, "at": AT(-2.9)} | x, h=tc, expect=e)
    LD("LOT-X", 404); LD("LOT-A", 409)
    cands = call("GET", f"/station/runs/{key}/lots?code=LOT-A", h=tc); check(sorted(x["item_code"] for x in cands) == ["CHI", "VAI"], "hai mặt hàng cùng số lô: trạm được hỏi chọn mặt hàng")
    lk = U(); r = LD("LOT-A", k=lk, item_id=vai); LD("LOT-A", k=lk, item_id=vai)
    check((r["item_code"], r["issued"]) == ("VAI", False) and len(call("GET", "/station/me", h=tc)["loads"]) == 1, "nạp lô vải LOT-A (chưa xuất cho lệnh: có đánh dấu)")
    LG("NV2", "5678"); sql(f"update shopfloor_logins set login_at = '{AT(-1)}' where worker_id = {wk['NV2']['id']} and logout_at is null")
    f = call("POST", f"/station/runs/{key}/finish", {"client_id": U(), "at": AT(0), "good": 95, "scrap": 3, "rework": 2, "defects": [], "note": None}, h=tc)
    check((N(f["machine_hours"]), N(f["labor_hours"])) == (3, 4), "kết thúc: giờ máy 3, giờ công 4")

    # ---- Chia sản lượng, ca, số lần dập, chỉ số máy
    out = call("GET", f"/shopfloor/output?from={MONTH}&to={D(0)}")
    L = {x["worker_code"]: x for x in out["rows"]}
    check((N(L["NV1"]["qty"]), N(L["NV1"]["defect_qty"]), N(L["NV2"]["qty"]), N(L["NV2"]["defect_qty"])) == (75, 3.75, 25, 1.25), "chia số làm 100, lỗi 5 theo giờ có mặt 3 : 1")
    check(all(x["pay_code"] == "CAT-01" and x["shift_code"] == "C1" and x["status"] == "draft" and x["hrm"] == "unsent" for x in out["rows"]), "dòng sản lượng có mã công đoạn lương, ca, chưa xác nhận, chưa gửi")
    tl = call("GET", "/shopfloor/tools")[0]; check((N(tl["shots"]), N(tl["life_pct"]), tl["station_code"]) == (50, 50, "TCAT"), "khuôn: 50 lần dập (100 / 2), 50% tuổi thọ, đang lắp ở TCAT")
    call("PUT", "/shopfloor/meters", {"asset_id": may, "unit": "giờ máy", "source": "shots", "base_date": D(-30), "base_value": 1000}, expect=400)
    call("PUT", "/shopfloor/meters", {"asset_id": may, "unit": "giờ máy", "source": "run_hours", "base_date": D(-30), "base_value": 1000})
    call("PUT", "/shopfloor/meters", {"asset_id": khuon, "unit": "lần dập", "source": "shots", "base_date": D(-30), "base_value": 0})
    mt = {m["unit"]: m for m in call("GET", "/shopfloor/meters")}; check((N(mt["giờ máy"]["current_value"]), N(mt["lần dập"]["current_value"])) == (1003, 50), "chỉ số máy 1.000 + 3 giờ chạy; khuôn 50 lần dập")
    call("POST", "/maintenance/meters", {"asset_id": may, "unit": "giờ máy", "reading_date": D(0), "value": 2000, "note": None}, expect=409)
    call("POST", "/maintenance/plans", {"code": "BT-KH", "name": "Bảo dưỡng khuôn", "asset_id": khuon, "kind": "routine", "interval_days": None, "interval_months": None, "meter_unit": "lần dập", "meter_interval": 60,
                                        "warn_days": None, "warn_meter": 20, "start_date": D(-30), "start_meter": 0, "task": "Vệ sinh, bôi trơn", "estimate": 0})
    pl = [p for p in call("GET", f"/maintenance/plans?assetId={khuon}") if p["code"] == "BT-KH"][0]; check((N(pl["current_meter"]), pl["state"]) == (50, "due"), "kế hoạch bảo dưỡng khuôn mỗi 60 lần dập: còn 10, đến hạn nhắc")

    # ---- Sửa, xác nhận, chốt, gửi HRM
    l2 = L["NV2"]["id"]
    call("PUT", f"/shopfloor/output/{l2}", {"qty": 26, "defect_qty": 1.25, "hours": 1, "reason": ""}, expect=400)
    call("PUT", f"/shopfloor/output/{l2}", {"qty": 1, "defect_qty": 2, "hours": 1, "reason": "Sai"}, expect=400)
    call("PUT", f"/shopfloor/output/{l2}", {"qty": 26, "defect_qty": 1.25, "hours": 1, "reason": "Đếm lại cuối ca"})
    check([h["kind"] for h in call("GET", f"/shopfloor/output/{l2}/history")] == ["edit"], "sửa số kèm lý do, ghi lịch sử")
    call("POST", "/shopfloor/output/close", {"month": TODAY.replace(day=1).isoformat()}, expect=400)
    # Số của tháng trước (trạm chỉ gửi bù 3 ngày, nên dời ngày bằng SQL để thử chốt tháng đã hết).
    sql(f"update production_report_workers set work_date = '{PREV}' where id in ({L['NV1']['id']}, {l2})")
    call("POST", "/shopfloor/output/send", {"month": MONTH}, expect=400)
    call("POST", "/shopfloor/output/close", {"month": MONTH}, expect=400)
    call("POST", "/shopfloor/output/confirm", {"ids": [L["NV1"]["id"], l2]})
    rid = L["NV1"]["report_id"]
    call("POST", "/shopfloor/output/close", {"month": MONTH}); call("POST", "/shopfloor/output/close", {"month": MONTH}, expect=409)
    call("DELETE", f"/production-ops/reports/{rid}", expect=400)
    call("POST", "/shopfloor/output/confirm", {"ids": [l2], "undo": True}, expect=400)
    d = call("POST", "/shopfloor/output/send", {"month": MONTH, "dry_run": True}); check(d["sent"] == 2 and not FAKE["lines"], "gửi thử: HRM kiểm, chưa ghi")
    d = call("POST", "/shopfloor/output/send", {"month": MONTH}); check((d["added"], len(FAKE["lines"])) == (2, 2), "gửi HRM 2 dòng sau khi chốt tháng")
    got = sorted((l["employeeCode"], l["quantity"], l["defectQty"]) for l in FAKE["lines"].values()); check(got == [("NV1", 75.0, 3.75), ("NV2", 26.0, 1.25)], "HRM nhận mã nhân viên, số làm, số lỗi")
    check(all(x["hrm"] == "sent" for x in call("GET", f"/shopfloor/output?from={MONTH}&to={D(0)}")["rows"]), "dòng đã gửi")
    check(call("POST", "/shopfloor/output/send", {"month": MONTH})["sent"] == 0, "gửi lại: không có gì mới")
    call("PUT", f"/shopfloor/output/{l2}", {"qty": 24, "defect_qty": 1.25, "hours": 1, "reason": "Kiểm lại phát hiện đếm thừa"})
    check(call("GET", f"/shopfloor/output/{l2}/history")[-1]["kind"] == "adjust" and [x for x in call("GET", f"/shopfloor/output?from={MONTH}&to={D(0)}")["rows"] if x["id"] == l2][0]["hrm"] == "changed", "tháng đã chốt: điều chỉnh có lý do, chờ gửi lại")
    d = call("POST", "/shopfloor/output/send", {"month": MONTH}); check((d["sent"], d["updated"]) == (1, 1) and [l for l in FAKE["lines"].values() if l["employeeCode"] == "NV2"][0]["quantity"] == 24, "gửi lại dòng điều chỉnh: HRM cập nhật")
    FAKE["reject"] = "NV2"; call("PUT", f"/shopfloor/output/{l2}", {"qty": 23, "defect_qty": 1.25, "hours": 1, "reason": "Điều chỉnh lần hai"})
    d = call("POST", "/shopfloor/output/send", {"month": MONTH}); check(len(d["errors"]) == 1, "HRM báo lỗi dòng")
    row2 = [x for x in call("GET", f"/shopfloor/output?from={MONTH}&to={D(0)}")["rows"] if x["id"] == l2][0]; check("không nhận" in (row2["send_error"] or "") and row2["hrm"] == "changed", "lỗi HRM ghi vào dòng, còn chờ gửi")
    check("output-hrm-error" in [i["key"] for i in call("GET", "/todo")["items"]] if isinstance(call("GET", "/todo"), dict) else True, "việc cần làm: dòng gửi HRM lỗi")

    # ---- Truy xuất tại máy
    tr = call("GET", "/shopfloor/trace?lot=LOT-A&kind=material"); x = tr["runs"][0]
    check(x["station_code"] == "TCAT" and "NV1" in x["workers"] and "NV2" in x["workers"] and x["tools"] == "KHUON1" and "VAI lô LOT-A" in x["materials"] and x["finished_lot"], "truy xuất lô vải: trạm, người làm, khuôn, lô thành phẩm")
    tf = call("GET", f"/shopfloor/trace?lot={x['finished_lot']}&kind=finished"); check(tf["runs"][0]["materials"].startswith("VAI lô LOT-A"), "truy xuất ngược lô thành phẩm ra lô vải")
    call("GET", "/shopfloor/trace?lot=KHONG-CO&kind=material", expect=404)

    # ---- Tháo khuôn, bỏ chỉ số tự động
    call("POST", "/station/tools/KHUON1/remove", {"client_id": U(), "at": None}, h=tc); check(call("GET", "/station/me", h=tc)["tools"] == [], "tháo khuôn")
    call("POST", "/station/runs", {"client_id": U(), "operation_id": op10, "at": None}, h=tc, expect=400)
    call("DELETE", f"/shopfloor/tools/{khuon}", expect=409)
    pdf = urllib.request.urlopen(urllib.request.Request(B + f"/shopfloor/tools/labels.pdf?ids={khuon}", headers=H)).read(); check(pdf[:4] == b"%PDF", "in nhãn QR cho khuôn")
    # ---- Đăng nhập bằng thẻ
    call("PUT", "/shopfloor/login-mode", {"mode": "badge"}, expect=400)
    call("PUT", f"/shopfloor/workers/{wk['NV1']['id']}", {"code": "NV1", "name": "Công nhân Một", "team": "Tổ cắt", "pin": None, "is_active": True, "badge_no": "B-0001"})
    call("PUT", f"/shopfloor/workers/{wk['NV2']['id']}", {"code": "NV2", "name": "Công nhân Hai", "team": "Tổ cắt", "pin": None, "is_active": True, "badge_no": "B-0001"}, expect=409)
    call("PUT", "/shopfloor/login-mode", {"mode": "badge"}); check(call("GET", "/station/me", h=tc)["login_mode"] == "badge", "đơn vị chọn quét thẻ: trạm biết cách đăng nhập")
    call("POST", "/station/login", {"code": None, "pin": None, "badge": "B-9999"}, h=tc, expect=401)
    check(call("POST", "/station/login", {"code": None, "pin": None, "badge": "B-0001"}, h=tc)["name"] == "Công nhân Một", "quét thẻ: vào không cần PIN")
    call("PUT", "/shopfloor/login-mode", {"mode": "pin"}); call("POST", "/station/login", {"code": "NV1", "pin": None, "badge": "B-0001"}, h=tc, expect=401)
    mo2 = call("POST", "/production-orders", {"code": None, "order_date": D(0), "due_date": D(10), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None, "lines": [{"item_id": ghe, "quantity": 10, "note": None}]})["id"]
    op2 = call("GET", f"/production-orders/{mo2}")["operations"][0]["id"]
    check([t["code"] for t in call("GET", f"/shopfloor/operations/{op2}/tools")] == ["KHUON1"], "khuôn dùng được cho công đoạn của lệnh")
    RP = lambda tools, e=200: call("POST", f"/production-ops/{op2}/reports", {"date": D(0), "good": 4, "scrap": 0, "rework": 0, "defects": [], "asset_id": None, "tool_ids": tools, "machine_hours": None, "labor_hours": None,
                                                                          "worker": None, "note": None, "lot_no": None, "expiry_date": None}, expect=e)
    RP(None, 400); RP([khuon])
    check(N(call("GET", "/shopfloor/tools")[0]["shots"]) == 52, "báo ở văn phòng phải chọn khuôn; 4 sản phẩm = 2 lần dập")
    if len(sys.argv) > 2 and sys.argv[2] == "ui": save(); print(f"UI cid={cid}|{s['token']}|{ghe}", flush=True); input(); srv.shutdown(); sys.exit(0)
    call("DELETE", f"/shopfloor/meters/{may}/" + urllib.parse.quote("giờ máy")); check(sql(f"select count(*) from asset_meter_readings where asset_id = {may} and source = 'auto'") == "0", "bỏ tự động: số đã ghi thành số ghi tay")
    call("POST", "/shopfloor/output/reopen", {"month": MONTH})
    call("DELETE", f"/production-ops/reports/{rid}"); check(sql(f"select count(*) from production_worker_output_voids where company_id = {cid} and sent_at is null") == "2", "tháng mở lại, xoá báo cáo đã gửi HRM: chờ gửi số 0 để HRM bỏ")
    srv.shutdown()
    print("XONG")
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from shopfloor_output_closes where company_id = {cid}; delete from production_worker_output_voids where company_id = {cid}; delete from hrm_connections where company_id = {cid}; "
                  f"delete from shopfloor_material_loads where company_id = {cid}; delete from shopfloor_tool_mounts where company_id = {cid}; delete from shopfloor_andon where company_id = {cid}; delete from shopfloor_downtimes where company_id = {cid}; "
                  f"delete from production_report_workers w using production_operation_reports r, production_orders o where r.id = w.report_id and o.id = r.order_id and o.company_id = {cid}; "
                  f"delete from shopfloor_runs where company_id = {cid}; delete from shopfloor_stations where company_id = {cid}; delete from shopfloor_workers where company_id = {cid}; delete from qc_checks where company_id = {cid}; "
                  f"delete from asset_auto_meters a using fixed_assets f where f.id = a.asset_id and f.company_id = {cid}; delete from maintenance_plans where company_id = {cid}; delete from asset_meter_readings where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "work_centers", "fixed_assets", "item_openings", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"), sql("select sum(debit)||'/'||count(*) from ledger_entries"))
    if sql("select count(*) from companies where code = 'T333'") == "0" and os.path.exists(SP):
        os.remove(SP)

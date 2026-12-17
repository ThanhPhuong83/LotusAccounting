import datetime, json, os, shutil, socket, struct, subprocess, sys, tempfile, threading, time, urllib.request, urllib.error, uuid
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (277 — điều hành xưởng đợt 3, kết nối máy): bộ thu số liệu thật (tools/ScarletSails.MachineGateway) đọc máy giả Modbus TCP (cổng 15020) và máy chủ MQTT giả (cổng 18830),
# gửi ERP theo phút; tự ghi dừng máy khi máy dừng quá ngưỡng, tự đóng khi chạy lại, lượt làm tạm dừng / tiếp tục theo; trạm tự điền số máy đếm; chọn lý do cho lần dừng máy tự ghi;
# bộ đếm MQTT đặt lại về 0; màn hình xưởng thấy trạng thái máy; mã bộ thu, cấu hình sai, mật khẩu MQTT không lưu ở ERP.
# Chạy: python tests/live/t334.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-344-shot.js). Đơn vị T334. Cần dotnet (build bộ thu).
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state334.json")
PSQL = "C:/Program Files/PostgreSQL/17/bin/psql.exe"
st = json.load(open(SP)) if os.path.exists(SP) else {"cid": None}


def save():
    json.dump(st, open(SP, "w"))


def sql(q):
    r = subprocess.run([PSQL, "-h", "localhost", "-p", "55700", "-U", "postgres", "-d", "erp_dev", "-Atc", q], capture_output=True, text=True, encoding="utf-8")
    return (r.stdout + r.stderr).strip()


def call(method, path, body=None, expect=200, h=None):
    data, headers = None, dict(h or H)
    if body is not None:
        data = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    req = urllib.request.Request(B + path, method=method, headers=headers, data=data)
    try:
        with urllib.request.urlopen(req) as r:
            code, txt = r.status, r.read().decode("utf-8")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8")
    good = code in expect if isinstance(expect, tuple) else code == expect
    print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300] if not good or code >= 400 else ''}")
    if not good:
        stop(); save(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        stop(); save(); sys.exit(1)


def wait(fn, msg, timeout=30):
    end = time.time() + timeout
    while time.time() < end:
        v = fn()
        if v: return v
        time.sleep(1)
    check(False, msg + " (quá thời gian chờ)")


# ---------------- máy giả Modbus TCP: thanh ghi 0-1 là bộ đếm 32 bit, coil 0 là tín hiệu chạy
PLC = {"count": 0, "run": 0}


def modbus_server():
    srv = socket.socket(); srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1); srv.bind(("127.0.0.1", 15020)); srv.listen(5)
    def handle(c):
        try:
            while True:
                head = c.recv(7)
                if len(head) < 7: return
                tid, proto, ln, unit = struct.unpack(">HHHB", head)
                body = c.recv(ln - 1); fn, addr, cnt = struct.unpack(">BHH", body[:5])
                if fn == 3:
                    regs = [(PLC["count"] >> 16) & 0xFFFF, PLC["count"] & 0xFFFF][addr:addr + cnt]
                    data = bytes([fn, len(regs) * 2]) + b"".join(struct.pack(">H", r) for r in regs)
                elif fn == 1:
                    data = bytes([fn, 1, PLC["run"] & 1])
                else:
                    data = bytes([fn | 0x80, 1])
                c.sendall(struct.pack(">HHHB", tid, 0, len(data) + 1, unit) + data)
        except OSError: pass
        finally: c.close()
    while True:
        try: c, _ = srv.accept()
        except OSError: return
        threading.Thread(target=handle, args=(c,), daemon=True).start()


# ---------------- máy chủ MQTT 3.1.1 tối giản (QoS 0, giữ tin retain)
class Broker:
    def __init__(self):
        self.subs, self.retained, self.lock = [], {}, threading.Lock()
        self.srv = socket.socket(); self.srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1); self.srv.bind(("127.0.0.1", 18830)); self.srv.listen(5)
        threading.Thread(target=self.accept, daemon=True).start()

    @staticmethod
    def pkt(t, body):
        n, enc = len(body), b""
        while True:
            b, n = n % 128, n // 128
            enc += bytes([b | (0x80 if n else 0)])
            if not n: break
        return bytes([t]) + enc + body

    def publish(self, topic, payload, retain=True):
        t = topic.encode(); msg = self.pkt(0x30, struct.pack(">H", len(t)) + t + payload.encode())
        with self.lock:
            if retain: self.retained[topic] = msg
            for c, topics in self.subs:
                if topic in topics:
                    try: c.sendall(msg)
                    except OSError: pass

    def accept(self):
        while True:
            try: c, _ = self.srv.accept()
            except OSError: return
            threading.Thread(target=self.handle, args=(c,), daemon=True).start()

    def handle(self, c):
        topics = set()
        with self.lock: self.subs.append((c, topics))
        try:
            while True:
                h = c.recv(1)
                if not h: return
                mul, ln = 1, 0
                while True:
                    b = c.recv(1)[0]; ln += (b & 127) * mul; mul *= 128
                    if not b & 128: break
                body = b""
                while len(body) < ln: body += c.recv(ln - len(body))
                t = h[0] >> 4
                if t == 1: c.sendall(bytes([0x20, 2, 0, 0]))
                elif t == 8:
                    pid, i, n = body[:2], 2, 0
                    while i < len(body):
                        tl = struct.unpack(">H", body[i:i + 2])[0]; topics.add(body[i + 2:i + 2 + tl].decode()); i += 3 + tl; n += 1
                    c.sendall(self.pkt(0x90, pid + bytes([0] * n)))
                    with self.lock:
                        for tp in topics:
                            if tp in self.retained: c.sendall(self.retained[tp])
                elif t == 12: c.sendall(bytes([0xD0, 0]))
                elif t == 14: return
        except OSError: pass
        finally:
            with self.lock: self.subs[:] = [s for s in self.subs if s[0] is not c]
            c.close()


# ---------------- máy chủ OPC UA thật (thư viện asyncua): ns=2;s=M3.Counter (UInt32 cộng dồn), ns=2;s=M3.Running (Boolean)
OPC = {"count": 1000, "run": False, "loop": None}


def opcua_server():
    import asyncio
    from asyncua import Server, ua

    async def main():
        srv = Server(); await srv.init(); srv.set_endpoint("opc.tcp://127.0.0.1:48400/t334"); srv.set_security_policy([ua.SecurityPolicyType.NoSecurity])
        idx = await srv.register_namespace("urn:t334"); obj = await srv.nodes.objects.add_object(ua.NodeId("M3", idx), "M3")
        c = await obj.add_variable(ua.NodeId("M3.Counter", idx), "Counter", ua.Variant(OPC["count"], ua.VariantType.UInt32))
        r = await obj.add_variable(ua.NodeId("M3.Running", idx), "Running", False)
        async with srv:
            while True:
                await c.write_value(ua.Variant(OPC["count"], ua.VariantType.UInt32)); await r.write_value(OPC["run"]); await asyncio.sleep(0.2)
    asyncio.run(main())


SEC = {"count": 500}


def opcua_secure_server():
    """Máy chủ OPC UA có bảo mật thật: SignAndEncrypt, Basic256Sha256, chứng thư tự ký (bộ thu phải được tin cậy chứng thư này)."""
    import asyncio
    from pathlib import Path
    from asyncua import Server, ua
    from asyncua.crypto.cert_gen import setup_self_signed_certificate
    from cryptography.x509.oid import ExtendedKeyUsageOID

    async def main():
        d = Path(tempfile.mkdtemp(prefix="t334sec-")); cert, key = d / "cert.der", d / "key.pem"
        await setup_self_signed_certificate(key, cert, "urn:t334:secure", "127.0.0.1", [ExtendedKeyUsageOID.CLIENT_AUTH, ExtendedKeyUsageOID.SERVER_AUTH], {"countryName": "VN", "organizationName": "t334", "commonName": "t334 secure"})
        srv = Server(); await srv.init(); srv.set_endpoint("opc.tcp://127.0.0.1:48401/sec"); await srv.set_application_uri("urn:t334:secure")
        srv.set_security_policy([ua.SecurityPolicyType.Basic256Sha256_SignAndEncrypt]); await srv.load_certificate(str(cert)); await srv.load_private_key(str(key))
        idx = await srv.register_namespace("urn:t334"); o = await srv.nodes.objects.add_object(ua.NodeId("M4", idx), "M4")
        c = await o.add_variable(ua.NodeId("M4.Counter", idx), "Counter", ua.Variant(SEC["count"], ua.VariantType.UInt32))
        async with srv:
            while True:
                await c.write_value(ua.Variant(SEC["count"], ua.VariantType.UInt32)); await asyncio.sleep(0.2)
    asyncio.run(main())


GW = {"proc": None, "dir": None}


def stop():
    if GW["proc"] and GW["proc"].poll() is None:
        GW["proc"].terminate()
        try: GW["proc"].wait(10)
        except subprocess.TimeoutExpired: GW["proc"].kill()


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
N = lambda x: float(x or 0)
TODAY = datetime.date.today()
D = lambda n: (TODAY + datetime.timedelta(days=n)).isoformat()
U = lambda: str(uuid.uuid4())

if step == "run":
    out = os.path.join(tempfile.gettempdir(), "t334-gw")
    b = subprocess.run(["dotnet", "build", os.path.join(ROOT, "tools", "ScarletSails.MachineGateway"), "-o", out, "-v", "q", "-nologo"], capture_output=True, text=True, encoding="utf-8", errors="replace")
    check(b.returncode == 0, "build bộ thu số liệu " + (b.stdout[-300:] if b.returncode else ""))
    cid = call("POST", "/companies", {"code": "T334", "name": "Đơn vị thử kết nối máy", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    k1 = call("POST", "/warehouses", {"code": "K1", "name": "Kho chính", "address": None, "is_active": True})["id"]
    ghe = call("POST", "/items", {"code": "GHE", "name": "Ghế", "unit": "Cái", "item_type": "finished", "vat_rate": 8, "is_active": True, "cost_method": "average", "purchase_price": 0})["id"]
    WC = lambda c: call("POST", "/work-centers", {"code": c, "name": "Tổ " + c, "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0,
                                                  "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    cat, may = WC("CAT"), WC("MAY")
    call("PUT", f"/routings/{ghe}", {"operations": [{"seq": s, "name": n, "work_center_id": w, "setup_hours": 0, "run_hours": 0.001, "crew": 1, "machines": 1, "move_days": 0, "note": None, "alternatives": [], "stop_seconds": st_} for s, n, w, st_ in ((10, "Cắt", cat, 3), (20, "May", may, None))]})
    check(call("GET", f"/routings/{ghe}")[0]["stop_seconds"] == 3, "ngưỡng dừng riêng của sản phẩm ở công đoạn cắt: 3 giây")
    mo = call("POST", "/production-orders", {"code": None, "order_date": D(-1), "due_date": D(10), "job_id": None, "warehouse_id": k1, "finished_warehouse_id": k1, "description": None, "lines": [{"item_id": ghe, "quantity": 1000, "note": None}]})["id"]
    op10 = {o["seq"]: o["id"] for o in call("GET", f"/production-orders/{mo}")["operations"]}[10]
    call("PUT", "/shopfloor/settings", {"enabled": True})
    call("POST", "/shopfloor/workers", {"code": "NV1", "name": "Công nhân Một", "team": "Tổ cắt", "pin": "1234"})
    S = lambda code, kind, wc: call("POST", "/shopfloor/stations", {"code": code, "name": "Trạm " + code, "kind": kind, "work_center_id": wc, "asset_id": None})
    def asset(code, name):
        return {"kind": "fixed", "code": code, "name": name, "category": "May moc", "asset_account": "2112", "dep_account": "2141", "expense_account": "6274", "department": "Xuong", "job_id": None,
                "original_cost": 120_000_000, "start_date": "2026-01-01", "months": 60, "accumulated_opening": 0, "disposal_date": None, "note": None, "prorate_by_day": False}
    may01 = call("POST", "/assets", asset("MAY01", "Máy cắt 01"))["id"]
    wcs = call("GET", f"/work-centers/{cat}")["center"]
    call("PUT", f"/work-centers/{cat}", {"code": "CAT", "name": "Tổ CAT", "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0,
                                       "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [may01], "exceptions": []})
    s_cat = call("POST", "/shopfloor/stations", {"code": "TCAT", "name": "Trạm TCAT", "kind": "station", "work_center_id": cat, "asset_id": may01})
    s_may, s_tv, s_dan, s_bao = S("TMAY", "station", may), S("TV", "board", None), S("TDAN", "station", may), S("TBAO", "station", may)
    call("PUT", "/shopfloor/shifts", {"shifts": [{"code": "C1", "name": "Cả ngày", "start": "00:00", "end": "23:59", "break_minutes": 0, "work_center_ids": [cat]}]})
    r_vt = call("POST", "/shopfloor/reasons", {"code": "CHOVT", "name": "Chờ vật tư", "planned": False, "maintenance": False})["id"]

    # ---- Bộ thu, kết nối máy
    call("POST", "/shopfloor/machines/gateways", {"code": "", "name": "x"}, expect=400)
    g = call("POST", "/shopfloor/machines/gateways", {"code": "GW1", "name": "Máy tính chuyền 1"}); call("POST", "/shopfloor/machines/gateways", {"code": "GW1", "name": "Trùng"}, expect=409)
    L = lambda station, protocol, cfg, e=200, **k: call("PUT", "/shopfloor/machines/links", {"station_id": station, "gateway_id": g["id"], "protocol": protocol, "config": cfg, **({"units_per_count": 1, "auto_downtime": True, "min_stop_seconds": 3} | k)}, expect=e)
    MB = {"host": "127.0.0.1", "port": 15020, "unit_id": 1, "poll_ms": 200, "counter": {"area": "holding", "address": 0, "words": 2}, "run": {"area": "coil", "address": 0}}
    L(s_cat["id"], "opcua", MB, 400); L(s_cat["id"], "modbus", {"port": 502}, 400); L(s_cat["id"], "modbus", {"host": "1.2.3.4", "counter": {"address": 70000}}, 400); L(s_tv["id"], "modbus", MB, 400)
    MQ = {"host": "127.0.0.1", "port": 18830, "counter_topic": "may/count", "counter_mode": "total", "counter_field": "count", "run_topic": "may/state", "run_values": ["RUN"]}
    L(s_may["id"], "mqtt", MQ | {"password": "bi-mat"}, 400); L(s_may["id"], "mqtt", MQ | {"username": "gw", "password_env": "MQTT PASS"}, 400)
    L(s_cat["id"], "modbus", MB, units_per_count=2, min_stop_seconds=600); L(s_may["id"], "mqtt", MQ | {"username": "gw", "password_env": "MQTT_PASS"})
    OU = {"endpoint_url": "opc.tcp://127.0.0.1:48400/t334", "security_mode": "None", "counter_node": "ns=2;s=M3.Counter", "run_node": "ns=2;s=M3.Running", "sampling_ms": 200, "publishing_ms": 500}
    L(s_dan["id"], "opcua", OU | {"endpoint_url": "http://x"}, 400); L(s_dan["id"], "opcua", OU | {"counter_node": "M3.Counter"}, 400)
    L(s_dan["id"], "opcua", OU | {"security_mode": "SignAndEncrypt", "security_policy": "None"}, 400); L(s_dan["id"], "opcua", OU | {"auto_accept_server_cert": True}, 400)
    L(s_dan["id"], "opcua", OU | {"counter_reset": "rollover"}, 400); L(s_dan["id"], "opcua", OU)
    OS = {"endpoint_url": "opc.tcp://127.0.0.1:48401/sec", "counter_node": "ns=2;s=M4.Counter", "sampling_ms": -1, "publishing_ms": 500}
    L(s_bao["id"], "opcua", OS)
    lk = {x["station_code"]: x for x in call("GET", "/shopfloor/machines")["links"]}
    check((lk["TBAO"]["config"]["security_mode"], lk["TBAO"]["config"]["security_policy"], lk["TMAY"]["config"]["counter_reset"], lk["TCAT"]["config"]["counter"]["reset"], lk["TCAT"]["config"]["counter"]["max"]) == ("SignAndEncrypt", "Basic256Sha256", "positive", "rollover", 4294967295),
          "mặc định: OPC UA SignAndEncrypt Basic256Sha256; bộ đếm Modbus 32 bit quay vòng ở 4.294.967.295, MQTT chỉ cộng phần tăng")
    check(lk["TCAT"]["config"]["counter"]["words"] == 2 and lk["TCAT"]["config"]["run"]["run_value"] == 1 and lk["TMAY"]["config"]["password_env"] == "MQTT_PASS" and "password" not in lk["TMAY"]["config"], "cấu hình chuẩn hoá; MQTT chỉ lưu tên biến môi trường chứa mật khẩu")
    GH = {"X-Gateway-Token": g["token"]}
    call("GET", "/gateway/config", h={}, expect=401); call("GET", "/gateway/config", h={"X-Gateway-Token": "sai"}, expect=401)
    cfg = call("GET", "/gateway/config", h=GH); check(sorted(x["station_code"] for x in cfg["links"]) == ["TBAO", "TCAT", "TDAN", "TMAY"], "bộ thu lấy cấu hình bốn máy")
    r = call("POST", "/gateway/data", {"version": "t", "links": [{"station_id": s_tv["id"], "minutes": [], "states": [], "error": None}]}, h=GH); check(r["ignored"] == [s_tv["id"]], "máy không gắn bộ thu này: bỏ qua")

    # ---- Chạy máy giả, bộ thu thật
    threading.Thread(target=modbus_server, daemon=True).start(); broker = Broker(); threading.Thread(target=opcua_server, daemon=True).start(); threading.Thread(target=opcua_secure_server, daemon=True).start()
    GW["dir"] = tempfile.mkdtemp(prefix="t334q-")
    env = dict(os.environ, Gateway__ErpUrl="http://localhost:5190", Gateway__Token=g["token"], Gateway__DataDir=GW["dir"], Gateway__FlushSeconds="2", Gateway__ConfigRefreshSeconds="5", MQTT_PASS="x")
    GW["proc"] = subprocess.Popen(["dotnet", os.path.join(out, "ScarletSails.MachineGateway.dll")], env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    tc = {"X-Station-Token": s_cat["token"]}
    call("POST", "/station/login", {"code": "NV1", "pin": "1234"}, h=tc)
    key = U(); call("POST", "/station/runs", {"client_id": key, "operation_id": op10, "at": None}, h=tc)
    wait(lambda: call("GET", "/shopfloor/machines")["links"][0]["last_data_at"], "bộ thu gửi số đầu tiên")
    PLC["run"] = 1
    for _ in range(12): PLC["count"] += 5; time.sleep(0.5)
    wait(lambda: N((call("GET", "/station/me", h=tc)["machine"] or {}).get("qty_run")) >= 120, "trạm thấy số máy đếm 60 × 2 = 120")
    m = call("GET", "/station/me", h=tc)["machine"]; check(m["online"] and m["state"] == "run", "trạm: máy đang chạy, đang kết nối")
    PLC["run"] = 0
    me = wait(lambda: (lambda x: x if x["downtime"] else None)(call("GET", "/station/me", h=tc)), "máy dừng quá 3 giây (ngưỡng của sản phẩm, máy khai 600 giây): tự ghi dừng máy")
    check(me["run"]["paused"] is True and sql(f"select source from shopfloor_downtimes where station_id = {s_cat['id']} and ended_at is null") == "machine", "lần dừng do máy ghi, lượt làm tạm dừng theo")
    PLC["run"] = 1
    for _ in range(4): PLC["count"] += 5; time.sleep(0.5)
    me = wait(lambda: (lambda x: x if not x["downtime"] and x["run"]["paused"] is False else None)(call("GET", "/station/me", h=tc)), "máy chạy lại: đóng lần dừng, lượt làm tiếp tục")
    un = wait(lambda: call("GET", "/station/me", h=tc)["unexplained"], "lần dừng chưa có lý do hiện ở trạm")
    call("POST", f"/station/downtimes/{un[0]['down_key']}/reason", {"client_id": U(), "at": None, "reason_id": None, "note": None}, h=tc, expect=400)
    call("POST", f"/station/downtimes/{un[0]['down_key']}/reason", {"client_id": U(), "at": None, "reason_id": r_vt, "note": None}, h=tc)
    call("POST", f"/station/downtimes/{un[0]['down_key']}/reason", {"client_id": U(), "at": None, "reason_id": r_vt, "note": None}, h=tc, expect=409)
    check(call("GET", "/station/me", h=tc)["unexplained"] == [], "đã chọn lý do")
    q = wait(lambda: (lambda v: v if v >= 160 else None)(N(call("GET", "/station/me", h=tc)["machine"]["qty_run"])), "số máy đếm cả lượt: 80 × 2 = 160")
    f = call("POST", f"/station/runs/{key}/finish", {"client_id": U(), "at": None, "good": q - 2, "scrap": 2, "rework": 0, "defects": [], "note": None}, h=tc)
    check(N(sql(f"select machine_qty from shopfloor_runs where run_key = '{key}'")) == q == 160, "kết thúc: ghi số máy đếm 160 để đối chiếu")
    check(N(f["machine_hours"]) < N(sql(f"select extract(epoch from (now() - started_at)) / 3600 from shopfloor_runs where run_key = '{key}'")), "giờ máy bỏ thời gian máy dừng")
    # Lượt sau bắt đầu ngay: số đếm theo phút, đầu cuối tính tròn phút nên hai lượt không chia trùng một phút.
    key2 = U(); call("POST", "/station/runs", {"client_id": key2, "operation_id": op10, "at": None}, h=tc)
    check(N(call("GET", "/station/me", h=tc)["machine"]["qty_run"]) == 0, "lượt sau vừa bắt đầu: chưa có số đếm (số lúc kết thúc lượt trước làm mốc)")
    for _ in range(2): PLC["count"] += 5; time.sleep(0.5)
    q2 = wait(lambda: (lambda v: v if v + q >= 180 else None)(N(call("GET", "/station/me", h=tc)["machine"]["qty_run"])), "lượt sau: máy đếm thêm 20", 90)
    call("POST", f"/station/runs/{key2}/finish", {"client_id": U(), "at": None, "good": q2, "scrap": 0, "rework": 0, "defects": [], "note": None}, h=tc)
    check(N(sql(f"select sum(machine_qty) from shopfloor_runs where station_id = {s_cat['id']}")) == 180, "hai lượt nối tiếp: tổng số máy đếm 160 + 20 = 180, không trùng")

    # ---- MQTT: bộ đếm cộng dồn, đặt lại về 0
    broker.publish("may/state", "RUN"); broker.publish("may/count", '{"count": 100}'); time.sleep(2.5)
    broker.publish("may/count", '{"count": 130}'); time.sleep(1.5); broker.publish("may/count", '{"count": 5}')
    wait(lambda: N({x["station_code"]: x for x in call("GET", "/shopfloor/machines")["links"]}["TMAY"]["qty_today"]) == 30, "MQTT chỉ cộng phần tăng: 100 → 130 → tụt về 5 (bỏ qua): đếm 30")
    broker.publish("may/count", '{"count": 12}')
    wait(lambda: N({x["station_code"]: x for x in call("GET", "/shopfloor/machines")["links"]}["TMAY"]["qty_today"]) == 37, "sau lần tụt lấy 5 làm mốc: 5 → 12 thêm 7")
    lk = {x["station_code"]: x for x in call("GET", "/shopfloor/machines")["links"]}; check(lk["TMAY"]["last_state"] == "run" and lk["TCAT"]["last_error"] is None, "trạng thái máy MQTT, không lỗi")
    # ---- OPC UA: bộ đếm cộng dồn 1000 → 1050, trạng thái chạy Boolean
    OPC["run"] = True; time.sleep(3); OPC["count"] = 1030; time.sleep(1.5); OPC["count"] = 1050
    wait(lambda: N({x["station_code"]: x for x in call("GET", "/shopfloor/machines")["links"]}["TDAN"]["qty_today"]) == 50, "OPC UA: bộ đếm 1000 → 1050: đếm 50", 60)
    lk = {x["station_code"]: x for x in call("GET", "/shopfloor/machines")["links"]}; check(lk["TDAN"]["last_state"] == "run" and lk["TDAN"]["last_error"] is None and lk["TDAN"]["config"]["port"] == 48400, "OPC UA: máy đang chạy, không lỗi")
    OPC["run"] = False
    wait(lambda: {x["station_code"]: x for x in call("GET", "/shopfloor/machines")["links"]}["TDAN"]["last_state"] == "stop", "OPC UA: máy dừng")
    # ---- OPC UA có bảo mật: chứng thư máy chủ lạ bị từ chối, báo về ERP; bấm Tin cậy thì bộ thu kết nối được
    gw0 = wait(lambda: (lambda x: x if x["rejected_certs"] else None)(call("GET", "/shopfloor/machines")["gateways"][0]), "chứng thư máy chủ OPC UA lạ: bị từ chối, báo về ERP", 60)
    check(gw0["own_cert"] and len(gw0["own_cert"]["thumbprint"]) >= 40 and "t334 secure" in gw0["rejected_certs"][0]["subject"], "ERP thấy chứng thư của bộ thu và chứng thư máy chủ chờ tin cậy")
    check("chứng thư chưa được tin cậy" in ({x["station_code"]: x for x in call("GET", "/shopfloor/machines")["links"]}["TBAO"]["last_error"] or ""), "máy OPC UA bảo mật báo lỗi chứng thư, chưa có số")
    call("POST", f"/shopfloor/machines/gateways/{g['id']}/trust", {"thumbprint": "xyz"}, expect=400)
    call("POST", f"/shopfloor/machines/gateways/{g['id']}/trust", {"thumbprint": gw0["rejected_certs"][0]["thumbprint"]})
    wait(lambda: {x["station_code"]: x for x in call("GET", "/shopfloor/machines")["links"]}["TBAO"]["last_error"] is None, "tin cậy rồi: kết nối được (SignAndEncrypt)", 90)
    SEC["count"] = 520; time.sleep(2); SEC["count"] = 545
    wait(lambda: N({x["station_code"]: x for x in call("GET", "/shopfloor/machines")["links"]}["TBAO"]["qty_today"]) == 45, "OPC UA bảo mật: 500 → 545: đếm 45", 60)
    check(call("GET", "/shopfloor/machines")["gateways"][0]["rejected_certs"] in (None, []), "hết chứng thư chờ tin cậy")

    # ---- Lần dừng máy → lệnh bảo trì; chỉ tiêu ca
    dt = [x for x in call("GET", f"/shopfloor/downtimes?from={D(0)}&to={D(0)}") if x["source"] == "machine" and x["station_code"] == "TCAT"][0]
    mo_ = call("POST", "/maintenance/orders", {"asset_id": may01, "plan_id": None, "kind": "routine", "order_date": D(0), "description": "Sửa máy dừng", "planned_date": None, "estimate": None, "expense_account": None,
                                               "job_id": None, "performer": None, "downtime_start": dt["started_at"], "downtime_end": dt["ended_at"], "costs": []})
    call("PUT", f"/shopfloor/downtimes/{dt['id']}/maintenance-order", {"maintenance_order_id": mo_["id"]})
    check([x for x in call("GET", f"/shopfloor/downtimes?from={D(0)}&to={D(0)}") if x["id"] == dt["id"]][0]["maintenance_order_no"], "lần dừng máy gắn lệnh bảo trì của máy")
    fl0 = {x["code"]: x for x in call("GET", "/shopfloor/floor")["stations"]}["TCAT"]
    check(fl0["shift_code"] == "C1" and N(fl0["shift_good"]) == 178 and N(fl0["shift_target"]) > 0, "tình hình xưởng: ca C1, đạt 178, có chỉ tiêu theo thời gian chuẩn")

    # ---- Giữ số liệu máy 30 ngày: phút cũ bị xoá ở lần nhận số sau
    call("PUT", "/shopfloor/machines/settings", {"retention_days": 10}, expect=400); call("PUT", "/shopfloor/machines/settings", {"retention_days": 30})
    sql(f"insert into machine_minutes(station_id, minute, counts, run_seconds) values ({s_cat['id']}, date_trunc('minute', now()) - interval '40 days', 9, 60)")
    wait(lambda: sql(f"select count(*) from machine_minutes where station_id = {s_cat['id']} and minute < now() - interval '30 days'") == "0", "xoá số liệu máy quá 30 ngày")
    hrs = call("GET", f"/shopfloor/machines/{s_cat['id']}/hours"); check(sum(N(h["qty"]) for h in hrs) == 180, "số đếm theo giờ trong ngày")
    fl = {x["code"]: x for x in call("GET", "/station/floor", h={"X-Station-Token": s_tv["token"]})["stations"]}
    check(fl["TCAT"]["machine_online"] and N(fl["TCAT"]["machine_qty_today"]) == 180 and fl["TMAY"]["machine_state"] == "run", "màn hình tổng xưởng: trạng thái, số đếm từng máy")
    gws = call("GET", "/shopfloor/machines")["gateways"][0]; check(gws["version"] and gws["last_seen"], "bộ thu báo phiên bản, lần liên lạc cuối")

    # ---- Bộ thu gửi lại phút cũ: thay số, không cộng hai lần
    mn = sql(f"select to_char(minute at time zone 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS\"Z\"') || '|' || counts from machine_minutes where station_id = {s_cat['id']} and counts > 0 order by minute limit 1").split("|")
    call("POST", "/gateway/data", {"version": "t", "links": [{"station_id": s_cat["id"], "minutes": [{"minute": mn[0], "counts": float(mn[1]), "run_seconds": 60}], "states": [], "error": None}]}, h=GH)
    check(N(sql(f"select sum(counts) from machine_minutes where station_id = {s_cat['id']}")) == 90, "gửi lại phút cũ: thay số, không cộng hai lần")
    if len(sys.argv) > 2 and sys.argv[2] == "ui": save(); print(f"UI cid={cid}|{s_cat['token']}|{s_tv['token']}", flush=True); input()
    stop()
    L(s_may["id"], "mqtt", MQ | {"username": "gw", "password_env": "MQTT_PASS"}, offline_seconds=30)
    wait(lambda: {x["station_code"]: x for x in call("GET", "/shopfloor/machines")["links"]}["TMAY"]["offline"], "bộ thu dừng: máy báo mất tín hiệu sau 30 giây", 60)
    check("machine-offline" in [i["key"] for i in call("GET", "/todo")["items"]], "việc cần làm: máy mất tín hiệu")
    check(sql(f"select count(*) from shopfloor_downtimes where station_id = {s_may['id']}") == "0", "mất tín hiệu không ghi thành dừng máy")
    nt = call("POST", f"/shopfloor/machines/gateways/{g['id']}/token")["token"]; call("GET", "/gateway/config", h=GH, expect=401); call("GET", "/gateway/config", h={"X-Gateway-Token": nt})
    call("DELETE", f"/shopfloor/machines/gateways/{g['id']}", expect=409)
    call("DELETE", f"/shopfloor/machines/links/{s_bao['id']}"); call("DELETE", f"/shopfloor/machines/links/{s_dan['id']}"); call("DELETE", f"/shopfloor/machines/links/{s_may['id']}"); call("DELETE", f"/shopfloor/machines/links/{s_cat['id']}"); call("DELETE", f"/shopfloor/machines/gateways/{g['id']}")
    shutil.rmtree(GW["dir"], ignore_errors=True)
    print("XONG")
    sys.stdout.flush(); os._exit(0)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from machine_links where company_id = {cid}; delete from machine_gateways where company_id = {cid}; delete from shopfloor_shifts where company_id = {cid}; delete from shopfloor_andon where company_id = {cid}; delete from shopfloor_downtimes where company_id = {cid}; "
                  f"delete from production_report_workers w using production_operation_reports r, production_orders o where r.id = w.report_id and o.id = r.order_id and o.company_id = {cid}; "
                  f"delete from shopfloor_runs where company_id = {cid}; delete from shopfloor_stations where company_id = {cid}; delete from shopfloor_workers where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("period_jobs", "vouchers", "production_orders", "routing_operations", "downtime_reasons", "work_centers", "maintenance_orders", "fixed_assets", "items", "warehouses", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T334'") == "0" and os.path.exists(SP):
        os.remove(SP)

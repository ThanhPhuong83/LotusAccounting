import datetime, json, os, shutil, subprocess, sys, tempfile, threading, time, urllib.request, urllib.error
sys.stdout.reconfigure(encoding="utf-8")

# Thử live (297 — OPC UA đăng nhập máy chủ bằng chứng thư người dùng X.509): máy chủ OPC UA thật (asyncua) SignAndEncrypt / Basic256Sha256, chỉ nhận đăng nhập
# bằng chứng thư, danh sách chứng thư người dùng được phép; bộ thu thật (tools/ScarletSails.MachineGateway): chứng thư bộ thu tự tạo (báo dấu vân tay về ERP,
# máy chủ chưa gán quyền → lỗi nêu dấu vân tay; gán rồi → đọc được), tệp PFX đơn vị cấp (mật khẩu trong biến môi trường), sai mật khẩu, thiếu tệp, đăng nhập ẩn danh bị máy chủ từ chối;
# kiểm cấu hình ở ERP (không lưu khoá riêng / mật khẩu, đường dẫn đầy đủ, đuôi .pfx / .p12), cấu hình cũ có tên đăng nhập vẫn là username.
# Chạy: python tests/live/t352.py run | clean (run ui: đợi Enter rồi dừng — ui/erp-362-shot.js). Đơn vị T352. Cần dotnet, asyncua, cryptography.
ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
B = "http://localhost:5190/api"
H = {"X-Company-Id": "1"}
SP = os.path.join(os.path.dirname(os.path.abspath(__file__)), "state352.json")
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
            code, txt = r.status, r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        code, txt = e.code, e.read().decode("utf-8", "replace")
    good = code in expect if isinstance(expect, tuple) else code == expect
    print(f"{'OK ' if good else 'BAD'} {method} {path} -> {code} {txt[:300] if not good or code >= 400 else ''}")
    if not good:
        save(); stop(); sys.exit(1)
    return json.loads(txt) if txt and txt[0] in "[{" else None


def check(cond, msg):
    print(("OK  " if cond else "BAD ") + msg)
    if not cond:
        save(); stop(); sys.exit(1)


def wait(fn, msg, timeout=60):
    end = time.time() + timeout
    while time.time() < end:
        v = fn()
        if v: print("OK  " + msg); return v
        time.sleep(1)
    check(False, msg + " (quá thời gian)")


# ---------------- máy chủ OPC UA: SignAndEncrypt Basic256Sha256, chỉ đăng nhập bằng chứng thư; ALLOW = chứng thư người dùng được phép (DER)
SRV = {"count": 100}
ALLOW = set()
GW = {"proc": None, "dir": None}


def stop():
    if GW["proc"] and GW["proc"].poll() is None:
        GW["proc"].terminate()
        try: GW["proc"].wait(10)
        except subprocess.TimeoutExpired: GW["proc"].kill()


def opcua_x509_server():
    import asyncio
    from pathlib import Path
    from asyncua import Server, ua
    from asyncua.crypto import uacrypto
    from asyncua.crypto.permission_rules import User, UserRole
    from asyncua.crypto.cert_gen import setup_self_signed_certificate
    from cryptography.x509.oid import ExtendedKeyUsageOID

    class AllowList:
        def get_user(self, iserver, username=None, password=None, certificate=None):
            if certificate is None: return None
            der = certificate if isinstance(certificate, bytes) else uacrypto.der_from_x509(certificate)
            return User(role=UserRole.User, name="gw") if der in ALLOW else None

    async def main():
        d = Path(tempfile.mkdtemp(prefix="t352srv-")); cert, key = d / "cert.der", d / "key.pem"
        await setup_self_signed_certificate(key, cert, "urn:t352:x509", "127.0.0.1", [ExtendedKeyUsageOID.CLIENT_AUTH, ExtendedKeyUsageOID.SERVER_AUTH], {"countryName": "VN", "organizationName": "t352", "commonName": "t352 x509"})
        srv = Server(user_manager=AllowList()); await srv.init(); srv.set_endpoint("opc.tcp://127.0.0.1:48410/x509"); await srv.set_application_uri("urn:t352:x509")
        srv.set_security_policy([ua.SecurityPolicyType.Basic256Sha256_SignAndEncrypt]); srv.set_identity_tokens([ua.X509IdentityToken])
        await srv.load_certificate(str(cert)); await srv.load_private_key(str(key))
        idx = await srv.register_namespace("urn:t352"); o = await srv.nodes.objects.add_object(ua.NodeId("M5", idx), "M5")
        c = await o.add_variable(ua.NodeId("M5.Counter", idx), "Counter", ua.Variant(SRV["count"], ua.VariantType.UInt32))
        async with srv:
            while True:
                await c.write_value(ua.Variant(SRV["count"], ua.VariantType.UInt32)); await asyncio.sleep(0.2)
    asyncio.run(main())


def make_pfx(path, password, cn):
    """Chứng thư người dùng 'do đơn vị cấp' (ở đây tự ký) dạng PFX có mật khẩu; trả DER phần công khai."""
    from cryptography import x509
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import rsa
    from cryptography.hazmat.primitives.serialization import pkcs12
    from cryptography.x509.oid import NameOID, ExtendedKeyUsageOID
    k = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    name = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, cn), x509.NameAttribute(NameOID.ORGANIZATION_NAME, "T352")])
    now = datetime.datetime.now(datetime.timezone.utc)
    c = (x509.CertificateBuilder().subject_name(name).issuer_name(name).public_key(k.public_key()).serial_number(x509.random_serial_number())
         .not_valid_before(now - datetime.timedelta(days=1)).not_valid_after(now + datetime.timedelta(days=365))
         .add_extension(x509.KeyUsage(True, True, True, True, False, False, False, False, False), True)
         .add_extension(x509.ExtendedKeyUsage([ExtendedKeyUsageOID.CLIENT_AUTH]), False).sign(k, hashes.SHA256()))
    open(path, "wb").write(pkcs12.serialize_key_and_certificates(b"t352", k, c, None, serialization.BestAvailableEncryption(password.encode())))
    return c.public_bytes(serialization.Encoding.DER)


H["Authorization"] = "Bearer " + call("POST", "/auth/login", {"username": "admin", "password": "Admin@123"})["token"]
step = sys.argv[1] if len(sys.argv) > 1 else "run"
N = lambda x: float(x or 0)

if step == "run":
    out = os.path.join(tempfile.gettempdir(), "t352-gw")
    b = subprocess.run(["dotnet", "build", os.path.join(ROOT, "tools", "ScarletSails.MachineGateway"), "-o", out, "-v", "q", "-nologo"], capture_output=True, text=True, encoding="utf-8", errors="replace")
    check(b.returncode == 0, "build bộ thu số liệu " + (b.stdout[-300:] if b.returncode else ""))
    cid = call("POST", "/companies", {"code": "T352", "name": "Đơn vị thử OPC UA chứng thư người dùng", "tax_code": None, "address": None, "phone": None, "email": None, "director": None, "chief_accountant": None,
                                      "cashier": None, "start_date": "2026-01-01", "is_active": True})["id"]
    st["cid"] = cid; save(); H["X-Company-Id"] = str(cid)
    wc = call("POST", "/work-centers", {"code": "DAP", "name": "Tổ dập", "units": 1, "hours_per_shift": 8, "shifts": 1, "efficiency": 100, "work_days": "1111111", "queue_days": 0, "labor_rate": 0, "machine_rate": 0,
                                        "overhead_rate": 0, "note": None, "is_active": True, "asset_ids": [], "exceptions": []})["id"]
    call("PUT", "/shopfloor/settings", {"enabled": True})
    S = {c: call("POST", "/shopfloor/stations", {"code": c, "name": "Trạm " + c, "kind": "station", "work_center_id": wc, "asset_id": None})["id"] for c in ("TA", "TB", "TC", "TD", "TE", "TF")}
    g = call("POST", "/shopfloor/machines/gateways", {"code": "GW1", "name": "Máy tính chuyền dập"})
    L = lambda station, cfg, e=200: call("PUT", "/shopfloor/machines/links", {"station_id": S[station], "gateway_id": g["id"], "protocol": "opcua", "config": cfg, "units_per_count": 1, "auto_downtime": False,
                                                                           "min_stop_seconds": 120, "offline_seconds": 180, "is_active": True}, expect=e)
    OX = {"endpoint_url": "opc.tcp://127.0.0.1:48410/x509", "counter_node": "ns=2;s=M5.Counter", "sampling_ms": -1, "publishing_ms": 500}
    tmp = tempfile.mkdtemp(prefix="t352c-"); pfx = os.path.join(tmp, "opcua-user.pfx")
    der_b = make_pfx(pfx, "Mk-352!", "t352 user B")

    # ---- Kiểm cấu hình
    L("TA", OX | {"user_auth": "kerberos"}, 400); L("TA", OX | {"user_auth": "username"}, 400)
    L("TA", OX | {"user_auth": "certificate", "user_cert_source": "x"}, 400); L("TA", OX | {"user_auth": "certificate", "user_cert_source": "file"}, 400)
    L("TA", OX | {"user_auth": "certificate", "user_cert_source": "file", "user_cert_file": "opcua-user.pfx"}, 400)
    L("TA", OX | {"user_auth": "certificate", "user_cert_source": "file", "user_cert_file": "C:\\gw\\user.pem"}, 400)
    L("TA", OX | {"user_auth": "certificate", "user_cert_source": "file", "user_cert_file": pfx, "user_cert_password_env": "MAT KHAU"}, 400)
    L("TA", OX | {"user_auth": "certificate", "user_cert_password": "Mk-352!"}, 400); L("TA", OX | {"user_auth": "certificate", "private_key": "-----BEGIN"}, 400)
    L("TA", OX | {"user_auth": "certificate", "username": "gw"})
    L("TB", OX | {"user_auth": "certificate", "user_cert_source": "file", "user_cert_file": pfx, "user_cert_password_env": "T352_CERT_PASS"})
    L("TC", OX | {"user_auth": "anonymous"})
    L("TD", OX | {"user_auth": "certificate", "user_cert_source": "file", "user_cert_file": pfx, "user_cert_password_env": "T352_WRONG_PASS"})
    L("TE", OX | {"user_auth": "certificate", "user_cert_source": "file", "user_cert_file": os.path.join(tmp, "khong-co.p12")})
    L("TF", OX | {"username": "cu", "password_env": "T352_OLD"})
    lk = {x["station_code"]: x["config"] for x in call("GET", "/shopfloor/machines")["links"]}
    check((lk["TA"]["user_auth"], lk["TA"]["user_cert_source"], lk["TA"]["username"], lk["TA"]["user_cert_file"]) == ("certificate", "auto", None, None), "chứng thư bộ thu tự tạo: mặc định auto, bỏ tên đăng nhập")
    check((lk["TB"]["user_cert_source"], lk["TB"]["user_cert_file"], lk["TB"]["user_cert_password_env"]) == ("file", pfx, "T352_CERT_PASS") and "Mk-352!" not in json.dumps(lk), "tệp PFX: lưu đường dẫn, tên biến môi trường; không lưu mật khẩu")
    check((lk["TC"]["user_auth"], lk["TF"]["user_auth"], lk["TF"]["username"], lk["TF"]["password_env"]) == ("anonymous", "username", "cu", "T352_OLD"), "cấu hình cũ có tên đăng nhập: là đăng nhập bằng tên, mật khẩu")

    # ---- Máy chủ, bộ thu thật
    ALLOW.add(der_b)
    threading.Thread(target=opcua_x509_server, daemon=True).start()
    GW["dir"] = tempfile.mkdtemp(prefix="t352q-")
    env = dict(os.environ, Gateway__ErpUrl="http://localhost:5190", Gateway__Token=g["token"], Gateway__DataDir=GW["dir"], Gateway__FlushSeconds="2", Gateway__ConfigRefreshSeconds="5",
               T352_CERT_PASS="Mk-352!", T352_WRONG_PASS="sai-mat-khau")
    GW["proc"] = subprocess.Popen(["dotnet", os.path.join(out, "ScarletSails.MachineGateway.dll")], env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    LK = lambda: {x["station_code"]: x for x in call("GET", "/shopfloor/machines")["links"]}
    gw0 = wait(lambda: (lambda x: x if x["rejected_certs"] else None)(call("GET", "/shopfloor/machines")["gateways"][0]), "chứng thư máy chủ lạ: chờ tin cậy", 90)
    call("POST", f"/shopfloor/machines/gateways/{g['id']}/trust", {"thumbprint": gw0["rejected_certs"][0]["thumbprint"]})
    # Chứng thư tự tạo chưa được máy chủ gán quyền: lỗi nêu dấu vân tay; ERP thấy chứng thư người dùng của bộ thu.
    ea = wait(lambda: (lambda e: e if e and "không nhận chứng thư người dùng" in e else None)(LK()["TA"]["last_error"]), "chứng thư bộ thu tự tạo chưa được phép: máy chủ từ chối, báo rõ", 90)
    uc = wait(lambda: call("GET", "/shopfloor/machines")["gateways"][0]["user_cert"], "ERP thấy chứng thư người dùng bộ thu tự tạo")
    check(uc["thumbprint"] in ea and "ScarletSails Gateway User" in uc["subject"] and uc["not_after"][:4] >= str(datetime.date.today().year + 4), "lỗi nêu đúng dấu vân tay; chứng thư hạn 5 năm")
    der_path = os.path.join(GW["dir"], "pki", "user", "certs", "user.der")
    check(os.path.exists(der_path) and os.path.exists(os.path.join(GW["dir"], "pki", "user", "private", "user.pfx")), "bộ thu lưu phần công khai user.der, khoá riêng user.pfx trên máy bộ thu")
    check(uc["thumbprint"] not in sql(f"select config::text from machine_links where company_id = {cid}"), "khoá riêng, chứng thư không lưu vào cấu hình ERP")
    # ---- Tệp PFX đơn vị cấp: đọc được ngay
    wait(lambda: LK()["TB"]["last_data_at"] and LK()["TB"]["last_error"] is None, "tệp PFX đơn vị cấp: đăng nhập bằng chứng thư, có số liệu", 90)
    SRV["count"] = 130
    wait(lambda: N(LK()["TB"]["qty_today"]) == 30, "đọc bộ đếm qua phiên đăng nhập bằng chứng thư: 100 → 130 đếm 30", 60)
    # ---- Lỗi: sai mật khẩu, thiếu tệp, ẩn danh
    wait(lambda: "Không mở được tệp chứng thư người dùng" in (LK()["TD"]["last_error"] or ""), "sai mật khẩu tệp PFX: báo không mở được tệp, nêu biến môi trường")
    check("T352_WRONG_PASS" in LK()["TD"]["last_error"] and "sai-mat-khau" not in LK()["TD"]["last_error"], "lỗi nêu tên biến, không lộ mật khẩu")
    wait(lambda: "Không thấy tệp chứng thư người dùng" in (LK()["TE"]["last_error"] or ""), "thiếu tệp PFX: báo không thấy tệp")
    wait(lambda: "không nhận đăng nhập ẩn danh" in (LK()["TC"]["last_error"] or ""), "máy chủ chỉ nhận chứng thư: đăng nhập ẩn danh bị báo, nêu cách máy chủ nhận")
    check("bằng chứng thư người dùng" in LK()["TC"]["last_error"], "lỗi ẩn danh nêu máy chủ nhận đăng nhập bằng chứng thư")
    wait(lambda: "không nhận đăng nhập bằng tên, mật khẩu" in (LK()["TF"]["last_error"] or ""), "cấu hình cũ tên / mật khẩu: máy chủ không nhận, báo rõ")
    # ---- Người quản trị máy chủ gán quyền cho chứng thư bộ thu tự tạo
    ALLOW.add(open(der_path, "rb").read())
    wait(lambda: LK()["TA"]["last_error"] is None and LK()["TA"]["last_data_at"], "gán quyền rồi: chứng thư bộ thu tự tạo đăng nhập được", 90)
    SRV["count"] = 175
    wait(lambda: N(LK()["TA"]["qty_today"]) >= 45 and N(LK()["TB"]["qty_today"]) == 75, "hai máy cùng đọc: 130 → 175", 60)
    if len(sys.argv) > 2 and sys.argv[2] == "ui": save(); print(f"UI cid={cid}", flush=True)
    if len(sys.argv) > 2 and sys.argv[2] == "ui":
        try: input()
        except EOFError: pass
    stop()
    for c in S: call("DELETE", f"/shopfloor/machines/links/{S[c]}")
    call("DELETE", f"/shopfloor/machines/gateways/{g['id']}")
    shutil.rmtree(GW["dir"], ignore_errors=True); shutil.rmtree(tmp, ignore_errors=True)
    print("XONG")
    sys.stdout.flush(); os._exit(0)
elif step == "clean":
    cid = st.get("cid")
    if cid:
        print(sql(f"delete from machine_links where company_id = {cid}; delete from machine_gateways where company_id = {cid}; delete from shopfloor_stations where company_id = {cid}; "
                  + "".join(f"delete from {t} where company_id = {cid}; " for t in ("work_centers", "audit_log"))
                  + f"delete from companies where id = {cid}"))
    print(sql("select count(*) from companies"))
    if sql("select count(*) from companies where code = 'T352'") == "0" and os.path.exists(SP):
        os.remove(SP)

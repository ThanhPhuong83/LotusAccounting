# Máy chủ SMTP tối giản để thử: nhận thư, ghi mỗi thư một tệp .eml, không gửi đi đâu.
import os, socket, sys, threading
OUT = sys.argv[1]
PORT = int(sys.argv[2]) if len(sys.argv) > 2 else 2525

def handle(c):
    f = c.makefile("rb")
    send = lambda s: c.sendall((s + "\r\n").encode())
    send("220 sink ready")
    frm, rcpt = None, []
    while True:
        line = f.readline()
        if not line:
            break
        cmd = line.decode("latin-1").strip()
        up = cmd.upper()
        if up.startswith("EHLO") or up.startswith("HELO"):
            send("250-sink\r\n250 8BITMIME" if up.startswith("EHLO") else "250 sink")
        elif up.startswith("MAIL FROM"):
            frm = cmd[10:]; rcpt = []; send("250 ok")
        elif up.startswith("RCPT TO"):
            rcpt.append(cmd[8:]); send("250 ok")
        elif up == "DATA":
            send("354 end with .")
            data = []
            while True:
                l = f.readline()
                if l in (b".\r\n", b".\n", b""):
                    break
                data.append(l[1:] if l.startswith(b"..") else l)
            n = len(os.listdir(OUT)) + 1
            with open(os.path.join(OUT, f"{n:03}.eml"), "wb") as w:
                w.write(f"X-From: {frm}\r\nX-To: {','.join(rcpt)}\r\n".encode() + b"".join(data))
            send("250 queued")
        elif up == "QUIT":
            send("221 bye"); break
        else:
            send("250 ok")
    c.close()

s = socket.socket(); s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
s.bind(("127.0.0.1", PORT)); s.listen(5)
print("listening", PORT, flush=True)
while True:
    c, _ = s.accept()
    threading.Thread(target=handle, args=(c,), daemon=True).start()

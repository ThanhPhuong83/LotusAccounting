"""Lệnh claude giả cho t303 (chạy qua fake_cli.cmd): --version / --help như thật, còn lại đọc tin nhắn từ stdin và trả JSON như claude -p.
Ghi tham số, chỉ dẫn, tin nhắn vào tệp FAKE_CLI_LOG. Câu có "lỗi đăng nhập" → báo chưa đăng nhập; "danh mục tài khoản" → xin công cụ find_accounts; "lặp" → xin lại mãi
công cụ đó; "chạy chậm" → ngủ 25 giây rồi ghi <log>.slow (bị dừng giữa chừng thì không có tệp); có ảnh → trả nội dung tệp <log>.scan; còn lại trả OK."""
import json, os, sys, time

sys.stdin.reconfigure(encoding="utf-8")
sys.stdout.reconfigure(encoding="utf-8")
a = sys.argv[1:]
if "--version" in a:
    print("9.9.9 (Claude Code)"); sys.exit(0)
if "--help" in a:
    print("  --safe-mode  Start with all customizations disabled"); sys.exit(0)
log = os.environ["FAKE_CLI_LOG"]
raw = sys.stdin.read()
system = open(a[a.index("--system-prompt-file") + 1], encoding="utf-8").read()
image = "stream-json" in a
text = json.loads(raw)["message"]["content"][-1]["text"] if image else raw
with open(log, "a", encoding="utf-8") as f:
    f.write(json.dumps({"args": a, "system": system, "text": text, "image": len(json.loads(raw)["message"]["content"][0]["source"]["data"]) if image else 0, "cwd": os.listdir(".")}, ensure_ascii=False) + "\n")


def out(result, err=False):
    r = {"type": "result", "subtype": "success", "is_error": err, "result": result,
         "usage": {"input_tokens": 10, "cache_creation_input_tokens": 40, "cache_read_input_tokens": 1000, "output_tokens": 7}}
    if image:
        print(json.dumps({"type": "system"}))
    print(json.dumps(r, ensure_ascii=False))
    sys.exit(1 if err else 0)


ask = '```json\n{"tool": "find_accounts", "input": {"query": "131"}}\n```'
q = text.rsplit("Người dùng: ", 1)[-1]
if image:
    out(open(log + ".scan", encoding="utf-8").read())
if "lỗi đăng nhập" in text:
    out("Invalid API key · Please run /login", True)
if "chạy chậm" in q:
    time.sleep(25)
    open(log + ".slow", "w").close()
    out('{"answer": "Xong chậm"}')
if "Không gọi công cụ nữa" in text:
    out('{"answer": "Buộc phải trả lời."}')
if "lặp" in q:
    out(ask)
if "[Kết quả công cụ find_accounts]" in q:
    out(json.dumps({"answer": "Đã tra xong: " + str(q.count('"code"') or q.count("131"))}, ensure_ascii=False))
if "danh mục tài khoản" in q:
    out(ask)
out("OK" if "Chỉ trả về duy nhất" not in system else '{"answer": "OK"}')

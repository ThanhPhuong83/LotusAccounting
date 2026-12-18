// ================================================================ Thước đo điện tử ở trạm
// Hai cách nối thước đo (thước cặp, panme, đồng hồ so) với máy tính bảng cạnh máy:
// - Thước / bộ chuyển kiểu bàn phím (USB HID): thước "gõ" số rồi Enter vào ô đang chọn — hộp đo tự sang ô kế (không cần gì ở đây).
// - Thước / bộ chuyển cổng nối tiếp (RS-232, cổng COM ảo qua USB): đọc qua Web Serial (Chrome, Edge trên máy tính; trang mở qua https hoặc localhost).
//   Mỗi dòng thước gửi (kết thúc bằng CR hoặc LF) lấy số cuối dòng: "01A+00012.345" → 12,345; "-0.012 mm" → -0,012.
// Thông số cổng (tốc độ, bit dữ liệu, chẵn lẻ, bit dừng) theo tài liệu thước / bộ chuyển, nhớ trên máy. Cổng đã cho phép được nối lại không cần hỏi.

export type GaugeCfg = { baud: number; dataBits: 7 | 8; parity: 'none' | 'even' | 'odd'; stopBits: 1 | 2 };
export type GaugeState = 'off' | 'on' | 'error';
export const BAUDS = [1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200];
const KEY = 'xg.gauge';
const DEF: GaugeCfg = { baud: 9600, dataBits: 8, parity: 'none', stopBits: 1 };

/* Kiểu tối thiểu của Web Serial (chưa có trong thư viện kiểu của TypeScript). */
type SerialPortLike = {
  open(o: { baudRate: number; dataBits: number; parity: string; stopBits: number }): Promise<void>;
  close(): Promise<void>;
  readable: ReadableStream<Uint8Array> | null;
};
type SerialLike = {
  requestPort(): Promise<SerialPortLike>;
  getPorts(): Promise<SerialPortLike[]>;
  addEventListener(t: 'disconnect', f: (e: Event & { target: unknown }) => void): void;
};
const serial = (): SerialLike | null => (typeof navigator !== 'undefined' && 'serial' in navigator ? (navigator as unknown as { serial: SerialLike }).serial : null);

export const gaugeSupported = () => serial() != null;
export function loadGaugeCfg(): GaugeCfg {
  try { return { ...DEF, ...JSON.parse(localStorage.getItem(KEY) ?? '{}') }; } catch { return DEF; }
}
export const saveGaugeCfg = (c: GaugeCfg) => localStorage.setItem(KEY, JSON.stringify(c));

/** Số đọc được từ một dòng thước gửi: số cuối dòng (bỏ đầu dòng kiểu 01A, đơn vị đo); dấu phẩy thập phân khi dòng không có dấu chấm. */
export function parseReading(line: string): number | null {
  const t = line.includes('.') ? line : line.replace(',', '.');
  const m = t.match(/[-+]?\d+(?:\.\d+)?/g);
  if (!m) return null;
  const v = Number(m[m.length - 1]);
  return Number.isFinite(v) ? v : null;
}

type Reading = (value: number | null, raw: string) => void;
let port: SerialPortLike | null = null;
let reader: ReadableStreamDefaultReader<Uint8Array> | null = null;
let pumping: Promise<void> | null = null;
let state: GaugeState = 'off';
let lastError = '';
const readings = new Set<Reading>();
const watchers = new Set<() => void>();
const setState = (s: GaugeState, e = '') => { state = s; lastError = e; watchers.forEach((f) => f()); };

export const gaugeState = () => ({ state, error: lastError });
/** Nghe số thước gửi; trả hàm bỏ nghe. */
export function onReading(f: Reading) { readings.add(f); return () => { readings.delete(f); }; }
/** Theo dõi trạng thái nối; trả hàm bỏ theo dõi. */
export function onGaugeState(f: () => void) { watchers.add(f); return () => { watchers.delete(f); }; }

let hooked = false;
/** Nối thước: ask = true thì trình duyệt hỏi chọn cổng; false thì nối lại cổng đã cho phép (nếu chỉ có một). */
let connecting: Promise<boolean> | null = null;
export function connectGauge(ask: boolean): Promise<boolean> {
  // Một lần nối tại một thời điểm (hộp đo mở hai lần liền, bấm Nối thước khi đang tự nối lại).
  if (!connecting) connecting = doConnect(ask).finally(() => { connecting = null; });
  return connecting;
}

async function doConnect(ask: boolean): Promise<boolean> {
  const s = serial();
  if (!s || port) return port != null;
  if (!hooked) { hooked = true; s.addEventListener('disconnect', (e) => { if (e.target === port) { port = null; setState('error', 'Thước đã rút khỏi máy.'); } }); }
  let p: SerialPortLike | undefined;
  try {
    if (ask) p = await s.requestPort();
    else { const all = await s.getPorts(); if (all.length !== 1) return false; p = all[0]; }
  } catch { return false; } // người dùng bỏ chọn cổng
  const c = loadGaugeCfg();
  try { await p.open({ baudRate: c.baud, dataBits: c.dataBits, parity: c.parity, stopBits: c.stopBits }); } catch (e) {
    setState('error', `Không mở được cổng: ${(e as Error).message}. Cổng đang dùng ở chương trình khác, hoặc thông số cổng sai.`);
    return false;
  }
  port = p; setState('on');
  pumping = pump(p);
  return true;
}

export async function disconnectGauge() {
  const p = port; port = null;
  setState('off');
  // Đang đọc thì huỷ lượt đọc — vòng đọc tự đóng cổng khi thoát; không đọc thì đóng ngay.
  if (reader) { try { await reader.cancel(); } catch { /* đã huỷ */ } await pumping; } else { try { await p?.close(); } catch { /* đã đóng */ } }
}

async function pump(p: SerialPortLike) {
  const dec = new TextDecoder();
  let buf = '';
  while (port === p && p.readable) {
    reader = p.readable.getReader();
    try {
      for (;;) {
        const { value, done } = await reader.read();
        if (done) break;
        buf += dec.decode(value, { stream: true });
        let i: number;
        while ((i = buf.search(/[\r\n]/)) >= 0) {
          const line = buf.slice(0, i).trim(); buf = buf.slice(i + 1);
          if (line) { const v = parseReading(line); readings.forEach((f) => f(v, line)); }
        }
        if (buf.length > 200) buf = buf.slice(-200);
      }
    } catch (e) {
      // Lỗi khung, chẵn lẻ (thông số cổng lệch, nhiễu): cổng vẫn đọc tiếp được; lỗi nặng thì cổng hết luồng đọc.
      if (port === p && !p.readable) { port = null; setState('error', `Lỗi đọc thước: ${(e as Error).message}`); }
      buf = '';
    } finally { reader?.releaseLock(); reader = null; }
  }
  if (port === p) { port = null; setState('error', 'Mất kết nối với thước.'); }
  try { await p.close(); } catch { /* đã đóng */ }
}

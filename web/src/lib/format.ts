const moneyFmt = new Map<number, Intl.NumberFormat>();

/** Số tiền kiểu Việt Nam: 1.234.567 — số lẻ dùng dấu phẩy. */
export function fmtMoney(v: unknown, decimals = 0): string {
  if (v === null || v === undefined || v === '') return '';
  const n = typeof v === 'number' ? v : Number(v);
  if (!Number.isFinite(n)) return '';
  let f = moneyFmt.get(decimals);
  if (!f) {
    f = new Intl.NumberFormat('vi-VN', { minimumFractionDigits: 0, maximumFractionDigits: decimals });
    moneyFmt.set(decimals, f);
  }
  return f.format(n);
}

/** Đọc số gõ tay: "1.234.567" hoặc "1.234,5" hoặc "1234.5" (một dấu chấm có 1–2 số sau coi là thập phân). */
export function parseMoney(text: string): number | null {
  const t = text.trim().replace(/\s/g, '');
  if (!t) return null;
  let s = t;
  if (s.includes(',')) s = s.replace(/\./g, '').replace(',', '.');
  else if (!/^-?\d+\.\d{1,2}$/.test(s)) s = s.replace(/\./g, ''); // "1234.5" giữ nguyên là số thập phân
  const n = Number(s);
  return Number.isFinite(n) ? n : null;
}

/** ISO yyyy-MM-dd(…) → dd/MM/yyyy */
export function fmtDate(v: unknown): string {
  if (!v) return '';
  const s = String(v);
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(s);
  return m ? `${m[3]}/${m[2]}/${m[1]}` : s;
}

export function fmtDateTime(v: unknown): string {
  if (!v) return '';
  const d = new Date(String(v));
  if (Number.isNaN(d.getTime())) return String(v);
  const p = (n: number) => String(n).padStart(2, '0');
  return `${p(d.getDate())}/${p(d.getMonth() + 1)}/${d.getFullYear()} ${p(d.getHours())}:${p(d.getMinutes())}`;
}

/** dd/MM/yyyy (cho phép d/M/yy, ddMMyyyy) → yyyy-MM-dd hoặc null. */
export function parseDateVN(text: string): string | null {
  const t = text.trim();
  if (!t) return null;
  let d: number, m: number, y: number;
  const parts = t.split(/[/.\-\s]+/);
  if (parts.length === 3) {
    [d, m, y] = parts.map(Number);
  } else if (/^\d{8}$/.test(t)) {
    d = +t.slice(0, 2); m = +t.slice(2, 4); y = +t.slice(4);
  } else if (/^\d{6}$/.test(t)) {
    d = +t.slice(0, 2); m = +t.slice(2, 4); y = +t.slice(4);
  } else return null;
  if (y < 100) y += 2000;
  const dt = new Date(Date.UTC(y, m - 1, d));
  if (dt.getUTCFullYear() !== y || dt.getUTCMonth() !== m - 1 || dt.getUTCDate() !== d) return null;
  return dt.toISOString().slice(0, 10);
}

export function isoToday(): string {
  const d = new Date();
  const p = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${p(d.getMonth() + 1)}-${p(d.getDate())}`;
}

export function isoMonthStart(iso = isoToday()) {
  return iso.slice(0, 8) + '01';
}

export function isoYearStart(iso = isoToday()) {
  return iso.slice(0, 4) + '-01-01';
}

export function isoMonthEnd(iso = isoToday()) {
  const [y, m] = iso.split('-').map(Number);
  const d = new Date(Date.UTC(y, m, 0));
  return d.toISOString().slice(0, 10);
}

/** Bỏ dấu + chữ thường để tìm kiếm tiếng Việt. */
export function plain(s: unknown): string {
  return String(s ?? '')
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .replace(/đ/g, 'd')
    .replace(/Đ/g, 'D')
    .toLowerCase();
}

export const VOUCHER_STATUS: Record<string, string> = { draft: 'Nháp', posted: 'Đã ghi sổ' };

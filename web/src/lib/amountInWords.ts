const DIGITS = ['không', 'một', 'hai', 'ba', 'bốn', 'năm', 'sáu', 'bảy', 'tám', 'chín'];
const UNITS = ['', ' nghìn', ' triệu', ' tỷ', ' nghìn tỷ', ' triệu tỷ'];

function readTriple(n: number, full: boolean): string {
  const h = Math.floor(n / 100);
  const t = Math.floor((n % 100) / 10);
  const u = n % 10;
  const out: string[] = [];
  if (full || h > 0) out.push(DIGITS[h] + ' trăm');
  if (t > 1) {
    out.push(DIGITS[t] + ' mươi');
    if (u === 1) out.push('mốt');
    else if (u === 4) out.push('tư');
    else if (u === 5) out.push('lăm');
    else if (u > 0) out.push(DIGITS[u]);
  } else if (t === 1) {
    out.push('mười');
    if (u === 5) out.push('lăm');
    else if (u > 0) out.push(DIGITS[u]);
  } else if (u > 0) {
    if (full || h > 0) out.push('linh');
    out.push(DIGITS[u]);
  }
  return out.join(' ');
}

/** Đọc số nguyên thành chữ tiếng Việt: 1250000 → "Một triệu hai trăm năm mươi nghìn". */
export function numberToWords(value: number): string {
  let n = Math.round(Math.abs(value));
  if (n === 0) return 'Không';
  const groups: number[] = [];
  while (n > 0) {
    groups.push(n % 1000);
    n = Math.floor(n / 1000);
  }
  const parts: string[] = [];
  for (let i = groups.length - 1; i >= 0; i--) {
    const g = groups[i];
    if (g === 0) continue;
    const full = i < groups.length - 1; // nhóm không đứng đầu thì đọc đủ "không trăm"
    parts.push(readTriple(g, full) + UNITS[i]);
  }
  const s = parts.join(' ').replace(/\s+/g, ' ').trim();
  return (value < 0 ? 'Âm ' : '') + s.charAt(0).toUpperCase() + s.slice(1);
}

const CURRENCY_WORD: Record<string, [string, string]> = {
  VND: ['đồng', ''],
  USD: ['đô la Mỹ', 'xen'],
  EUR: ['euro', 'xen'],
};

/** "Một triệu đồng chẵn." / "Một trăm đô la Mỹ và năm mươi xen." */
export function amountInWords(value: number, currency = 'VND'): string {
  const [main, sub] = CURRENCY_WORD[currency] ?? [currency, ''];
  const whole = Math.trunc(Math.abs(value));
  const cents = Math.round((Math.abs(value) - whole) * 100);
  let s = numberToWords(value < 0 ? -whole : whole) + ' ' + main;
  if (cents > 0 && sub) s += ' và ' + numberToWords(cents).toLowerCase() + ' ' + sub;
  else if (currency === 'VND') s += ' chẵn';
  return s + '.';
}

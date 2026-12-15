// Kiểm tra hướng dẫn chuẩn theo màn hình (web/src/guides/*.ts): mã màn có trong registry, liên kết [[mã]] trỏ màn có thật,
// có mục "# Màn này dùng để làm gì", không chứa ký tự backtick / ${ (chuỗi mẫu JS). In độ phủ theo phân hệ.
// Chạy: node tests/guides-check.mjs   (Node ≥ 23.6 — tự bỏ kiểu TypeScript khi import .ts)
import { readFileSync, readdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const reg = readFileSync(join(root, 'web/src/screens/registry.tsx'), 'utf8');
const flows = readFileSync(join(root, 'web/src/screens/ProcessFlow.tsx'), 'utf8');

const screens = new Map();   // mã → phân hệ
for (const m of reg.matchAll(/key: '([a-z0-9/-]+)', title: '[^']*', module: '([a-z]+)'/g)) screens.set(m[1], m[2]);
const modules = [...reg.matchAll(/\{ key: '([a-z]+)', title: '[^']*', icon:/g)].map((m) => m[1]);
// Sơ đồ quy trình đầu mỗi phân hệ: `${m}/flow` cho mỗi khoá của FLOWS (trừ overview đã khai riêng).
const flowBlock = flows.slice(flows.indexOf('export const FLOWS'));
for (const m of flowBlock.matchAll(/^\s{2}([a-z]+): \{/gm)) if (!screens.has(`${m[1]}/flow`)) screens.set(`${m[1]}/flow`, m[1]);
// Nhóm báo cáo theo phân hệ ở Trung tâm báo cáo.
for (const m of modules) if (m !== 'fav' && m !== 'report') screens.set(`report/group/${m}`, 'report');

const dir = join(root, 'web/src/guides');
const errs = [];
const have = new Set();
for (const f of readdirSync(dir).filter((x) => x.endsWith('.ts') && x !== 'index.ts')) {
  const src = readFileSync(join(dir, f), 'utf8');
  const g = (await import(pathToFileURL(join(dir, f)).href)).default;
  const prefix = f.replace(/\.ts$/, '');
  for (const [key, body] of Object.entries(g)) {
    have.add(key);
    if (!screens.has(key)) errs.push(`${f}: màn "${key}" không có trong registry`);
    if (key.split('/')[0] !== prefix) errs.push(`${f}: "${key}" phải nằm ở tệp ${key.split('/')[0]}.ts`);
    if (!body.includes('# Màn này dùng để làm gì')) errs.push(`${key}: thiếu mục "# Màn này dùng để làm gì"`);
    for (const l of body.matchAll(/\[\[([a-z0-9/-]+)(?:\|[^\]]+)?\]\]/g)) if (!screens.has(l[1])) errs.push(`${key}: liên kết [[${l[1]}]] không trỏ màn nào`);
    if (/\[\[(?![a-z0-9/-]+(?:\|[^\]]+)?\]\])/.test(body)) errs.push(`${key}: liên kết [[...]] sai cú pháp`);
    const words = body.split(/\s+/).length;
    if (words < 60) errs.push(`${key}: quá ngắn (${words} chữ)`);
  }
  if (/\$\{/.test(src)) errs.push(`${f}: có "\${" — không dùng biểu thức trong chuỗi hướng dẫn`);
}

const byMod = new Map();
for (const [k, m] of screens) {
  const x = byMod.get(m) ?? { n: 0, done: 0 };
  x.n++; if (have.has(k)) x.done++;
  byMod.set(m, x);
}
let n = 0, done = 0;
for (const [m, x] of [...byMod].sort()) { console.log(`${m.padEnd(10)} ${String(x.done).padStart(3)} / ${x.n}`); n += x.n; done += x.done; }
console.log(`TỔNG       ${done} / ${n} màn có hướng dẫn chuẩn`);
if (errs.length) { console.log('\nLỖI:\n' + errs.join('\n')); process.exit(1); }
console.log('OK');

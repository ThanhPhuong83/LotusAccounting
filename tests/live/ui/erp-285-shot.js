// Hai lỗi "số ghi khác số đang thấy": (1) sửa giấy báo có / phiếu thu khách trả trước không xoá hạn giao hàng đã đặt ở Tuổi nợ phải thu;
// (2) Trích lập dự phòng ghi theo ngày của lần Tính đang hiện. Lệnh lưu / lập bút toán giả lập trong trình duyệt — KHÔNG ghi dữ liệu.
// Chạy: node erp-285-shot.js
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();

(async () => {
  const id = sql("select max(v.id) from vouchers v where v.company_id = 1 and v.voucher_type = 'BC' and exists(select 1 from voucher_lines l where l.voucher_id = v.id and l.credit_account like '131%')");
  const before = sql(`select updated_at from vouchers where id = ${id}`);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [], saved = [], prov = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const pg = await browser.newPage({ viewport: { width: 1450, height: 900 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    await pg.route(`**/api/vouchers/${id}`, async (r) => {
      if (r.request().method() === 'PUT') { saved.push(r.request().postDataJSON()); return r.fulfill({ json: { id: Number(id) } }); }
      if (r.request().method() !== 'GET') return r.abort();
      const d = await (await r.fetch()).json(); d.header.due_date = '2027-03-31T00:00:00'; return r.fulfill({ json: d });
    });
    await pg.route('**/ar/provision*', (r) => {
      if (r.request().method() === 'POST') { prov.push(r.request().postDataJSON()); return r.fulfill({ json: { id: 1, voucher_no: 'PK-THU' } }); }
      const date = new URL(r.request().url()).searchParams.get('date');
      return r.fulfill({ json: { date: date + 'T00:00:00', account: '2293', required: 500, existing: 0, difference: 500, docs: [] } });
    });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s)); });
    await pg.goto(E + '/#/ar/aging'); await pg.reload(); await pg.waitForTimeout(1500);
    // Mở thẳng phiếu như khi bấm từ báo cáo (drillTo).
    await pg.evaluate((v) => { sessionStorage.setItem('erp.drill.cash/bank-credit', JSON.stringify({ open: Number(v) })); location.hash = '#/cash/bank-credit'; }, id);
    await pg.waitForTimeout(2500);
    await pg.getByRole('button', { name: 'Lưu và ghi sổ' }).click(); await pg.waitForTimeout(1000);
    say(saved.length === 1 && saved[0].due_date === '2027-03-31', `lưu lại phiếu thu Có 131: giữ hạn đã đặt (${saved[0]?.due_date})`);

    await pg.goto(E + '/#/ar/provision'); await pg.reload(); await pg.waitForTimeout(1500);
    const today = await pg.evaluate(() => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; });
    const inp = pg.locator('.toolbar .tb-field', { hasText: 'Đến ngày' }).locator('input').first();
    const type = await inp.getAttribute('type');
    await inp.fill(type === 'date' ? '2025-12-31' : '31/12/2025'); await inp.press('Tab'); await pg.waitForTimeout(300);
    await pg.getByRole('button', { name: 'Lập bút toán trích lập' }).click(); await pg.waitForTimeout(400);
    await pg.locator('[role=dialog]').last().getByRole('button', { name: 'Trích lập', exact: true }).click(); await pg.waitForTimeout(600);
    say(prov[0]?.date === today, `đổi ngày chưa bấm Tính: bút toán theo ngày của lần Tính đang hiện (${prov[0]?.date})`);
    say(errs.length === 0, 'không lỗi trang' + (errs.length ? ': ' + errs.join(' | ') : ''));
    say(sql(`select updated_at from vouchers where id = ${id}`) === before, 'không ghi gì vào chứng từ thật');
  } catch (e) { console.log('BAD lỗi: ' + e.message); ok = false; }
  await browser.close();
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();

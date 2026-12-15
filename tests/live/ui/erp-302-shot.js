// Tổng hợp (TODO đợt 9): B01 mở màn mặc định Đến ngày = cuối tháng trước (không 31/12 năm nay); báo cáo số dư TK tách dư Nợ / dư Có 131 theo đối tượng.
// Chạy sau `KEEP=1 python tests/live/t295.py run` (đơn vị T295), trước clean. Tham số: <company_id> <thư mục ảnh>. API=http://localhost:5191 để chạy với API khác cổng của web.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = process.env.WEB || 'http://localhost:5180';
const sql = (q) => execFileSync('C:/Program Files/PostgreSQL/17/bin/psql.exe', ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const pg = await (await browser.newContext({ viewport: { width: 1500, height: 900 } })).newPage();
    pg.on('pageerror', (e) => errs.push(e.message));
    if (process.env.API) await pg.route('**/api/**', async (r) => {
      try { await r.fulfill({ response: await r.fetch({ url: r.request().url().replace(E, process.env.API) }) }); } catch { await r.abort().catch(() => {}); }
    });
    const shot = (n) => (dir ? pg.screenshot({ path: `${dir}/302-${n}.png` }) : null);
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const go = async (k) => { await pg.goto(E + '/#/' + k); await pg.reload(); await pg.waitForTimeout(2500); };
    const grid = () => pg.locator('table').first().innerText();

    await go('gl/fs-b01'); await shot('b01');
    const d = new Date(); const end = new Date(d.getFullYear(), d.getMonth(), 0);
    const want = `${String(end.getDate()).padStart(2, '0')}/${String(end.getMonth() + 1).padStart(2, '0')}/${end.getFullYear()}`;
    const head = await pg.locator('.toolbar, .report-params').first().innerHTML().catch(() => '');
    const iso = `${end.getFullYear()}-${String(end.getMonth() + 1).padStart(2, '0')}-${String(end.getDate()).padStart(2, '0')}`;
    say(head.includes(iso) || head.includes(want) || (await pg.locator('body').innerText()).includes(want), `B01 mặc định đến ngày ${want}`);

    await go('gl/account-balances');
    const acc = pg.locator('.toolbar input').filter({ hasNot: pg.locator('[type=date]') });
    await pg.getByRole('button', { name: 'Xem', exact: true }).click().catch(() => {}); await pg.waitForTimeout(2000); await shot('so-du-tk');
    const row = await pg.locator('tr', { hasText: 'Phải thu của khách hàng' }).first().innerText().catch(() => '');
    say(row.includes('100.000') && row.includes('50.000'), `số dư TK 131: dư Nợ 100.000, dư Có 50.000 (${row.replace(/\s+/g, ' ')})`);
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();

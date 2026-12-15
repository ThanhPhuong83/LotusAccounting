// Thuế (TODO đợt 7): thuế tài nguyên hiện hạn nộp đã lùi ngày nghỉ, sửa tờ khai có cột Vụ việc; hoá đơn phải thanh toán không dùng tiền mặt
// kê dòng thuế trên phiếu chi, cột Cùng ngày, cùng người bán.
// Chạy sau `KEEP=1 python tests/live/t293.py run` (đơn vị T293), trước clean. Tham số: <company_id> <thư mục ảnh>. API=http://localhost:5191 để chạy với API khác cổng của web.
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
    const shot = (n) => (dir ? pg.screenshot({ path: `${dir}/300-${n}.png` }) : null);
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    const go = async (k) => { await pg.goto(E + '/#/' + k); await pg.reload(); await pg.waitForTimeout(2500); };
    const grid = () => pg.locator('table').first().innerText();

    await go('tax/resource'); await shot('tai-nguyen');
    say((await grid()).includes('22/06/2026'), 'thuế tài nguyên tháng 5/2026: hạn 22/06/2026 (20/06 thứ bảy)');
    await pg.locator('tr', { hasText: '05/2026' }).first().click({ button: 'right' }).catch(() => {}); await pg.waitForTimeout(500);
    await pg.locator('text=Sửa').first().click().catch(() => {}); await pg.waitForTimeout(1500); await shot('tai-nguyen-sua');
    const dlg = pg.locator('.dialog, [role=dialog]').last();
    const txt = await dlg.innerText().catch(() => '');
    say(txt.includes('Vụ việc') && /VV1/.test(await dlg.innerHTML().catch(() => '')), 'sửa tờ khai: cột Vụ việc, giữ VV1');
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(500);

    await go('tax/noncash');
    const dates = pg.locator('input[type=date]');
    await dates.nth(0).fill('2026-03-01'); await dates.nth(1).fill('2026-03-31');
    const money = pg.locator('.tb-field', { hasText: 'đồng' }).locator('input').first();
    await money.fill('5.000.000').catch(() => {});
    await pg.getByRole('button', { name: 'Xem', exact: true }).click().catch(() => {}); await pg.waitForTimeout(2000); await shot('khong-tien-mat');
    const g = await grid();
    say(g.includes('Cùng ngày, cùng người bán') && g.includes('6.600.000') && g.includes('NCC N1'), 'không dùng tiền mặt: phiếu chi kê, cộng cùng ngày 6.600.000');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();

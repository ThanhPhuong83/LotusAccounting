// Ảnh + kiểm tra Sổ TSCĐ S21-DN và nút In thẻ TSCĐ (sau `python tests/live/t142.py run`, trước clean): màn Sổ TSCĐ năm 2026 có dòng nhóm
// + TS1/TS2, cột ghi giảm của TS2; danh mục TSCĐ chọn TS1 → In thẻ TSCĐ tải PDF (200, application/pdf). Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-142';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const p = await ctx.newPage();
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);

  await p.goto(E + '/#/assets/register'); await p.waitForTimeout(1200);
  await p.fill('.report-params input[type=number]', '2026');
  await p.getByRole('button', { name: /Xem/ }).click(); await p.waitForTimeout(1500);
  const txt = (await p.locator('.dg-table tbody').innerText()).replace(/\s+/g, ' ');
  say(txt.includes('Nhóm: May moc') && txt.includes('Nhóm: Thiet bi VP'), 'có dòng nhóm May moc, Thiet bi VP');
  say(txt.includes('May cat') && txt.includes('15.000.000') && txt.includes('4.000.000'), 'TS1: nguyên giá 15tr, khấu hao năm 4tr');
  say(/GG\d+/.test(txt) && txt.includes('Ghi giảm TSCĐ TS2'), 'TS2: chứng từ và lý do ghi giảm');
  await p.screenshot({ path: `erp/${name}-register.png` });

  await p.goto(E + '/#/assets/fixed'); await p.waitForTimeout(1800);
  await p.locator('.dg-table tbody tr', { hasText: 'May cat' }).first().click(); await p.waitForTimeout(300);
  const [res] = await Promise.all([
    p.waitForResponse((r) => r.url().includes('/card-pdf'), { timeout: 15000 }),
    p.getByRole('button', { name: /In thẻ TSCĐ/ }).click(),
  ]);
  const ct = (await res.allHeaders())['content-type'] ?? '';
  say(res.status() === 200 && ct.includes('pdf'), `In thẻ TSCĐ tải PDF (${res.status()}, ${ct})`);
  await p.waitForTimeout(800);
  await p.screenshot({ path: `erp/${name}-catalog.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

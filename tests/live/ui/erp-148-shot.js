// Ảnh + kiểm tra sổ theo dõi TSCĐ, CCDC tại nơi sử dụng S22-DN (sau `python tests/live/t148.py run`, trước clean): năm hiện tại 4 bộ phận
// (Kho, Van phong, Xuong, chưa ghi bộ phận); chọn Van phong → khung dưới: dòng bộ phận + 3 dòng (ghi tăng TS2, CC1; ghi giảm TS2); lọc CCDC → 1 bộ phận.
// Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-148';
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
  const top = p.locator('.split-top .dg-table tbody tr');
  const bottom = p.locator('.split-bottom .dg-table tbody tr');
  await p.goto(E + '/#/assets/usage'); await p.waitForTimeout(1800);
  const depts = await top.allInnerTexts();
  say(depts.length === 4 && depts[3].includes('Chưa ghi bộ phận'), `4 bộ phận: ${depts.map((t) => t.split('\t')[0].trim()).join(', ')}`);
  await top.filter({ hasText: 'Van phong' }).first().click(); await p.waitForTimeout(800);
  const lines = (await bottom.allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  say(lines.length === 4 && lines[0].includes('Bộ phận: Van phong') && lines.some((t) => t.includes('TS2 - May tinh') && t.includes('6.000.000'))
    && lines.some((t) => t.includes('CC1 - Ban ghe') && t.includes('CCDC')), `Van phong: ${lines.length} dòng`);
  await p.screenshot({ path: `erp/${name}.png` });
  await p.locator('.report-params select').selectOption('tool');
  await p.getByRole('button', { name: 'Xem', exact: true }).click(); await p.waitForTimeout(1500);
  say((await top.count()) === 1 && (await top.first().innerText()).includes('Van phong'), 'lọc CCDC: 1 bộ phận');
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

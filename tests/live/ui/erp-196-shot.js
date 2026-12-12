// Kiểm tra việc cần làm dịch vụ sau bán + màn phiếu dịch vụ (sau `python tests/live/t196.py run`, trước clean): Việc cần làm có phiếu quá hạn / kỳ bảo trì /
// hợp đồng sắp hết hạn (bấm sang đúng màn); Phiếu dịch vụ lọc "Quá hạn xử lý" còn 1 phiếu, nút In phiếu mở PDF.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-196';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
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

  // 1) Việc cần làm.
  await p.goto(E + '/#/overview/todo'); await p.waitForTimeout(1800);
  const body = (await p.locator('body').innerText()).replace(/\s+/g, ' ');
  say(body.includes('phiếu dịch vụ quá hạn xử lý') && body.includes('kỳ bảo trì quá hạn') && body.includes('hợp đồng dịch vụ hết hạn'), 'việc cần làm dịch vụ sau bán');
  await p.screenshot({ path: `erp/${name}-todo.png` });
  await p.locator('a', { hasText: 'kỳ bảo trì quá hạn' }).first().click(); await p.waitForTimeout(1500);
  say(p.url().includes('sales/maintenance-schedule'), 'bấm việc kỳ bảo trì → Lịch bảo trì');

  // 2) Phiếu dịch vụ: lọc quá hạn, in.
  await p.goto(E + '/#/sales/warranty'); await p.waitForTimeout(1500);
  await p.locator('select[aria-label="Lọc trạng thái"]').selectOption('overdue'); await p.waitForTimeout(1200);
  const rows = await p.locator('.split-fill .dg-table tbody tr').allInnerTexts();
  say(rows.length === 1 && rows[0].includes('quá hạn'), `lọc quá hạn xử lý: ${rows.length} phiếu`);
  await p.locator('.split-fill .dg-table tbody tr').first().click();
  const [, res] = await Promise.all([ctx.waitForEvent('page'), p.waitForResponse((r) => /\/warranty-claims\/\d+\/pdf$/.test(r.url())),
    p.locator('.toolbar button', { hasText: 'In phiếu' }).click()]);
  say(res.status() === 200 && (res.headers()['content-type'] ?? '').includes('pdf'), `In phiếu tải bản PDF (${res.status()})`);
  await p.waitForTimeout(500);
  await p.screenshot({ path: `erp/${name}-warranty.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

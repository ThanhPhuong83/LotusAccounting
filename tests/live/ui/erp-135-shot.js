// Ảnh + kiểm tra mã thống kê (sau `python tests/live/t135.py run`, trước clean): danh mục Mã thống kê, form phiếu chi có cột Mã thống kê
// (dòng mang đúng mã), báo cáo Tổng hợp phát sinh theo mã thống kê TK 6. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-135';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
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

  await p.goto(E + '/#/gl/stat-codes'); await p.waitForTimeout(1500);
  const codes = await p.locator('.dg-table tbody tr').count();
  say(codes === 3, `danh mục Mã thống kê: 3 mã (${codes})`);

  await p.goto(E + '/#/cash/payments'); await p.waitForTimeout(1800);
  await p.locator('.dg-table tbody tr', { hasText: '3.000.000' }).first().dblclick(); await p.waitForTimeout(1800);
  const head = (await p.locator('.dlg thead th').allInnerTexts()).join('|');
  say(head.includes('Mã thống kê'), `form phiếu chi có cột Mã thống kê (${head})`);
  await p.screenshot({ path: `erp/${name}-voucher.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);

  await p.goto(E + '/#/gl/summary-stat'); await p.waitForTimeout(1200);
  await p.waitForTimeout(1500);
  const body = await p.locator('.dg-table tbody').innerText().catch(() => '');
  say(body.includes('KENH-ON') && body.includes('(không mã thống kê)'), `báo cáo theo mã thống kê có KENH-ON và dòng không mã (${body.replace(/\s+/g, ' ').slice(0, 160)})`);
  await p.screenshot({ path: `erp/${name}-report.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

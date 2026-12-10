// Ảnh + kiểm tra lưới phân trang phía máy chủ (sổ chi tiết TK 111, bảng kê chứng từ) trên đơn vị 1 (chỉ đọc): cỡ trang 5, sang trang 2,
// lọc diễn giải không dấu, sắp xếp PS Nợ, dòng tổng. Tham số: <tên ảnh>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'server-paging';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const reqs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  p.on('request', (r) => { if (r.url().includes('/api/reports/')) reqs.push(decodeURIComponent(r.url().replace(/^.*\/api/, ''))); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate(() => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = 1; localStorage.setItem('erp.session', JSON.stringify(s));
    localStorage.setItem('erp.grid.ledger.gl/account-ledger', JSON.stringify({ widths: {}, frozen: 0, pageSize: 5 })); });
  await p.reload(); await p.waitForTimeout(1200);
  await p.goto(E + '/#/gl/account-ledger'); await p.waitForTimeout(1500);
  // Chọn TK 1 rồi Xem.
  const pager = async () => (await p.locator('.dg-pager span').first().innerText()).replace(/\s+/g, ' ');
  const combo = p.locator('.tb-field', { hasText: 'Tài khoản' }).locator('input').first();
  await combo.fill('1'); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  await p.locator('button', { hasText: 'Xem' }).first().click(); await p.waitForTimeout(1500);
  const p1 = await pager();
  const first = await p.locator('.dg-table tbody tr').first().innerText();
  console.log('page 1:', p1, '| first row:', first.replace(/\s+/g, ' ').slice(0, 60), p1.includes('1–5') && first.includes('Số dư đầu kỳ') ? 'OK' : 'BAD');
  const tot1 = await p.locator('.dg-total').innerText();
  await p.screenshot({ path: `erp/${name}-1-ledger.png` });
  await p.locator('[aria-label="Trang sau"]').click(); await p.waitForTimeout(1200);
  const p2 = await pager();
  console.log('page 2:', p2, p2.includes('6–6') ? 'OK' : 'BAD');
  console.log('totals same on page 2:', (await p.locator('.dg-total').innerText()) === tot1 ? 'OK' : 'BAD');
  await p.locator('[aria-label="Lọc Diễn giải"]').fill('thu'); await p.waitForTimeout(1500);
  const p3 = await pager();
  const rows = await p.locator('.dg-table tbody tr').allInnerTexts();
  console.log('filter "thu":', p3, rows.length, rows.every((r) => /thu/i.test(r)) ? 'OK' : 'BAD');
  await p.screenshot({ path: `erp/${name}-2-filter.png` });
  await p.locator('[aria-label="Lọc Diễn giải"]').fill(''); await p.waitForTimeout(1200);
  await p.locator('th', { hasText: 'Phát sinh Nợ' }).click(); await p.locator('th', { hasText: 'Phát sinh Nợ' }).click(); await p.waitForTimeout(1500);
  const firstDebit = await p.locator('.dg-table tbody tr').first().innerText();
  console.log('sort debit desc first row:', firstDebit.replace(/\s+/g, ' ').slice(0, 80));
  await p.screenshot({ path: `erp/${name}-3-sort.png` });
  // Bảng kê chứng từ.
  await p.goto(E + '/#/gl/register'); await p.waitForTimeout(2000);
  console.log('register:', await pager());
  await p.screenshot({ path: `erp/${name}-4-register.png` });
  console.log('requests:', reqs.slice(0, 12).join(' | '));
  console.log('errors:', errs.length ? errs.join(' | ') : 'none');
  await browser.close();
})();

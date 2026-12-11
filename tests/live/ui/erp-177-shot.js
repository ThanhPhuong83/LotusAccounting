// Kiểm tra quản lý hoá đơn điện tử (sau `python tests/live/t177.py ui`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-177';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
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

  // 1) Danh mục mẫu số, ký hiệu.
  await p.goto(E + '/#/sales/einvoice-series'); await p.waitForTimeout(1500);
  const g = await p.locator('.dg-table').first().innerText();
  say(g.includes('1C26TAA') && g.includes('1K26TBB') && g.includes('Khong ma - cua hang') && g.includes('Hoá đơn GTGT'), 'danh mục ký hiệu');
  await p.screenshot({ path: `erp/${name}-series.png` });
  // 2) Phát hành: chọn ký hiệu.
  await p.goto(E + '/#/sales/einvoices'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr').first().click(); await p.waitForTimeout(300);
  await p.locator('.toolbar button', { hasText: 'Phát hành' }).first().click(); await p.waitForTimeout(800);
  const sel = p.locator('[data-testid=issue-series]');
  const opts = await sel.locator('option').allInnerTexts();
  say(opts.some((o) => o.startsWith('1C26TAA') && o.includes('(mặc định)')) && opts.some((o) => o.startsWith('1K26TBB')), `ô chọn ký hiệu (${opts.join(' | ')})`);
  say((await sel.locator('option:checked').innerText()).startsWith('1C26TAA'), 'mặc định chọn ký hiệu mặc định');
  await p.screenshot({ path: `erp/${name}-issue.png` });
  await p.locator('.dlg button', { hasText: 'Đóng' }).click(); await p.waitForTimeout(300);
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

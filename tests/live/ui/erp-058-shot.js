const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch();
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1600, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((cid) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = cid; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.goto(E + '/#/inventory/assembly'); await p.reload(); await p.waitForTimeout(2000);
  await p.locator('.dg-body tr, table tbody tr').filter({ hasText: 'Lap 3 may' }).first().click(); await p.waitForTimeout(1200);
  await p.screenshot({ path: 'erp/w59-assembly-list.png' });
  await p.click('button:has-text("Lệnh lắp ráp")'); await p.waitForTimeout(600);
  const combos = p.locator('.dlg input');
  // ô thứ 3 trong hộp thoại là chọn hàng (ngày, kho, hàng)
  const prod = p.locator('.dlg .combo input, .dlg [role=combobox]').nth(1);
  await prod.click(); await p.keyboard.type('MT01'); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  await p.click('.dlg button:has-text("Lấy theo định mức")'); await p.waitForTimeout(1000);
  await p.screenshot({ path: 'erp/w59-assembly-dialog.png' });
  console.log(errs.length ? errs.join('\n') : 'no page errors', await combos.count());
  await browser.close();
})();

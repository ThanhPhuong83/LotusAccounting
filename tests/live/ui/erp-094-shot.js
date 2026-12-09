// Ảnh tính lại tỷ giá ghi sổ khi xoá / huỷ / ghi sổ lùi ngày (ERP-GAPS A1): ghi sổ giấy báo có 07/03 (có phiếu ngoại tệ sau) → hỏi tính lại →
// hộp tính lại có dải "cần tính lại từ ngày"; Thực hiện cuối kỳ 03/2026 có bước Tính lại tỷ giá ghi sổ (chưa xong → tính lại → đã khớp); giao diện tối.
// Chạy t090.py run trước (đơn vị thử T090, để nguyên dữ liệu), xong chạy t090.py clean. Tham số: <tên ảnh> <id đơn vị>.
const { chromium } = require('playwright');
(async () => {
  const name = process.argv[2] || 'fx-book-dirty';
  const cid = Number(process.argv[3]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  const p = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  const E = 'http://localhost:5180';
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

  const toggleBc = async (label) => {
    await p.goto(E + '/#/cash/bank-credit'); await p.reload(); await p.waitForTimeout(1500);
    await p.locator('tr', { hasText: 'BC26030004' }).first().click(); await p.waitForTimeout(400);
    await p.locator('.toolbar button', { hasText: label }).first().click();
    await p.waitForSelector('.dlg .dlg-title:text("Tỷ giá ghi sổ")', { timeout: 10000 }); await p.waitForTimeout(400);
  };
  const periodEnd = async () => {
    await p.goto(E + '/#/gl/period-end'); await p.reload(); await p.waitForTimeout(1200);
    await p.locator('.toolbar select').nth(1).selectOption('2026'); await p.waitForTimeout(300);
    await p.locator('.toolbar select').nth(0).selectOption('3'); await p.waitForTimeout(1200);
  };

  // 1) Ghi sổ BC 07/03 (nháp) → số dư USD trước các phiếu chi sau đó đổi → hỏi tính lại.
  await toggleBc('Ghi sổ');
  await p.screenshot({ path: `erp/${name}-1-prompt.png` });
  console.log('prompt:', (await p.locator('.dlg .confirm-text').innerText()).replace(/\s+/g, ' '));
  await p.locator('.dlg button', { hasText: 'Xem trước' }).click();
  await p.waitForSelector('.dlg .plain-table', { timeout: 15000 }); await p.waitForTimeout(600);
  await p.screenshot({ path: `erp/${name}-2-preview.png` });
  console.log('banner:', (await p.locator('.dlg .check-strip').innerText()).replace(/\s+/g, ' '), '| rows:', await p.locator('.dlg .plain-table tbody tr').count());
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 2) Thực hiện cuối kỳ tháng 03/2026: bước tỷ giá ghi sổ chưa xong → tính lại → đã khớp.
  await periodEnd();
  const step = p.locator('.pe-step', { hasText: 'Tính lại tỷ giá ghi sổ' });
  await step.scrollIntoViewIfNeeded();
  await p.screenshot({ path: `erp/${name}-3-period-end.png` });
  console.log('step:', (await step.locator('.pe-state').innerText()).replace(/\s+/g, ' '));
  await step.locator('button', { hasText: 'Tính lại' }).click();
  await p.waitForSelector('.dlg .plain-table', { timeout: 15000 }); await p.waitForTimeout(400);
  await p.locator('.dlg-foot button.btn-primary').click();
  await p.locator('.dlg-foot button.btn-primary', { hasText: 'Tính lại' }).last().click();   // hộp xác nhận
  await p.waitForSelector('.dlg .check-strip.ok', { timeout: 15000 }); await p.waitForTimeout(600);
  await p.screenshot({ path: `erp/${name}-4-done.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(1000);
  await step.scrollIntoViewIfNeeded();
  await p.screenshot({ path: `erp/${name}-5-ok.png` });
  console.log('step after:', (await step.locator('.pe-state').innerText()).replace(/\s+/g, ' '));

  // 3) Giao diện tối: bỏ ghi sổ lại → để sau → bước cuối kỳ báo cần tính lại.
  await p.evaluate(() => localStorage.setItem('erp-theme', 'dark'));
  await toggleBc('Bỏ ghi sổ');
  await p.locator('.dlg button', { hasText: 'Để sau' }).click(); await p.waitForTimeout(300);
  await periodEnd();
  await step.scrollIntoViewIfNeeded();
  await p.screenshot({ path: `erp/${name}-6-dark.png` });
  await p.evaluate(() => localStorage.setItem('erp-theme', 'light'));
  console.log(errs.length ? errs.join('\n') : 'no page errors');
  await browser.close();
})();

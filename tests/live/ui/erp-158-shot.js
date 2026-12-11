// Ảnh + kiểm tra Nhận hoá đơn (sau `python tests/live/t158.py run`, trước clean): tab Chờ hoá đơn (1 hoá đơn mua), hộp thoại nhận (2 thuế suất mặc định theo mặt hàng),
// nhận → tab Đã nhận; form hoá đơn mua đã nhận hiện số hoá đơn, ô "Hàng về chưa có hoá đơn" bị khoá. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-158';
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

  // Màn Nhận hoá đơn: 1 hoá đơn mua chờ (MH1, 2 thuế suất), 1 đã nhận.
  await p.goto(E + '/#/purchase/invoice-receipts'); await p.waitForTimeout(1800);
  const seg = await p.locator('.toolbar .seg').innerText();
  const rows = await p.locator('.dg-table tbody tr').count();
  say(seg.includes('Chờ hoá đơn (1)') && rows === 1, `tab Chờ hoá đơn: 1 hoá đơn mua (${seg.replace(/\s+/g, ' ')}, ${rows})`);
  await p.screenshot({ path: `erp/${name}-pending.png` });
  await p.locator('.dg-table tbody tr').first().click();
  await p.locator('.toolbar button', { hasText: 'Nhận hoá đơn' }).click(); await p.waitForTimeout(1000);
  const dlg = p.locator('.dlg');
  const groups = await dlg.locator('.plain-table tbody tr').count();
  const checked = await dlg.locator('.plain-table tbody input[type=checkbox]:checked').count();
  const foot = await dlg.locator('.plain-table tfoot').innerText().catch(() => '');
  say(groups === 2 && checked === 1 && foot.includes('1.250.000') && foot.includes('115.000'),
    `hộp thoại: MH1 đã chọn, 2 thuế suất, cộng 1.250.000 / 115.000 (${foot.replace(/\s+/g, ' ')})`);
  await dlg.locator('label', { hasText: 'Số hoá đơn' }).locator('input').fill('0000999');
  await p.screenshot({ path: `erp/${name}-dialog.png` });
  await dlg.locator('.dlg-foot button, button', { hasText: 'Nhận hoá đơn' }).last().click(); await p.waitForTimeout(2000);
  const done = await p.locator('.dg-table tbody').innerText();
  say(done.includes('0000999') && done.includes('115.000') && done.includes('0000777'),
    `tab Đã nhận: 2 lần nhận (0000999 thuế 115.000, 0000777) (${done.replace(/\s+/g, ' ').slice(0, 200)})`);
  await p.screenshot({ path: `erp/${name}-done.png` });

  // Hoá đơn mua: ô "Hàng về chưa có hoá đơn"; hoá đơn đã nhận hiện số hoá đơn, khoá ô.
  await p.goto(E + '/#/purchase/invoices'); await p.waitForTimeout(1800);
  await p.locator('.dg-table tbody tr', { hasText: '600.000' }).first().dblclick(); await p.waitForTimeout(1500);
  const form = await p.locator('.dlg').innerText().catch(() => '');
  const box = p.locator('.dlg label:has-text("Hàng về chưa có hoá đơn") input[type=checkbox]');
  say(form.includes('Đã nhận hoá đơn 1C26TBB-0000777') && await box.isChecked() && await box.isDisabled() && form.includes('khi nhận HĐ'),
    'form hoá đơn mua đã nhận: hiện số hoá đơn, khoá ô, cột thuế "khi nhận HĐ"');
  await p.screenshot({ path: `erp/${name}-form.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

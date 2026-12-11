// Ảnh + kiểm tra màn hợp đồng (sau `python tests/live/t147.py run`, trước clean): hợp đồng bán HDB26-001 đã thanh lý, HDB26-003 đặt cọc — lọc Tất cả, chọn → 1 đơn + 3 chứng từ;
// Thêm hợp đồng bán cho KH02 (hết hạn 31/12/2026, số HDB26-005; t147 đã có HDB26-004 theo hợp đồng thu đủ) → danh sách Đang thực hiện có cảnh báo Sắp hết hạn; Lập hoá đơn bán → form hoá đơn điền sẵn hợp đồng;
// hợp đồng mua quá hạn có cảnh báo; Trả tiền → phiếu chi điền sẵn hợp đồng. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-147';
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
  await p.goto(E + '/#/sales/contracts'); await p.waitForTimeout(1500);
  say((await top.count()) === 2 && (await top.allInnerTexts()).some((t) => t.includes('HDB26-003')) && !(await top.allInnerTexts()).some((t) => t.includes('HDB26-001')),
    'đang thực hiện: HDB26-003, HDB26-004 (HDB26-001 đã thanh lý)');
  await p.getByRole('button', { name: 'Tất cả', exact: true }).click(); await p.waitForTimeout(1200);
  say((await top.count()) === 3, 'tất cả: 3 hợp đồng');
  await top.filter({ hasText: 'HDB26-001' }).first().click(); await p.waitForTimeout(1200);
  const docs = await bottom.count();
  const docText = (await p.locator('.split-bottom').innerText()).replace(/\s+/g, ' ');
  say(docs === 4 && docText.includes('Đơn đặt hàng') && docText.includes('-660.000'), `chi tiết: ${docs} dòng (1 đơn + 3 chứng từ, trả lại -660.000)`);
  say(docText.includes('5.500.000') && docText.includes('2.200.000'), 'hiện số đã thực hiện trước khi dùng phần mềm');
  say(docText.includes('Doanh thu 11.400.000') && docText.includes('lãi (lỗ) 7.100.000'), 'tóm tắt lãi lỗ hợp đồng đang chọn');
  await p.screenshot({ path: `erp/${name}-sale.png` });

  // Thêm hợp đồng mới cho KH02.
  await p.getByRole('button', { name: 'Thêm hợp đồng' }).click(); await p.waitForTimeout(800);
  const partner = p.locator('.dlg .form-grid').first().locator('.combo input, [role=combobox]').first();
  await partner.click(); await partner.fill('KH02'); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  const grid = p.locator('.dlg .form-grid').first();
  await grid.locator('label:has-text("Nội dung hợp đồng") input').fill('Cung cap hang quy 4');
  const val = grid.locator('label:has-text("Giá trị hợp đồng") input').first();
  await val.fill('50000000'); await val.press('Tab');
  const end = grid.locator('label:has-text("Ngày hết hạn") input:not(.date-native)');
  await end.fill('31/12/2026'); await end.press('Tab');
  await p.screenshot({ path: `erp/${name}-dialog.png` });
  await p.locator('.dlg').getByRole('button', { name: 'Lưu', exact: true }).click(); await p.waitForTimeout(1500);
  if (await p.locator('.dlg').count()) { say(false, 'hộp thoại chưa đóng: ' + (await p.locator('.dlg .form-error').innerText().catch(() => '?'))); await p.keyboard.press('Escape'); }
  await p.getByRole('button', { name: 'Đang thực hiện', exact: true }).click(); await p.waitForTimeout(1200);
  const row = (await top.filter({ hasText: 'HDB26-005' }).first().innerText().catch(() => '')).replace(/\s+/g, ' ');
  say((await top.count()) === 3 && row.includes('HDB26-005') && row.includes('50.000.000') && row.includes('Sắp hết hạn'), `hợp đồng mới: ${row.slice(0, 160)}`);
  say((await p.locator('.check-strip').innerText()).includes('1 hợp đồng sắp hết hạn'), 'dải cảnh báo sắp hết hạn');

  // Lập hoá đơn bán từ hợp đồng: form điền sẵn khách + hợp đồng.
  await top.filter({ hasText: 'HDB26-005' }).first().click(); await p.waitForTimeout(500);
  await p.getByRole('button', { name: 'Lập hoá đơn bán' }).click(); await p.waitForTimeout(2000);
  const head = (await p.locator('.dlg input').evaluateAll((els) => els.map((e) => e.value).join(' ')).catch(() => '')).replace(/\s+/g, ' ');
  const hdField = (await p.locator('.dlg label:has-text("Hợp đồng")').innerText().catch(() => '')) +
    (await p.locator('.dlg label:has-text("Hợp đồng") input').first().inputValue().catch(() => ''));
  say(hdField.includes('HDB26-005') || hdField.includes('Cung cap hang quy 4'), `form hoá đơn có hợp đồng: ${hdField.replace(/\s+/g, ' ').slice(0, 80)}`);
  say(head.includes('Khach 2') || head.includes('KH02'), 'form hoá đơn điền sẵn khách KH02');
  await p.screenshot({ path: `erp/${name}-invoice.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(500);

  await p.goto(E + '/#/purchase/contracts'); await p.waitForTimeout(1500);
  const prow = (await top.first().innerText()).replace(/\s+/g, ' ');
  say(prow.includes('HDM26-001') && prow.includes('Quá hạn') && prow.includes('11.000.000'), `hợp đồng mua quá hạn: ${prow.slice(0, 140)}`);
  await p.screenshot({ path: `erp/${name}-purchase.png` });
  // Trả tiền theo hợp đồng: phiếu chi điền sẵn nhà cung cấp, hợp đồng, Nợ 331.
  await top.first().click(); await p.waitForTimeout(500);
  await p.getByRole('button', { name: 'Trả tiền' }).click(); await p.waitForTimeout(2000);
  let pcContract = '';
  for (let i = 0; i < 20 && !pcContract.includes('Mua hang'); i++) {
    await p.waitForTimeout(250);
    pcContract = (await p.locator('.dlg label:has-text("Hợp đồng")').first().innerText().catch(() => '')) +
      (await p.locator('.dlg label:has-text("Hợp đồng") input').first().inputValue().catch(() => ''));
  }
  const pcVals = await p.locator('.dlg input').evaluateAll((els) => els.map((e) => e.value).join(' ')).catch(() => '');
  say(pcContract.includes('Mua hang') && pcVals.includes('Nha cung cap 1') && pcVals.includes('331'), `phiếu chi theo hợp đồng: ${pcContract.replace(/\s+/g, ' ')}`);
  await p.screenshot({ path: `erp/${name}-payment.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(500);
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

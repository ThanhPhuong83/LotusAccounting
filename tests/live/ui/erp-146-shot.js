// Ảnh + kiểm tra màn thuế nhà thầu nước ngoài (sau `python tests/live/t146.py run`, trước clean): tháng 3/2026 có 2 khoản; Thêm — chọn nhà thầu,
// ngành Dịch vụ, giá thực nhận 90.250.000 → xem trước GTGT 5.000.000 / TNDN 4.750.000, Lập chứng từ → 3 khoản; Tờ khai 01/NTNN tải PDF. Không lỗi trang / API. Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-146';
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

  const march = async () => {
    await p.fill('.report-params input:not(.date-native) >> nth=0', '01/03/2026'); await p.keyboard.press('Tab');
    await p.fill('.report-params input:not(.date-native) >> nth=1', '31/03/2026'); await p.keyboard.press('Tab');
    await p.click('button:has-text("Xem")'); await p.waitForTimeout(1500);
  };
  await p.goto(E + '/#/tax/contractor'); await p.waitForTimeout(1200); await march();
  say((await p.locator('.dg-table tbody tr').count()) === 2, 'tháng 3: 2 khoản thuế nhà thầu');
  await p.getByRole('button', { name: 'Thêm', exact: true }).click(); await p.waitForTimeout(800);
  await p.locator('.dlg input:not(.date-native)').first().fill('25/03/2026'); await p.keyboard.press('Tab');
  const partner = p.locator('.dlg .combo input, .dlg [role=combobox]').first();
  await partner.click(); await partner.fill('FC02'); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  await p.locator('.dlg input[type=radio]').nth(1).check();
  const money = p.locator('.dlg label:has-text("Số nhà thầu thực nhận (VND)") input').first();
  await money.fill('90250000'); await money.press('Tab'); await p.waitForTimeout(1200);
  const pv = (await p.locator('.dlg .mini-table').innerText()).replace(/\s+/g, ' ');
  say(pv.includes('100.000.000') && pv.includes('5.000.000') && pv.includes('4.750.000') && pv.includes('90.250.000'), `xem trước: ${pv.slice(0, 140)}`);
  await p.screenshot({ path: `erp/${name}-dialog.png` });
  await p.getByRole('button', { name: 'Lập chứng từ' }).click(); await p.waitForTimeout(1500);
  if (await p.locator('.dlg').count()) { say(false, 'hộp thoại chưa đóng: ' + (await p.locator('.dlg .form-error').innerText().catch(() => '?'))); await p.keyboard.press('Escape'); }
  await march();
  say((await p.locator('.dg-table tbody tr').count()) === 3, 'sau khi lập: 3 khoản');
  await p.screenshot({ path: `erp/${name}-list.png` });
  // Hợp đồng USD: tỷ giá tự lấy theo ngày, xem trước VNĐ quy đổi và số USD còn phải trả.
  await p.getByRole('button', { name: 'Thêm', exact: true }).click(); await p.waitForTimeout(800);
  await p.locator('.dlg input:not(.date-native)').first().fill('26/03/2026'); await p.keyboard.press('Tab');
  const partner2 = p.locator('.dlg .combo input, .dlg [role=combobox]').first();
  await partner2.click(); await partner2.fill('FC01'); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  const curBox = p.locator('.dlg label:has-text("Loại tiền hợp đồng") input').first();
  await curBox.click(); await curBox.fill('USD'); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(1200);
  const rateVal = await p.locator('.dlg label:has-text("Tỷ giá quy đổi") input').first().inputValue().catch(() => '');
  say(rateVal.replace(/\D/g, '').startsWith('25400'), `tỷ giá tự lấy theo ngày: ${rateVal}`);
  const amt = p.locator('.dlg label:has-text("Giá trị hợp đồng (USD)") input').first();
  await amt.fill('1000'); await amt.press('Tab'); await p.waitForTimeout(1200);
  const pv2 = (await p.locator('.dlg .mini-table').innerText().catch(() => '')).replace(/\s+/g, ' ');
  say(pv2.includes('25.400.000') && pv2.includes('USD'), `xem trước USD: ${pv2.slice(-160)}`);
  await p.screenshot({ path: `erp/${name}-usd.png` });
  say((await p.locator('.dlg').innerText()).includes('Khi đã nộp thuế'), 'hộp thoại: chọn thời điểm khấu trừ (khi lập / khi đã nộp thuế)');
  await p.getByRole('button', { name: 'Lập chứng từ' }).click(); await p.waitForTimeout(1500);
  if (await p.locator('.dlg').count()) { say(false, 'hộp thoại USD chưa đóng: ' + (await p.locator('.dlg .form-error').innerText().catch(() => '?'))); await p.keyboard.press('Escape'); }
  await march();
  const usdRow = (await p.locator('.dg-table tbody tr').allInnerTexts()).find((t) => t.includes('USD')) ?? '';
  say((await p.getByRole('button', { name: 'Ghi khấu trừ' }).count()) === 1, 'thanh công cụ: nút Ghi khấu trừ');
  say((await p.locator('.dg-table tbody tr').count()) === 4 && usdRow.includes('902,5') || usdRow.includes('902.5'), `dòng USD: ${usdRow.replace(/\s+/g, ' ').slice(0, 200)}`);
  const [res] = await Promise.all([
    p.waitForResponse((r) => r.url().includes('/declaration-pdf'), { timeout: 15000 }),
    p.getByRole('button', { name: /Tờ khai 01\/NTNN/ }).click(),
  ]);
  say(res.status() === 200 && ((await res.allHeaders())['content-type'] ?? '').includes('pdf'), 'Tờ khai 01/NTNN tải PDF');
  await p.waitForTimeout(500);
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

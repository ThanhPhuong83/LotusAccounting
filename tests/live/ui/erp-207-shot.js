// Kiểm tra bảo trì thiết bị (sau `python tests/live/t207.py run`, trước clean): kế hoạch (tình trạng đến hạn, lọc đến hạn / quá hạn, lập lệnh từ kế hoạch,
// sửa kế hoạch), lệnh (danh sách theo tình trạng, chi tiết chi phí / chứng từ gắn lệnh / vật tư, hoàn thành theo loại), xuất vật tư theo lệnh (phiếu xuất
// điền sẵn lệnh + TK tập hợp), chỉ số sử dụng, tổng hợp theo tài sản, ô Lệnh bảo trì trên phiếu chi, tuỳ chọn TK.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-207';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
  const p = await ctx.newPage();
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const rows = p.locator('.dg-table tbody tr');
  const tab = (t) => p.locator('[data-testid="mt-tabs"] button', { hasText: t }).click();

  // 1) Kế hoạch bảo trì.
  await p.goto(E + '/#/assets/maintenance'); await p.waitForTimeout(2000);
  const asOf = p.locator('.tb-field').first().locator('input').first();
  await asOf.fill('25/04/2026'); await asOf.press('Enter'); await p.waitForTimeout(1200);
  let txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 2 && txt.some((t) => t.includes('KH01') && t.includes('Chưa đến hạn') && t.includes('BT2603-0001'))
    && txt.some((t) => t.includes('KH02') && t.includes('Quá hạn')), `kế hoạch: 2 dòng, tình trạng (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-plans.png` });
  await p.locator('[data-testid="mt-plan-filter"] button', { hasText: 'Đến hạn' }).click(); await p.waitForTimeout(1000);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 1 && txt[0].includes('KH02'), `lọc đến hạn / quá hạn: KH02 (${txt.join(' | ')})`);
  await rows.first().click(); await p.waitForTimeout(300);
  await p.locator('[data-testid="mt-plan-order"]').click(); await p.waitForTimeout(1200);
  let d = p.locator('.dlg').last();
  say((await d.locator('[data-testid="mt-desc"]').inputValue()).includes('Ke hoach KH02'), 'lập lệnh từ kế hoạch: nội dung điền sẵn');
  await p.screenshot({ path: `erp/${name}-order-from-plan.png` });
  await d.locator('.dlg-foot button', { hasText: /^Đóng$/ }).click(); await p.waitForTimeout(300);
  await p.locator('[data-testid="mt-plan-filter"] button', { hasText: 'Tất cả' }).click(); await p.waitForTimeout(1000);
  await rows.filter({ hasText: 'KH01' }).first().dblclick(); await p.waitForTimeout(1000);
  d = p.locator('.dlg').last();
  say(await d.locator('[data-testid="mt-plan-unit"]').inputValue() === 'giờ máy', 'sửa kế hoạch: đơn vị đo giờ máy');
  await p.screenshot({ path: `erp/${name}-plan-edit.png` });
  await d.locator('.dlg-foot button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);

  // 2) Lệnh bảo trì.
  await tab('Lệnh bảo trì'); await p.waitForTimeout(1500);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 1 && txt[0].includes('BT2604-0002') && txt[0].includes('Đang thực hiện'), `lệnh đang thực hiện (${txt.join(' | ')})`);
  await p.locator('[data-testid="mt-order-status"] button', { hasText: 'Tất cả' }).click(); await p.waitForTimeout(1200);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 4 && txt.some((t) => t.includes('BT2603-0002') && t.includes('Sửa chữa lớn') && t.includes('6.200.000')), `tất cả: 4 lệnh (${txt.length})`);
  await p.screenshot({ path: `erp/${name}-orders.png` });
  await rows.filter({ hasText: 'BT2603-0002' }).first().dblclick(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  let strip = flat(await d.locator('[data-testid="mt-cost-strip"]').innerText());
  say(strip.includes('tổng 6.200.000') && strip.includes('kết chuyển vào chi phí'), `sửa chữa lớn: chi phí (${strip})`);
  await d.locator('[data-testid="mt-tab-vouchers"]').click(); await p.waitForTimeout(500);
  txt = (await d.locator('.dg-table tbody tr').allInnerTexts()).map(flat);
  say(txt.length === 2 && txt.some((t) => t.includes('5.000.000')), `chứng từ gắn lệnh: XK + MH (${txt.join(' | ')})`);
  say(await d.locator('[data-testid="mt-undo"]').count() === 1, 'lệnh hoàn thành: nút huỷ hoàn thành');
  await p.screenshot({ path: `erp/${name}-order-major.png` });
  await d.locator('.dlg-foot button', { hasText: /^Đóng$/ }).click(); await p.waitForTimeout(300);
  await rows.filter({ hasText: 'BT2604-0001' }).first().dblclick(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  strip = flat(await d.locator('[data-testid="mt-cost-strip"]').innerText());
  say(strip.includes('tăng nguyên giá, khấu hao còn 48 tháng'), `nâng cấp: tăng nguyên giá (${strip})`);
  await p.screenshot({ path: `erp/${name}-order-upgrade.png` });
  await d.locator('.dlg-foot button', { hasText: /^Đóng$/ }).click(); await p.waitForTimeout(300);
  await rows.filter({ hasText: 'BT2604-0002' }).first().dblclick(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  await d.locator('[data-testid="mt-complete"]').click(); await p.waitForTimeout(800);
  const c = p.locator('.dlg').last();
  say((await c.innerText()).includes('Hoàn thành lệnh BT2604-0002'), 'hộp hoàn thành lệnh');
  await p.screenshot({ path: `erp/${name}-complete.png` });
  await c.locator('.dlg-foot button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);
  await d.locator('[data-testid="mt-add-cost"]').click(); await p.waitForTimeout(200);
  say(await d.locator('[data-testid="mt-costs"] tbody tr').count() === 1, 'thêm dòng chi phí khác');
  await d.locator('[data-testid="mt-complete"]').click(); await p.waitForTimeout(800);
  say((await d.locator('.form-error').innerText()).includes('Dòng chi phí 1'), 'hoàn thành: lưu lệnh trước, dòng chi phí thiếu diễn giải bị báo');
  await d.locator('[data-testid="mt-issue"]').click(); await p.waitForTimeout(2500);
  const ed = p.locator('.dlg').last();
  const edText = flat(await ed.innerText());
  const vals = (await ed.locator('input').evaluateAll((xs) => xs.map((x) => x.value))).join(' | ');
  say(edText.includes('Lệnh bảo trì') && vals.includes('BT2604-0002') && vals.includes('6277'), 'phiếu xuất vật tư điền sẵn lệnh bảo trì, TK Nợ 6277');
  await p.screenshot({ path: `erp/${name}-issue.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(400);

  // 3) Chỉ số sử dụng, tổng hợp.
  await p.goto(E + '/#/assets/maintenance'); await p.waitForTimeout(1500);
  await tab('Chỉ số sử dụng'); await p.waitForTimeout(1200);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 2 && txt.some((t) => t.includes('giờ máy') && t.includes('520')), `chỉ số sử dụng (${txt.join(' | ')})`);
  say(await p.locator('[data-testid="mt-meter-add"]').count() === 1, 'ô ghi chỉ số');
  await p.screenshot({ path: `erp/${name}-meters.png` });
  await tab('Tổng hợp'); await p.waitForTimeout(1200);
  const from = p.locator('.tb-field').first().locator('input').first();
  await from.fill('01/01/2026'); await from.press('Enter'); await p.waitForTimeout(1200);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.some((t) => t.includes('TS1') && t.includes('900.000') && t.includes('12.000.000')), `tổng hợp theo tài sản (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-summary.png` });
  await p.locator('[data-testid="mt-settings"]').click(); await p.waitForTimeout(800);
  d = p.locator('.dlg').last();
  say((await d.innerText()).includes('TK tập hợp chi phí sửa chữa lớn'), 'tuỳ chọn TK bảo trì');
  await p.screenshot({ path: `erp/${name}-settings.png` });
  await d.locator('.dlg-foot button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);

  // 4) Phiếu chi: ô Lệnh bảo trì.
  await p.goto(E + '/#/cash/payments'); await p.waitForTimeout(1500);
  await p.locator('button', { hasText: 'Mới' }).first().click(); await p.waitForTimeout(1200);
  d = p.locator('.dlg').last();
  say((await d.innerText()).includes('Lệnh bảo trì'), 'phiếu chi: ô Lệnh bảo trì');
  await p.screenshot({ path: `erp/${name}-payment.png` });

  // 400 khi lưu lệnh có dòng chi phí thiếu diễn giải là kiểm tra cố ý.
  const bad = errs.filter((e) => !e.includes('favicon') && !/^400 .*\/maintenance\/orders\/\d+$/.test(e));
  if (bad.length) { console.log('ERRORS:\n' + bad.join('\n')); ok = false; }
  console.log(ok ? 'UI OK' : 'UI CÓ LỖI');
  await browser.close();
})();

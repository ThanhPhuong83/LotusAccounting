// Kiểm tra chiết khấu thương mại theo doanh số (sau `python tests/live/t204.py run`, trước clean): Tuỳ chọn đơn vị (TK chiết khấu, TK trích trước);
// màn Chiết khấu thương mại theo doanh số bên bán (danh sách, chi tiết các kỳ, bảng kê, xem trước + chốt kỳ không đạt, tiến độ, sổ quyết toán, thêm + duyệt
// thoả thuận); bên mua (bảng kê giảm giá hàng mua); bước cuối kỳ trích trước.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-204';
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

  // 1) Tuỳ chọn đơn vị.
  await p.goto(E + '/#/sys/settings'); await p.waitForTimeout(1500);
  const sa = p.locator('#rebate-sale-account');
  await sa.scrollIntoViewIfNeeded();
  say((await sa.inputValue()).includes('5211') && (await p.locator('#rebate-accrual-credit').inputValue()).includes('3388'), 'tuỳ chọn: TK chiết khấu 5211, trích trước Có 3388');
  await p.screenshot({ path: `erp/${name}-settings.png` });

  // 2) Danh sách bên bán, chi tiết CK1.
  await p.goto(E + '/#/sales/rebates'); await p.waitForTimeout(1800);
  const rows = p.locator('.dg-table tbody tr');
  const txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 3 && txt.some((t) => t.includes('CK1') && t.includes('Đang hiệu lực') && t.includes('390.000')), `danh sách: 3 thoả thuận, CK1 đã chiết khấu 390.000 (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-list.png` });
  await rows.filter({ hasText: 'CK1' }).first().dblclick(); await p.waitForTimeout(1500);
  let d = p.locator('.dlg').last();
  const per = (await d.locator('[data-testid="rebate-periods"] tbody tr').allInnerTexts()).map(flat);
  say(per.length === 2 && per[0].includes('Đã quyết toán') && per[0].includes('390.000') && per[0].includes('HD26040002') && per[1].includes('Đến hạn quyết toán'),
    `kỳ: Q1 đã quyết toán trừ trên HD26040002, Q2 đến hạn (${per.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-detail.png` });

  // 3) Bảng kê Q1.
  await d.locator('[data-testid="rebate-periods"] button', { hasText: 'Bảng kê' }).first().click(); await p.waitForTimeout(1200);
  let b = p.locator('.dlg').last();
  const bl = (await b.locator('[data-testid="bangke-lines"] tbody tr').allInnerTexts()).map(flat);
  say(bl.length === 4 && bl[3].includes('390.000') && bl[3].includes('35.100'), `bảng kê: 3 dòng hoá đơn + cộng 390.000 / 35.100 (${bl.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-bangke.png` });
  await b.locator('.dlg-foot button', { hasText: 'Đóng' }).click(); await p.waitForTimeout(300);

  // 4) Q2: xem trước (chưa đạt bậc) → chốt kỳ không có chiết khấu.
  await d.locator('[data-testid="rebate-open-2026-04-01"]').click(); await p.waitForTimeout(1500);
  let s = p.locator('.dlg').last();
  const res = flat(await s.locator('[data-testid="rebate-result"]').innerText());
  say(res.includes('7.100.000') && res.includes('chưa đạt') && res.includes('2.900.000'), `xem trước Q2: căn cứ 7.100.000, chưa đạt, còn 2.900.000 (${res})`);
  say((await s.locator('[data-testid="rebate-method"]').inputValue()) === 'none', 'cách: chốt kỳ không có chiết khấu');
  await p.screenshot({ path: `erp/${name}-preview.png` });
  await s.locator('[data-testid="rebate-settle"]').click(); await p.waitForTimeout(1500);
  const per2 = (await d.locator('[data-testid="rebate-periods"] tbody tr').allInnerTexts()).map(flat);
  say(per2[1].includes('Chốt kỳ không có chiết khấu'), `Q2 đã chốt (${per2[1]})`);
  await d.locator('.dlg-foot button', { hasText: 'Đóng cửa sổ' }).click(); await p.waitForTimeout(300);

  // 5) Tiến độ, sổ quyết toán.
  await p.locator('[data-testid="rebate-tabs"] button', { hasText: 'Tiến độ' }).click(); await p.waitForTimeout(1500);
  const pr = (await rows.allInnerTexts()).map(flat);
  say(pr.length === 1 && pr[0].includes('CK2') && pr[0].includes('62.000'), `tiến độ: CK2 ước tính 62.000 (${pr.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-progress.png` });
  await p.locator('[data-testid="rebate-tabs"] button', { hasText: 'Sổ quyết toán' }).click(); await p.waitForTimeout(1500);
  const fromIn = p.locator('.toolbar .tb-field', { hasText: 'Từ' }).locator('input').first();
  await fromIn.fill('01/01/2026'); await fromIn.press('Enter'); await p.waitForTimeout(1200);
  const sl = (await rows.allInnerTexts()).map(flat);
  say(sl.length === 3, `sổ quyết toán bên bán: 3 lần (${sl.length})`);
  await p.screenshot({ path: `erp/${name}-settlements.png` });

  // 6) Thêm + duyệt thoả thuận.
  await p.locator('[data-testid="rebate-tabs"] button', { hasText: 'Thoả thuận' }).click(); await p.waitForTimeout(1200);
  await p.locator('[data-testid="rebate-add"]').click(); await p.waitForTimeout(800);
  const ed = p.locator('.dlg').last();
  await ed.locator('[data-testid="rebate-code"]').fill('CK9');
  await ed.locator('.fld', { hasText: 'Tên' }).first().locator('input').fill('Thuong doanh so nam');
  await ed.locator('#rebate-partner').click(); await p.keyboard.type('KH02'); await p.waitForTimeout(400);
  await p.locator('.combo-opt', { hasText: 'KH02' }).first().click(); await p.waitForTimeout(300);
  const tierInputs = ed.locator('[data-testid="rebate-tiers"] tbody tr').first().locator('input');
  await tierInputs.nth(0).fill('50000000'); await tierInputs.nth(1).fill('1,5');
  await ed.locator('button', { hasText: 'Thêm bậc' }).click();
  const t2 = ed.locator('[data-testid="rebate-tiers"] tbody tr').nth(1).locator('input');
  await t2.nth(0).fill('100000000'); await t2.nth(1).fill('2,5');
  await p.screenshot({ path: `erp/${name}-editor.png` });
  await ed.locator('[data-testid="rebate-save"]').click(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  const head = flat(await d.locator('[data-testid="rebate-head"]').innerText());
  say(head.includes('Nháp') && head.includes('50.000.000') && head.includes('2,5%'), `lưu nháp CK9: ${head}`);
  await d.locator('[data-testid="rebate-approve"]').click(); await p.waitForTimeout(400);
  await p.locator('.dlg').last().locator('button.btn-primary', { hasText: 'Duyệt' }).click(); await p.waitForTimeout(1200);
  say(flat(await d.locator('[data-testid="rebate-head"]').innerText()).includes('Đang hiệu lực'), 'duyệt CK9: đang hiệu lực');
  await p.screenshot({ path: `erp/${name}-approved.png` });
  await d.locator('.dlg-foot button', { hasText: 'Đóng cửa sổ' }).click(); await p.waitForTimeout(300);

  // 7) Bên mua: bảng kê giảm giá hàng mua.
  await p.goto(E + '/#/purchase/rebates'); await p.waitForTimeout(1800);
  await rows.filter({ hasText: 'CKM' }).first().dblclick(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  await d.locator('[data-testid="rebate-periods"] button', { hasText: 'Bảng kê' }).first().click(); await p.waitForTimeout(1200);
  b = p.locator('.dlg').last();
  const ml = (await b.locator('[data-testid="bangke-lines"] tbody tr').allInnerTexts()).map(flat);
  say(ml.length === 3 && ml[2].includes('288.000') && ml[2].includes('26.400') && flat(await b.locator('[data-testid="bangke-head"]').innerText()).includes('CP'),
    `bảng kê bên mua: 2 dòng + cộng 288.000 / 26.400 (${ml.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-purchase.png` });

  // 8) Cuối kỳ: bước trích trước chiết khấu.
  await p.goto(E + '/#/gl/period-end'); await p.waitForTimeout(1800);
  const body = flat(await p.locator('.split, main').first().innerText());
  say(body.includes('Trích trước chiết khấu thương mại'), 'thực hiện cuối kỳ có bước trích trước chiết khấu thương mại');
  await p.screenshot({ path: `erp/${name}-period-end.png` });

  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

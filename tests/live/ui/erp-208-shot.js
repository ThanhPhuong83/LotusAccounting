// Kiểm tra gia công ngoài (sau `python tests/live/t208.py run`, trước clean): danh sách lệnh theo trạng thái, chi tiết lệnh đã quyết toán (lần nhận + chứng từ,
// chứng từ quyết toán, NVL của lệnh), xem lần nhận, lệnh đang gia công (giao NVL / nhận thành phẩm điền sẵn), NVL tại bên gia công + đối chiếu kho, tuỳ chọn TK,
// cột Kho tại bên gia công ở danh mục kho.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-208';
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
  const closeDlg = async (d) => { await d.locator('.dlg-foot button', { hasText: /^(Đóng|Huỷ)$/ }).first().click(); await p.waitForTimeout(400); };

  // 1) Danh sách lệnh.
  await p.goto(E + '/#/inventory/subcontract'); await p.waitForTimeout(2000);
  let txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 2 && txt.some((t) => t.includes('GC2603-0002') && t.includes('Đang gia công')), `đang gia công: GC2603-0002, 0003 (${txt.join(' | ')})`);
  await p.locator('[data-testid="sc-status"] button', { hasText: 'Tất cả' }).click(); await p.waitForTimeout(1200);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 3 && txt.some((t) => t.includes('GC2603-0001') && t.includes('Đã quyết toán')), `tất cả: 3 lệnh (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-orders.png` });

  // 2) Lệnh đã quyết toán.
  await rows.filter({ hasText: 'GC2603-0001' }).first().dblclick(); await p.waitForTimeout(1500);
  let d = p.locator('.dlg').last();
  const tabs = flat(await d.locator('[data-testid="sc-dtabs"]').innerText());
  say(tabs.includes('Lần nhận thành phẩm (2)') && tabs.includes('Quyết toán'), `tab chi tiết (${tabs})`);
  say(await d.locator('[data-testid="sc-unsettle"]').count() === 1 && await d.locator('[data-testid="sc-receive"]').count() === 0, 'lệnh đã quyết toán: chỉ huỷ quyết toán, không nhận thêm');
  await p.screenshot({ path: `erp/${name}-order-lines.png` });
  await d.locator('[data-testid="sc-dtabs"] button', { hasText: 'Lần nhận thành phẩm' }).click(); await p.waitForTimeout(400);
  txt = (await d.locator('[data-testid="sc-receipts"] tbody tr').allInnerTexts()).map(flat);
  say(txt.length === 2 && txt.every((t) => t.includes('NK') && t.includes('XK') && t.includes('MH')), `lần nhận: 2 dòng có NK / XK / MH (${txt.join(' | ')})`);
  say(txt.some((t) => t.includes('HĐ ')), 'lần nhận: có hoá đơn phí đã nhận');
  await p.screenshot({ path: `erp/${name}-receipts.png` });
  await d.locator('[data-testid="sc-dtabs"] button', { hasText: 'NVL của lệnh' }).click(); await p.waitForTimeout(400);
  txt = (await d.locator('[data-testid="sc-balances"] tbody tr').allInnerTexts()).map(flat);
  say(txt.length >= 2, `NVL của lệnh: ${txt.length} dòng (${txt.join(' | ')})`);
  await d.locator('[data-testid="sc-dtabs"] button', { hasText: /^Quyết toán$/ }).click(); await p.waitForTimeout(400);
  const st = flat(await d.locator('[data-testid="sc-settlement"]').innerText());
  say(st.includes('CK26030004') && st.includes('XK26030006') && st.includes('XK26030007') && st.includes('CP26030002'), `chứng từ quyết toán (${st.slice(0, 260)})`);
  await p.screenshot({ path: `erp/${name}-settlement.png` });
  // Xem lần nhận 1 (chỉ đọc).
  await d.locator('[data-testid="sc-dtabs"] button', { hasText: 'Lần nhận thành phẩm' }).click(); await p.waitForTimeout(400);
  await d.locator('[data-testid="sc-receipts"] tbody tr').first().locator('.link').first().click(); await p.waitForTimeout(1200);
  let r = p.locator('.dlg').last();
  say(await r.locator('[data-testid="sc-rc-save"]').count() === 0 && await r.locator('[data-testid="sc-rc-lines"]').count() === 1, 'lần nhận của lệnh đã quyết toán: chỉ xem');
  await p.screenshot({ path: `erp/${name}-receipt-view.png` });
  await closeDlg(r);
  await closeDlg(p.locator('.dlg').last());

  // 3) Lệnh đang gia công.
  await rows.filter({ hasText: 'GC2603-0002' }).first().dblclick(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  say(await d.locator('[data-testid="sc-dispatch"]').count() === 1 && await d.locator('[data-testid="sc-settle"]').count() === 1, 'lệnh đang gia công: giao NVL / nhận / quyết toán');
  await d.locator('[data-testid="sc-dispatch"]').click(); await p.waitForTimeout(1000);
  let t = p.locator('.dlg').last();
  say(await t.locator('[data-testid="sc-tr-lines"]').count() === 1, 'giao NVL: bảng NVL');
  await p.screenshot({ path: `erp/${name}-dispatch.png` });
  await closeDlg(t);
  await d.locator('[data-testid="sc-receive"]').click(); await p.waitForTimeout(1200);
  r = p.locator('.dlg').last();
  say(await r.locator('[data-testid="sc-rc-save"]').count() === 1 && await r.locator('[data-testid="sc-rc-costs"]').count() === 1, 'nhận thành phẩm: dòng thành phẩm + chi phí khác');
  await p.screenshot({ path: `erp/${name}-receive.png` });
  await closeDlg(r);
  await closeDlg(p.locator('.dlg').last());

  // 4) NVL tại bên gia công.
  await p.locator('[data-testid="sc-tabs"] button', { hasText: 'NVL tại bên gia công' }).click(); await p.waitForTimeout(800);
  const asOf = p.locator('.tb-field').first().locator('input').first();
  await asOf.fill('15/03/2026'); await asOf.press('Enter'); await p.waitForTimeout(1500);
  const grids = p.locator('.dg-table');
  say(await grids.count() === 2, 'NVL tại bên GC: 2 bảng (theo lệnh, đối chiếu kho)');
  const byOrder = (await grids.nth(0).locator('tbody tr').allInnerTexts()).map(flat);
  say(byOrder.some((x) => x.includes('GC2603-0001') && x.includes('VAI')), `ngày 15/03: NVL còn ở bên GC theo lệnh (${byOrder.join(' | ')})`);
  const recon = (await grids.nth(1).locator('tbody tr').allInnerTexts()).map(flat);
  say(recon.length >= 1, `đối chiếu kho: ${recon.length} dòng (${recon.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-balances.png` });

  // 5) Tuỳ chọn TK.
  await p.locator('[data-testid="sc-settings"]').click(); await p.waitForTimeout(1000);
  d = p.locator('.dlg').last();
  const sv = (await d.locator('input').evaluateAll((xs) => xs.map((x) => x.value))).join(' ') + ' ' + flat(await d.innerText());
  say(sv.includes('154') && sv.includes('1388'), 'tuỳ chọn TK: 154 / 1388');
  await p.screenshot({ path: `erp/${name}-settings.png` });
  await closeDlg(d);

  // 6) Danh mục kho: cột Kho tại bên gia công.
  await p.goto(E + '/#/inventory/warehouses'); await p.waitForTimeout(2000);
  const head = flat(await p.locator('.dg-table thead').first().innerText());
  say(head.includes('bên gia công') || head.includes('Bên GC') || head.includes('gia công'), `danh mục kho: cột gia công (${head})`);
  await p.screenshot({ path: `erp/${name}-warehouses.png` });

  const bad = errs.filter((e) => !e.includes('favicon'));
  say(bad.length === 0, `không lỗi trang / API (${bad.join(' ; ')})`);
  console.log(ok ? 'UI OK' : 'UI FAIL');
  await browser.close();
  process.exit(ok ? 0 : 1);
})();

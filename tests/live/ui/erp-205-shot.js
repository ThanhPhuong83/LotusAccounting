// Kiểm tra kiểm tra chất lượng khi nhập (sau `python tests/live/t205.py run`, trước clean): Tuỳ chọn đơn vị (loại phiếu nhập phải kiểm);
// mặt hàng (đánh dấu kiểm tra khi nhập); màn Kiểm tra chất lượng khi nhập: danh sách chờ kiểm, phiếu chờ kiểm (chỉ tiêu, ghi kết quả), phiếu đã kết luận
// có các lần xử lý, form xử lý hàng không đạt, kế hoạch kiểm, tồn chờ kiểm / không đạt, tỷ lệ không đạt theo NCC; đánh giá nhà cung cấp (cột kiểm tra nhập).
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-205';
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
  const qp = p.locator('[data-testid="qc-on-purchase"]');
  await qp.scrollIntoViewIfNeeded();
  say(await qp.isChecked() && await p.locator('[data-testid="qc-on-return"]').isChecked() && !(await p.locator('[data-testid="qc-pending-available"]').isChecked()),
    'tuỳ chọn: kiểm hoá đơn mua, hàng trả lại; hàng chờ kiểm không tính là đủ hàng');
  await p.screenshot({ path: `erp/${name}-settings.png` });

  // 2) Danh sách chờ kiểm.
  await p.goto(E + '/#/inventory/quality'); await p.waitForTimeout(1800);
  const rows = p.locator('.dg-table tbody tr');
  let txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 1 && txt[0].includes('KT2603-0007') && txt[0].includes('Chờ kiểm'), `chờ kiểm: 1 phiếu KT2603-0007 (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-pending.png` });

  // 3) Phiếu chờ kiểm: chỉ tiêu theo kế hoạch.
  await rows.first().dblclick(); await p.waitForTimeout(1500);
  let d = p.locator('.dlg').last();
  const crit = (await d.locator('[data-testid="qc-results"] tbody tr').allInnerTexts()).map(flat);
  say(crit.length >= 1, `phiếu chờ kiểm: ${crit.length} chỉ tiêu (${crit.join(' | ')})`);
  say(await d.locator('[data-testid="qc-decide"]').count() === 1, 'phiếu chờ kiểm có nút Kết luận');
  await p.screenshot({ path: `erp/${name}-pending-detail.png` });
  await d.locator('.dlg-foot button', { hasText: 'Đóng cửa sổ' }).click(); await p.waitForTimeout(300);

  // 4) Tất cả: phiếu đã kết luận có 3 lần xử lý.
  await p.locator('[data-testid="qc-status"] button', { hasText: 'Tất cả' }).click(); await p.waitForTimeout(1500);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 7, `tất cả: 7 phiếu (${txt.length})`);
  await p.screenshot({ path: `erp/${name}-all.png` });
  await rows.filter({ hasText: 'KT2603-0001' }).first().dblclick(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  const ds = (await d.locator('[data-testid="qc-dispositions"] tbody tr').allInnerTexts()).map(flat);
  say(ds.length >= 3, `KT2603-0001: ${ds.length} lần xử lý (${ds.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-done-detail.png` });
  if (await d.locator('[data-testid="qc-dispose"]').count()) {
    await d.locator('[data-testid="qc-dispose"]').click(); await p.waitForTimeout(800);
    const f = p.locator('.dlg').last();
    const kinds = await f.locator('[data-testid="qc-kind"] option').allInnerTexts();
    say(kinds.length === 4, `form xử lý: 4 cách (${kinds.join(', ')})`);
    await p.screenshot({ path: `erp/${name}-dispose.png` });
    await f.locator('.dlg-foot button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);
  } else console.log('--  KT2603-0001 không còn hàng không đạt chưa xử lý');
  await d.locator('.dlg-foot button', { hasText: 'Đóng cửa sổ' }).click(); await p.waitForTimeout(300);

  // 5) Kế hoạch kiểm.
  await p.locator('[data-testid="qc-tabs"] button', { hasText: 'Kế hoạch kiểm' }).click(); await p.waitForTimeout(1500);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 2 && txt.some((t) => t.includes('KB')) && txt.some((t) => t.includes('KG1')), `kế hoạch: KB (mặt hàng), KG1 (nhóm) (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-plans.png` });
  await rows.filter({ hasText: 'KG1' }).first().dblclick(); await p.waitForTimeout(1200);
  d = p.locator('.dlg').last();
  say(await d.locator('[data-testid="qc-plan-criteria"] tbody tr').count() >= 1, 'sửa kế hoạch: có bảng chỉ tiêu');
  await p.screenshot({ path: `erp/${name}-plan-edit.png` });
  await d.locator('.dlg-foot button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);

  // 6) Tồn chờ kiểm / không đạt, tỷ lệ theo NCC.
  await p.locator('[data-testid="qc-tabs"] button', { hasText: 'Tồn chờ kiểm' }).click(); await p.waitForTimeout(1500);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length >= 1, `tồn khoá: ${txt.length} dòng (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-hold.png` });
  await p.locator('[data-testid="qc-tabs"] button', { hasText: 'Tỷ lệ không đạt' }).click(); await p.waitForTimeout(1500);
  txt = (await rows.allInnerTexts()).map(flat);
  say(txt.some((t) => t.includes('NCC01')), `tỷ lệ theo NCC: có NCC01 (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-suppliers.png` });

  // 7) Mặt hàng: trường kiểm tra khi nhập.
  await p.goto(E + '/#/inventory/items'); await p.waitForTimeout(1800);
  await rows.filter({ hasText: 'Hat dieu' }).first().dblclick(); await p.waitForTimeout(1200);
  d = p.locator('.dlg').last();
  say(await d.getByText('Kiểm tra chất lượng khi nhập').count() >= 1, 'mặt hàng: có trường Kiểm tra chất lượng khi nhập');
  await p.screenshot({ path: `erp/${name}-item.png` });
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 8) Đánh giá nhà cung cấp: cột kiểm tra nhập, trọng số.
  await p.goto(E + '/#/purchase/supplier-evaluation'); await p.waitForTimeout(1500);
  const fromIn = p.locator('.toolbar .tb-field', { hasText: 'Từ' }).locator('input').first();
  await fromIn.fill('01/01/2026'); await fromIn.press('Enter'); await p.waitForTimeout(400);
  const wq = p.locator('input[aria-label="Kiểm tra nhập %"]');
  await wq.fill('10'); await p.locator('input[aria-label="Chất lượng %"]').fill('10'); await p.waitForTimeout(200);
  await p.locator('.toolbar button', { hasText: 'Xem' }).first().click(); await p.waitForTimeout(1800);
  txt = (await rows.allInnerTexts()).map(flat);
  const n1 = txt.find((t) => t.includes('NCC01')) ?? '';
  say(n1.includes('%'), `đánh giá NCC: NCC01 có tỷ lệ không đạt (${n1})`);
  await p.screenshot({ path: `erp/${name}-supplier-eval.png` });
  await rows.filter({ hasText: 'NCC01' }).first().dblclick(); await p.waitForTimeout(1500);
  d = p.locator('.dlg').last();
  await d.locator('.panel-tabs button', { hasText: 'Kiểm tra khi nhập' }).click(); await p.waitForTimeout(300);
  const il = (await d.locator('table.plain-table tbody tr').allInnerTexts()).map(flat);
  say(il.length === 5, `chi tiết NCC01: 5 phiếu kiểm (${il.length})`);
  await p.screenshot({ path: `erp/${name}-supplier-eval-detail.png` });

  const bad = errs.filter((e) => !e.includes('favicon'));
  if (bad.length) { console.log('ERRORS:\n' + bad.join('\n')); ok = false; }
  console.log(ok ? 'UI OK' : 'UI CÓ LỖI');
  await browser.close();
})();

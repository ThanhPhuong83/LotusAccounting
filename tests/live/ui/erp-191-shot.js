// Kiểm tra vị trí trong kho trên web (sau `python tests/live/t191.py ui`, trước clean): tồn kho theo vị trí + sổ chi tiết vị trí, danh mục vị trí,
// danh mục kho (số vị trí, bắt buộc vị trí), phiếu xuất kho tự gợi ý / chọn vị trí (kèm tồn) rồi ghi sổ, phiếu điều chuyển vị trí lập trên màn.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-191';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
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
  const gridRows = async () => (await p.locator('.split-fill .dg-table tbody tr').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));

  // 1) Tồn kho theo vị trí.
  await p.goto(E + '/#/inventory/bin-stock'); await p.waitForTimeout(1800);
  let r = (await gridRows()).filter((t) => /Hang [AB]/.test(t));
  say(r.length === 5 && r.some((t) => t.includes('Chưa xếp vị trí')), `tồn theo vị trí: ${r.length} dòng`);
  say(r.some((t) => t.includes('A1') && t.includes('Hang A') && t.includes('4,5')), 'A1 còn 4,5 hàng A');
  await p.screenshot({ path: `erp/${name}-stock.png` });

  // 2) Sổ chi tiết vị trí A2 / hàng A.
  await p.locator('.split-fill .dg-table tbody tr', { hasText: 'A2' }).filter({ hasText: 'Hang A' }).first().dblclick(); await p.waitForTimeout(1200);
  const lg = (await p.locator('.dlg').innerText()).replace(/\s+/g, ' ');
  say(lg.includes('Tồn đầu kỳ') && lg.includes('Điều chuyển vị trí VT') && lg.includes('CK ') && lg.includes('Tồn cuối kỳ'), 'sổ chi tiết vị trí A2');
  await p.locator('.dlg').screenshot({ path: `erp/${name}-ledger.png` });
  await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(300);

  // 3) Danh mục vị trí, danh mục kho.
  await p.goto(E + '/#/inventory/bins'); await p.waitForTimeout(1500);
  r = await gridRows();
  say(['A1', 'A2', 'B1'].every((c) => r.some((t) => t.includes(c))), `danh mục vị trí: ${r.length} dòng`);
  await p.screenshot({ path: `erp/${name}-bins.png` });
  await p.goto(E + '/#/inventory/warehouses'); await p.waitForTimeout(1500);
  await p.locator('.split-fill .dg-table tbody tr, .dg-table tbody tr', { hasText: 'KHO1' }).first().dblclick(); await p.waitForTimeout(800);
  say((await p.locator('.dlg').innerText()).includes('Bắt buộc ghi vị trí'), 'form kho: bắt buộc ghi vị trí');
  await p.keyboard.press('Escape'); await p.waitForTimeout(300);

  // 4) Phiếu xuất kho: chọn hàng A → ô vị trí (bắt buộc) kèm tồn; chọn A1, xuất 1, ghi sổ.
  await p.goto(E + '/#/inventory/issues'); await p.waitForTimeout(1500);
  await p.getByRole('button', { name: /^Thêm$|^Mới$/ }).first().click(); await p.waitForTimeout(1200);
  const row = p.locator('.dlg .trade-lines tbody tr').first();
  await row.locator('input').first().click(); await p.keyboard.type('A'); await p.waitForTimeout(500);
  await p.locator('.combo-opt', { hasText: 'Hang A' }).first().click(); await p.waitForTimeout(600);
  const binInput = row.locator('.bin-pick input').first();
  say((await binInput.count()) === 1 && (await binInput.getAttribute('placeholder')) === 'Vị trí (bắt buộc)…', 'dòng xuất: ô vị trí bắt buộc');
  say((await binInput.inputValue()) === 'A1', `tự gợi ý vị trí còn nhiều hàng nhất (${await binInput.inputValue()})`);
  await binInput.click(); await p.waitForTimeout(400);
  const opts = (await p.locator('.combo-opt').allInnerTexts()).map((t) => t.replace(/\s+/g, ' '));
  say(opts.length === 2 && opts[0].includes('tồn 4,5') && opts[1].includes('tồn 1,5'), `vị trí kèm tồn (${opts.join(' | ')})`);
  await p.locator('.combo-opt', { hasText: 'A1' }).first().click(); await p.waitForTimeout(300);
  const q = row.locator('td').nth(3).locator('input').first();
  await q.click(); await q.fill('1'); await q.press('Tab'); await p.waitForTimeout(300);
  await p.screenshot({ path: `erp/${name}-issue.png` });
  await p.locator('.dlg button', { hasText: 'Lưu và ghi sổ' }).click(); await p.waitForTimeout(2000);
  say((await p.locator('.dlg').count()) === 0 || !(await p.locator('.dlg').innerText()).includes('Lưu và ghi sổ'), 'ghi sổ phiếu xuất có vị trí');
  if (await p.locator('.dlg').count()) await p.keyboard.press('Escape');

  // 5) Phiếu điều chuyển vị trí lập trên màn: A1 → A2 1 cái.
  await p.goto(E + '/#/inventory/bin-moves'); await p.waitForTimeout(1500);
  say((await gridRows()).some((t) => t.includes('VT')), 'danh sách phiếu điều chuyển');
  await p.locator('.toolbar button', { hasText: 'Lập phiếu' }).click(); await p.waitForTimeout(800);
  const dlg = p.locator('.dlg');
  await dlg.locator('input[placeholder="Kho có khai báo vị trí…"]').click(); await p.keyboard.type('KHO1'); await p.waitForTimeout(300);
  await p.locator('.combo-opt', { hasText: 'KHO1' }).first().click(); await p.waitForTimeout(300);
  const mr = dlg.locator('table.lines-table tbody tr').first();
  await mr.locator('td').nth(1).locator('input').first().click(); await p.keyboard.type('A'); await p.waitForTimeout(300);
  await p.locator('.combo-opt', { hasText: 'Hang A' }).first().click(); await p.waitForTimeout(300);
  await mr.locator('td').nth(2).locator('input').first().click(); await p.waitForTimeout(300);
  await p.locator('.combo-opt', { hasText: 'A1' }).first().click(); await p.waitForTimeout(300);
  await mr.locator('td').nth(3).locator('input').first().click(); await p.waitForTimeout(300);
  await p.locator('.combo-opt', { hasText: 'A2' }).first().click(); await p.waitForTimeout(300);
  const mq = mr.locator('td').nth(4).locator('input').first();
  await mq.click(); await mq.fill('1'); await mq.press('Tab');
  await p.screenshot({ path: `erp/${name}-move.png` });
  await dlg.locator('button', { hasText: 'Lưu' }).last().click(); await p.waitForTimeout(1500);
  r = await gridRows();
  say(r.filter((t) => t.includes('VT')).length === 2, `đã lập phiếu điều chuyển thứ hai (${r.length} dòng)`);
  await p.screenshot({ path: `erp/${name}-moves.png` });

  // 6) Tồn vị trí sau xuất 1 + điều chuyển 1: A1 còn 2,5, A2 2,5.
  await p.goto(E + '/#/inventory/bin-stock'); await p.waitForTimeout(1800);
  r = (await gridRows()).filter((t) => /Hang A/.test(t));
  say(r.some((t) => t.includes('A1') && t.includes('2,5')) && r.some((t) => t.includes('A2') && t.includes('2,5')), `sau xuất + điều chuyển (${r.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-after.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

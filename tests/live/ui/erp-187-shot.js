// Kiểm tra serial và bảo hành trên web (sau `python tests/live/t187.py ui`, trước clean): tồn đầu kỳ có cột Serial, hoá đơn bán chọn serial trong kho,
// mở lại hoá đơn mua thấy serial đã nhập, màn Tra cứu serial (tình trạng, khách, hạn bảo hành, lịch sử), màn Phiếu bảo hành (tìm serial → còn / hết hạn).
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-187';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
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
  const closeDlg = async () => {
    await p.keyboard.press('Escape'); await p.waitForTimeout(400);
    if (await p.locator('.dlg').count()) { const b = p.locator('.dlg button', { hasText: /Bỏ|Đóng|Không lưu/ }).first(); if (await b.count()) await b.click(); }
    await p.waitForTimeout(300);
  };

  // 1) Tồn đầu kỳ: cột Serial 2/2.
  await p.goto(E + '/#/inventory/opening'); await p.waitForTimeout(1500);
  const op = (await p.locator('.dg-table tbody tr', { hasText: 'MAY' }).first().innerText()).replace(/\s+/g, ' ');
  say(op.includes('2/2'), `tồn đầu kỳ: serial 2/2 (${op.slice(0, 140)})`);

  // 2) Hoá đơn bán mới: chọn MAY → "Serial 0/1" → chọn S002 trong kho 1.
  await p.goto(E + '/#/sales/invoices'); await p.waitForTimeout(1500);
  await p.getByRole('button', { name: /^Thêm$|^Mới$/ }).first().click(); await p.waitForTimeout(1200);
  const row = p.locator('.dlg .trade-lines tbody tr').first();
  await row.locator('input').first().click(); await p.keyboard.type('MAY'); await p.waitForTimeout(500);
  await p.locator('.combo-opt', { hasText: 'MAY' }).first().click(); await p.waitForTimeout(600);
  const q = row.locator('td').nth(3).locator('input').first();
  await q.click(); await q.fill('1'); await q.press('Tab'); await p.waitForTimeout(300);
  const btn = row.locator('button.serial-btn');
  say((await btn.innerText()).includes('Serial 0/1'), `nút serial: ${await btn.innerText()}`);
  await btn.click(); await p.waitForTimeout(1200);
  const opts = await p.locator('[data-testid=serial-out] label').allInnerTexts();
  say(opts.map((t) => t.trim()).sort().join(',') === 'S002,S003', `serial chọn được ở kho 1: ${opts.join(',')}`);
  await p.locator('[data-testid=serial-out] label', { hasText: 'S002' }).locator('input').check();
  await p.screenshot({ path: `erp/${name}-pick.png` });
  await p.locator('.dlg button', { hasText: 'Chọn' }).last().click(); await p.waitForTimeout(400);
  say((await btn.innerText()).includes('Serial 1/1'), 'đã chọn 1/1');
  await p.screenshot({ path: `erp/${name}-invoice.png` });
  await closeDlg();

  // 3) Hoá đơn mua: mở lại thấy 3 serial nhập.
  await p.goto(E + '/#/purchase/invoices'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr', { hasText: 'MH' }).first().dblclick(); await p.waitForTimeout(1500);
  const b2 = p.locator('.dlg .trade-lines tbody tr').first().locator('button.serial-btn');
  say((await b2.innerText()).includes('Serial 3/3'), `hoá đơn mua: ${await b2.innerText()}`);
  await b2.click(); await p.waitForTimeout(500);
  const ta = await p.locator('[data-testid=serial-in] textarea').inputValue();
  say(ta.split('\n').join(',') === 'S003,S004,S005', `serial nhập: ${ta.replace(/\n/g, ',')}`);
  await p.screenshot({ path: `erp/${name}-purchase.png` });
  await closeDlg(); await closeDlg();

  // 4) Tra cứu serial.
  await p.goto(E + '/#/inventory/serials'); await p.waitForTimeout(1500);
  const rows = await p.locator('.split-top .dg-table tbody tr').allInnerTexts();
  const s1 = (rows.find((t) => t.includes('S001')) ?? '').replace(/\s+/g, ' ');
  say(rows.length === 5 && s1.includes('Đã bán') && s1.includes('Khach mot') && s1.includes('09/03/2027'), `S001: ${s1.slice(0, 160)}`);
  await p.locator('.split-top .dg-table tbody tr', { hasText: 'S001' }).first().click(); await p.waitForTimeout(800);
  const hist = await p.locator('.split-bottom .dg-table tbody tr').count();
  const ttl = await p.locator('.split-bottom .panel-title').innerText();
  say(hist === 2 && ttl.includes('BH'), `lịch sử S001: ${hist} dòng, ${ttl.replace(/\s+/g, ' ').slice(0, 120)}`);
  await p.screenshot({ path: `erp/${name}-serials.png` });

  // 5) Phiếu bảo hành: danh sách 2 phiếu; Lập từ tra cứu serial S004 → còn hạn.
  await p.locator('.split-top .dg-table tbody tr', { hasText: 'S004' }).first().click(); await p.waitForTimeout(300);
  await p.locator('.toolbar button', { hasText: 'Lập phiếu bảo hành' }).click(); await p.waitForTimeout(1500);
  const strip = await p.locator('[data-testid=claim-serial]').innerText().catch(() => '');
  const vals = await p.locator('[data-testid=claim-form] input').evaluateAll((xs) => xs.map((x) => x.value).join(' | '));
  say(p.url().includes('sales/warranty') && strip.includes('Khach hai') && strip.includes('Bảo hành đến'), `phiếu mới từ serial S004 (${strip.replace(/\s+/g, ' ')})`);
  say(vals.includes('S004'), 'ô serial điền sẵn S004');
  await p.screenshot({ path: `erp/${name}-claim.png` });
  await closeDlg();
  await p.locator('.toolbar .date-input input.inp').first().fill('01/01/2026'); await p.locator('.toolbar .date-input input.inp').first().press('Enter');
  await p.locator('.toolbar .date-input input.inp').nth(1).fill('31/12/2027'); await p.locator('.toolbar .date-input input.inp').nth(1).press('Enter');
  await p.waitForTimeout(1200);
  const claims = await p.locator('.dg-table tbody tr').allInnerTexts();
  say(claims.length === 2 && claims.some((t) => t.includes('Đã sửa xong')), `danh sách phiếu bảo hành: ${claims.length}`);
  await p.screenshot({ path: `erp/${name}-claims.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

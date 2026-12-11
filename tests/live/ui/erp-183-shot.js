// Kiểm tra phiếu giao hàng trên web (sau `python tests/live/t183.py ui`, trước clean): màn Phiếu giao hàng, lập hoá đơn từ phiếu giao,
// đơn bán có cột Đã giao + nút Lập phiếu giao hàng (phần chưa giao), Lập hoá đơn bán gộp phần đã giao (từ phiếu giao) + phần chưa giao.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-183';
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
  const lineRows = () => p.locator('.dlg .trade-lines tbody tr', { hasText: 'HANG' });
  const qtyOf = async (row) => (await row.locator('td').nth(3).locator('input').first().inputValue()).replace(/\D/g, '');
  const closeDlg = async () => {
    await p.keyboard.press('Escape'); await p.waitForTimeout(400);
    if (await p.locator('.dlg').count()) { const b = p.locator('.dlg button', { hasText: /Bỏ|Đóng|Không lưu/ }).first(); if (await b.count()) await b.click(); }
    await p.waitForTimeout(300);
  };

  // 1) Màn Phiếu giao hàng: chỉ phiếu giao, Lập hoá đơn → hoá đơn bán 40 cái giá đơn 20.000, ghi chú từ phiếu giao.
  await p.goto(E + '/#/sales/deliveries'); await p.waitForTimeout(1500);
  const rows = p.locator('.split-top .dg-table tbody tr');
  say((await rows.count()) === 1, `danh sách phiếu giao: ${await rows.count()} dòng`);
  await rows.first().click(); await p.waitForTimeout(300);
  await p.screenshot({ path: `erp/${name}-list.png` });
  await p.locator('.toolbar button', { hasText: 'Lập hoá đơn' }).click(); await p.waitForTimeout(1800);
  say(p.url().includes('sales/invoices'), 'chuyển sang hoá đơn bán');
  const r1 = lineRows().first();
  const t1 = (await r1.innerText().catch(() => '')) + ' ' + (await r1.locator('input').evaluateAll((xs) => xs.map((x) => x.value).join(' ')).catch(() => ''));
  say((await lineRows().count()) === 1 && (await qtyOf(r1)) === '40' && t1.includes('20.000') && t1.includes('Từ phiếu giao'), `dòng hoá đơn từ phiếu giao (${t1.replace(/\s+/g, ' ').slice(0, 200)})`);
  await p.screenshot({ path: `erp/${name}-invoice.png` });
  await closeDlg();

  // 2) Đơn bán: cột Đã giao 40; Lập phiếu giao hàng → phiếu giao 20 cái còn lại.
  await p.goto(E + '/#/sales/orders'); await p.waitForTimeout(1500);
  await p.locator('.split-top .dg-table tbody tr').first().click(); await p.waitForTimeout(800);
  const heads = await p.locator('.dg-table thead').allInnerTexts();
  const det = await p.locator('.dg-table').nth(1).locator('tbody tr').first().innerText().catch(() => '');
  say(heads.join(' ').includes('Đã giao') && /\b40\b/.test(det), `dòng đơn: Đã giao 40 (${det.replace(/\s+/g, ' ').slice(0, 160)})`);
  await p.screenshot({ path: `erp/${name}-order.png` });
  await p.locator('.toolbar button', { hasText: 'Lập phiếu giao hàng' }).click(); await p.waitForTimeout(1800);
  const title2 = await p.locator('.dlg').first().innerText().catch(() => '');
  say(p.url().includes('sales/deliveries') && title2.includes('Thêm phiếu giao hàng') && title2.includes('Khách hàng'), 'mở phiếu giao hàng mới');
  say((await lineRows().count()) === 1 && (await qtyOf(lineRows().first())) === '20', `phiếu giao phần chưa giao: 20 (${await qtyOf(lineRows().first()).catch(() => '-')})`);
  await p.screenshot({ path: `erp/${name}-delivery.png` });
  await closeDlg();

  // 3) Lập hoá đơn bán từ đơn: 40 từ phiếu giao + 20 xuất thẳng.
  await p.goto(E + '/#/sales/orders'); await p.waitForTimeout(1500);
  await p.locator('.split-top .dg-table tbody tr').first().click(); await p.waitForTimeout(500);
  await p.locator('.toolbar button', { hasText: 'Lập hoá đơn bán' }).click(); await p.waitForTimeout(1800);
  const n3 = await lineRows().count();
  const q3 = n3 === 2 ? [await qtyOf(lineRows().nth(0)), await qtyOf(lineRows().nth(1))] : [];
  const h3 = n3 === 2 ? await lineRows().nth(0).innerText() : '';
  say(n3 === 2 && q3[0] === '40' && q3[1] === '20' && h3.includes('Từ phiếu giao'), `hoá đơn từ đơn: ${q3.join(' + ')} (dòng 1 từ phiếu giao)`);
  await p.screenshot({ path: `erp/${name}-order-invoice.png` });
  await closeDlg();
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

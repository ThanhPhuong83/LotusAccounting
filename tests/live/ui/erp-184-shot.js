// Kiểm tra đề nghị mua hàng → báo giá NCC → so sánh → đơn mua trên web (sau `python tests/live/t184.py ui`, trước clean): màn Đề nghị mua hàng,
// Lập báo giá NCC (form điền sẵn theo đề nghị), So sánh báo giá (★ rẻ nhất, chọn mặc định), lập 2 đơn mua, màn Báo giá NCC.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-184';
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

  // 1) Đề nghị mua hàng: 1 đề nghị, 3 báo giá NCC; chi tiết dòng có cột Số báo giá NCC.
  await p.goto(E + '/#/purchase/requests'); await p.waitForTimeout(1500);
  const rows = p.locator('.split-top .dg-table tbody tr');
  const r0 = await rows.first().innerText();
  say((await rows.count()) === 1 && r0.includes('Nhan vien de nghi') && r0.includes('Chờ đặt mua'), `danh sách đề nghị (${r0.replace(/\s+/g, ' ').slice(0, 160)})`);
  await rows.first().click(); await p.waitForTimeout(800);
  const heads = (await p.locator('.dg-table thead').allInnerTexts()).join(' ');
  say(heads.includes('Số báo giá NCC') && heads.includes('Đã đặt mua'), 'chi tiết đề nghị: đã đặt mua, số báo giá NCC');
  await p.screenshot({ path: `erp/${name}-requests.png` });

  // 2) Lập báo giá NCC → form báo giá NCC theo đề nghị, 2 dòng, chưa có giá.
  await p.locator('.toolbar button', { hasText: 'Lập báo giá NCC' }).click(); await p.waitForTimeout(1800);
  const dlg = await p.locator('.dlg').first().innerText().catch(() => '');
  say(p.url().includes('purchase/supplier-quotes') && /Thêm báo giá nhà cung cấp — theo đề nghị PR/.test(dlg) && dlg.includes('Hiệu lực đến'),
    'mở báo giá NCC mới theo đề nghị');
  say((await p.locator('.dlg .lines-table tbody tr').count()) === 2, 'báo giá NCC điền sẵn 2 dòng đề nghị');
  await p.screenshot({ path: `erp/${name}-rfq-new.png` });
  await closeDlg();
  const lst = await p.locator('.split-top .dg-table tbody tr').count();
  say(lst === 3, `danh sách báo giá NCC: ${lst}`);
  await p.screenshot({ path: `erp/${name}-rfqs.png` });

  // 3) So sánh báo giá ngày 10/03/2026: ★ A — NCC02, B — NCC01; lập 2 đơn mua.
  await p.goto(E + '/#/purchase/requests'); await p.waitForTimeout(1500);
  await p.locator('.split-top .dg-table tbody tr').first().click(); await p.waitForTimeout(400);
  await p.locator('.toolbar button', { hasText: 'So sánh báo giá' }).click(); await p.waitForTimeout(1200);
  const d = p.locator('.dlg').last();
  const di = d.locator('.date-input input.inp').first();
  await di.fill('10/03/2026'); await di.press('Enter'); await p.waitForTimeout(1200);
  const tbl = d.locator('[data-testid=quote-compare]');
  say((await tbl.locator('thead th').count()) === 3 + 3 + 2, 'bảng so sánh: 3 cột báo giá');
  const best = await tbl.locator('td.cell-best').allInnerTexts();
  say(best.length === 2 && best.some((t) => t.includes('9.000')) && best.some((t) => t.includes('18.000')), `★ rẻ nhất: ${best.map((t) => t.replace(/\s+/g, ' ')).join(' | ')}`);
  const checked = await tbl.locator('input[type=radio]:checked').count();
  const disabled = await tbl.locator('input[type=radio]:disabled').count();
  say(checked === 2 && disabled === 1, `chọn mặc định 2 dòng, báo giá hết hạn khoá (${checked}, ${disabled})`);
  const foot = await d.locator('.muted.small.grow').innerText();
  say(foot.includes('Lập 2 đơn mua'), `chân hộp: ${foot.replace(/\s+/g, ' ').slice(0, 160)}`);
  await p.screenshot({ path: `erp/${name}-compare.png` });
  await d.locator('button', { hasText: 'Lập đơn mua' }).click(); await p.waitForTimeout(1500);
  const after = await p.locator('.split-top .dg-table tbody tr').first().innerText();
  say(after.includes('Đã đặt mua đủ') && /PO\d+, PO\d+/.test(after), `đề nghị sau khi lập đơn mua (${after.replace(/\s+/g, ' ').slice(0, 200)})`);
  await p.screenshot({ path: `erp/${name}-done.png` });
  await p.goto(E + '/#/purchase/orders'); await p.waitForTimeout(1500);
  const po = await p.locator('.split-top .dg-table tbody tr').allInnerTexts();
  say(po.length === 2 && po.every((t) => t.includes('PR')), `2 đơn mua theo đề nghị (${po.map((t) => t.replace(/\s+/g, ' ').slice(0, 90)).join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-orders.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

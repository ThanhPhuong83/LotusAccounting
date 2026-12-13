// Kiểm tra quản lý hoá đơn điện tử (sau `python tests/live/t177.py ui`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-177';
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

  // 1) Danh mục mẫu số, ký hiệu.
  await p.goto(E + '/#/sales/einvoice-series'); await p.waitForTimeout(1500);
  const g = await p.locator('.dg-table').first().innerText();
  say(g.includes('1C26TAA') && g.includes('1K26TBB') && g.includes('Khong ma - cua hang') && g.includes('Hoá đơn GTGT'), 'danh mục ký hiệu');
  await p.screenshot({ path: `erp/${name}-series.png` });
  // 2) Phát hành: chọn ký hiệu.
  await p.goto(E + '/#/sales/einvoices'); await p.waitForTimeout(1500);
  await p.locator('.dg-table tbody tr', { hasText: 'Lỗi' }).first().click(); await p.waitForTimeout(300);
  await p.locator('.toolbar button', { hasText: 'Phát hành' }).first().click(); await p.waitForTimeout(800);
  const sel = p.locator('[data-testid=issue-series]');
  const opts = await sel.locator('option').allInnerTexts();
  say(opts.some((o) => o.startsWith('1C26TAA') && o.includes('(mặc định)')) && opts.some((o) => o.startsWith('1K26TBB')), `ô chọn ký hiệu (${opts.join(' | ')})`);
  say((await sel.locator('option:checked').innerText()).startsWith('1C26TAA'), 'mặc định chọn ký hiệu mặc định');
  await p.screenshot({ path: `erp/${name}-issue.png` });
  await p.locator('.dlg button', { hasText: 'Đóng' }).click(); await p.waitForTimeout(300);
  // 3) Tờ khai 01/ĐKTĐ-HĐĐT: nháp thiếu thông tin, hộp sửa.
  await p.goto(E + '/#/sales/einvoice-registration'); await p.waitForTimeout(1500);
  const st = await p.locator('[data-testid=reg-status]').innerText();
  say(st.includes('Chưa có tờ khai được cơ quan thuế chấp nhận'), 'dải tình trạng đăng ký');
  const er = await p.locator('[data-testid=reg-errors]').innerText();
  say(er.includes('Cần bổ sung') && er.includes('chứng thư số'), 'nháp: danh sách cần bổ sung');
  await p.screenshot({ path: `erp/${name}-reg.png` });
  await p.locator('.toolbar button', { hasText: 'Sửa' }).click(); await p.waitForTimeout(700);
  const dl = await p.locator('.dlg').innerText();
  say(dl.includes('01/ĐKTĐ-HĐĐT') && dl.includes('Có mã của cơ quan thuế') && dl.includes('Hoá đơn giá trị gia tăng') && dl.includes('Thêm chứng thư số'), 'hộp tờ khai');
  await p.locator('.dlg button', { hasText: 'Thêm chứng thư số' }).click(); await p.waitForTimeout(300);
  await p.screenshot({ path: `erp/${name}-reg-form.png` });
  await p.locator('.dlg button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);
  // 4) Thông báo sai sót 04/SS: danh sách, dòng hoá đơn, lỗi thiếu; lập từ menu dòng ở màn Hoá đơn điện tử.
  await p.goto(E + '/#/sales/einvoice-error-notices'); await p.waitForTimeout(1500);
  const nl = await p.locator('.dg-table').nth(1).innerText();
  say(nl.includes('1C26TAA') && nl.includes('Giải trình'), 'thông báo: dòng hoá đơn');
  say((await p.locator('[data-testid=notice-errors]').innerText()).includes('lý do'), 'thông báo nháp: thiếu lý do');
  say((await p.locator('[data-testid=notice-basis]').innerText()).includes('Nghị định 70/2025'), 'căn cứ mẫu theo ngày lập');
  say(await p.locator('[data-testid=notice-xml]').isEnabled() && await p.locator('[data-testid=notice-xlsx]').isEnabled(), 'mẫu mới: XML 2.1.1 + Excel');
  await p.screenshot({ path: `erp/${name}-notice.png` });
  await p.goto(E + '/#/sales/einvoices'); await p.waitForTimeout(1500);
  const row = p.locator('.dg-table tbody tr', { hasText: '1C26TAA' }).first();
  const rt = await row.innerText();
  say(rt.includes('Nháp · giải trình'), 'màn hoá đơn: cột thông báo sai sót');
  await row.click({ button: 'right' }); await p.waitForTimeout(400);
  await p.getByText('Thông báo hoá đơn đã lập sai (04/SS)…').click(); await p.waitForTimeout(1800);
  const nd = p.locator('.dlg');
  const ndt = await nd.innerText();
  say(p.url().includes('einvoice-error-notices') && ndt.includes('04/SS-HĐĐT') && ndt.includes('Hoá đơn trên thông báo (1)'), 'lập thông báo từ hoá đơn: điền sẵn');
  const gd = await nd.locator('[data-testid=notice-guide]').innerText();
  say(gd.includes('Thông tư 91/2026/TT-BTC') && gd.includes('không còn huỷ hoá đơn'), 'hướng dẫn theo TT 91/2026');
  say((await nd.locator('[data-testid=line-nature]').innerText()) === 'Thông báo', 'loại 1: cột (8) Thông báo');
  await p.screenshot({ path: `erp/${name}-notice-form.png` });
  await nd.locator('[data-testid=notice-kind]').selectOption('2'); await p.waitForTimeout(300);
  say((await nd.locator('[data-testid=line-nature]').innerText()) === 'Giải trình', 'loại 2: cột (8) Giải trình');
  await nd.locator('button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);
  // 4b) Lập hoá đơn thay thế: chọn lý do (Phụ lục XVII QĐ 1233/QĐ-CT), mặc định 13.
  await p.goto(E + '/#/sales/einvoices'); await p.waitForTimeout(1500);
  const rr = p.locator('.dg-table tbody tr', { hasText: '1C26TAA' }).first();
  await rr.click({ button: 'right' }); await p.waitForTimeout(400);
  await p.getByText('Lập hoá đơn thay thế', { exact: true }).click(); await p.waitForTimeout(800);
  const rs = p.locator('[data-testid=adjust-reason]');
  say(await rs.inputValue() === '13' && (await rs.locator('option').allInnerTexts()).some((t) => t.startsWith('6 —')), 'thay thế: chọn lý do, mặc định 13');
  await p.screenshot({ path: `erp/${name}-replace-reason.png` });
  await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(300);
  // 5) Hoá đơn cần xử lý, lịch sử truyền nhận.
  await p.goto(E + '/#/sales/einvoice-problems'); await p.waitForTimeout(1500);
  const pg = await p.locator('.dg-table').first().innerText();
  say(pg.includes('Lỗi khi phát hành') && pg.includes('Ma so thue nguoi mua khong ton tai'), 'hoá đơn cần xử lý');
  await p.screenshot({ path: `erp/${name}-problems.png` });
  await p.locator('.seg button', { hasText: 'Lịch sử truyền nhận' }).click(); await p.waitForTimeout(1200);
  const eg = await p.locator('.dg-table').first().innerText();
  say(eg.includes('Phát hành') && eg.includes('Lập XML'), 'lịch sử truyền nhận');
  await p.screenshot({ path: `erp/${name}-events.png` });
  // 6) Thiết lập email gửi hoá đơn + mẫu thư.
  await p.goto(E + '/#/sales/einvoice-settings'); await p.waitForTimeout(1500);
  say((await p.locator('[data-testid=einv-cc]').inputValue()) === 'ketoan@test.local' && await p.locator('[data-testid=einv-auto]').isChecked(), 'thiết lập CC, tự gửi');
  await p.locator('button', { hasText: 'Soạn mẫu thư gửi hoá đơn' }).click(); await p.waitForTimeout(1000);
  const md = await p.locator('.dlg').innerText();
  say(md.includes('Số hoá đơn') && md.includes('Mã tra cứu') && !md.includes('Thêm mức'), 'hộp mẫu thư gửi hoá đơn');
  await p.screenshot({ path: `erp/${name}-mail.png` });
  await p.locator('.dlg button', { hasText: 'Đóng' }).last().click(); await p.waitForTimeout(300);
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

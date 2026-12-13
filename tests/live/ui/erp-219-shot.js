// Kiểm tra màn bảng kê hoá đơn đã lập sai 01/BK-ĐCTT (sau `python tests/live/t219.py ui`, trước clean). Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-219';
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

  // 1) Danh sách bảng kê + dòng trước / sau / chênh lệch.
  await p.goto(E + '/#/sales/einvoice-error-lists'); await p.waitForTimeout(1800);
  const g = await p.locator('.dg-table').first().innerText();
  say(g.includes('BK-R01') && g.includes('BK-D01') && g.includes('Thay thế') && g.includes('Điều chỉnh') && g.includes('Chưa lập'), 'danh sách bảng kê');
  await p.locator('.dg-table').first().locator('tbody tr', { hasText: 'BK-D01' }).click(); await p.waitForTimeout(1200);
  const rows = await p.locator('.dg-table').nth(1).innerText();
  say(rows.includes('Giảm số lượng từ 1 xuống 0') && rows.includes('Giảm số lượng từ 2 xuống 1'), 'điều chỉnh: ghi chú từng dòng');
  const sum = await p.locator('[data-testid=list-summary]').innerText();
  say(sum.includes('Điều chỉnh cho 2 hoá đơn') && sum.includes('lý do mã 13') && sum.includes('-550.000'), `tóm tắt chênh lệch (${sum})`);
  say(await p.locator('[data-testid=list-prepare]').isEnabled() && await p.locator('[data-testid=list-xlsx]').isEnabled(), 'nút lập hoá đơn xử lý / tải Excel');
  await p.screenshot({ path: `erp/${name}-list.png` });
  await p.locator('.dg-table').first().locator('tbody tr', { hasText: 'BK-R01' }).click(); await p.waitForTimeout(1200);
  say((await p.locator('[data-testid=list-prepare]').innerText()).includes('Lập lại'), 'bảng kê có bản nháp: lập lại hoá đơn xử lý');
  say(!(await p.locator('.toolbar button', { hasText: 'Sửa' }).isEnabled()), 'có hoá đơn xử lý: khoá sửa');
  // 2) Hộp sửa bảng kê điều chỉnh: hướng dẫn, chọn chứng từ điều chỉnh từng hoá đơn, hoá đơn đang ở bảng kê khác bị khoá.
  await p.locator('.dg-table').first().locator('tbody tr', { hasText: 'BK-D01' }).dblclick(); await p.waitForTimeout(1800);
  const dl = p.locator('.dlg');
  const gd = await dl.locator('[data-testid=list-guide]').innerText();
  say(gd.includes('Thông tư 91/2026/TT-BTC') && gd.includes('văn bản thoả thuận') && gd.includes('chứng từ chênh lệch'), 'hướng dẫn khoản 1 Điều 10');
  const ct = await dl.locator('[data-testid=list-candidates]').innerText();
  const picked = await dl.locator('[data-testid=list-candidates] input:not([type=checkbox])').evaluateAll((els) => els.map((e) => e.value));
  say(ct.includes('Chứng từ điều chỉnh') && ct.includes('Đang ở bảng kê BK-R01') && picked.filter((v) => v.includes('(giảm)')).length === 2,
    `ứng viên + chứng từ điều chỉnh (${picked.join(' | ')})`);
  say((await dl.locator('[data-testid=adjust-reason]').inputValue()) === '13', 'lý do mã 13');
  await p.screenshot({ path: `erp/${name}-form.png` });
  await dl.locator('[data-testid=list-kind]').selectOption('replace'); await p.waitForTimeout(500);
  say(!(await dl.locator('[data-testid=list-candidates]').innerText()).includes('Chứng từ điều chỉnh')
      && (await dl.locator('[data-testid=list-guide]').innerText()).includes('Thông tin sau'), 'đổi sang thay thế: bỏ cột chứng từ điều chỉnh');
  await dl.locator('button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);
  // 3) Màn Hoá đơn điện tử: hoá đơn gốc thấy bản thay thế theo bảng kê.
  await p.goto(E + '/#/sales/einvoices'); await p.waitForTimeout(1800);
  await p.screenshot({ path: `erp/${name}-einvoices.png` });
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

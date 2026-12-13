// Kiểm tra màn Hoá đơn › Sổ thông báo của cơ quan thuế (179) — sau `python tests/live/t223.py run`, trước clean. Tham số: <company_id>.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1500, height: 1000 } });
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

  await p.goto(E + '/#/invoice/tax-notices'); await p.waitForTimeout(1600);
  say(flat(await p.locator('body').innerText()).includes('Sổ thông báo của cơ quan thuế'), 'menu Hoá đơn có Sổ thông báo của cơ quan thuế');
  const g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('01/TB-RSĐT') && g.includes('15/TB-RS') && g.includes('Đã gửi 04/SS') && g.includes('01/TB-BSTT-NNT') && g.includes('01/TB-NSD')
      && g.includes('Không tiếp nhận') && g.includes('Ghi ở Thông báo 04/SS'), 'danh sách: RSĐT đã gửi 04/SS, BSTT, NSD, SSĐT không tiếp nhận, kết quả từ 04/SS');
  await p.locator('.dg-table tbody tr', { hasText: '15/TB-RS' }).first().click(); await p.waitForTimeout(400);
  const bottom = flat(await p.locator('.split-bottom').innerText());
  say(bottom.includes('Sai thuế suất mặt hàng') && bottom.includes('Không tìm thấy hoá đơn') && bottom.includes('1 hoá đơn trên thông báo không có trong phần mềm'),
    'dòng hoá đơn: khớp / không có trong phần mềm');
  await p.screenshot({ path: 'erp/erp-tax-notice-list.png' });
  await p.locator('[data-testid=taxnotice-open]').check(); await p.waitForTimeout(1000);
  const open = flat(await p.locator('.dg-table').first().innerText());
  say(!open.includes('15/TB-RS') && open.includes('19/TB-BS') && open.includes('16/TB-SS') && !open.includes('17/TB-SS'), 'lọc chưa xử lý: BSTT, SSĐT không tiếp nhận');
  await p.locator('[data-testid=taxnotice-open]').uncheck(); await p.waitForTimeout(800);
  await p.locator('[data-testid=taxnotice-new]').click(); await p.waitForTimeout(700);
  const d = p.locator('.dlg').last();
  say(flat(await d.locator('[data-testid=taxnotice-hint]').innerText()).includes('2 ngày kể từ ngày nhận'), 'hộp ghi thông báo: RSĐT hạn 2 ngày, có bảng hoá đơn');
  await d.locator('[data-testid=taxnotice-form]').selectOption('nsd'); await p.waitForTimeout(300);
  say(flat(await d.innerText()).includes('Phạm vi ngừng') && flat(await d.innerText()).includes('chặn phát hành'), 'chọn 01/TB-NSD: hiệu lực, phạm vi, cảnh báo chặn phát hành');
  await p.screenshot({ path: 'erp/erp-tax-notice-new.png' });
  await d.locator('button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);

  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();

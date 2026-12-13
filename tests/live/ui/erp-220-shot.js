// Kiểm tra tờ khai 01/ĐKTĐ-HĐĐT mẫu TT 91/2026, XML 2.1.1 (sau `python tests/live/t220.py run keep`, trước clean). Tham số: <company_id>.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const p = await browser.newPage({ viewport: { width: 1440, height: 1100 } });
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

  await p.goto(E + '/#/sales/einvoice-registration'); await p.waitForTimeout(1500);
  const g = await p.locator('.dg-table').first().innerText();
  say(g.includes('2.1.1') && g.includes('Không mã từ MTT') && g.includes('Hoá đơn thương mại'), 'danh sách: cột XML, hình thức, loại hoá đơn mới');
  say((await p.locator('[data-testid=reg-status]').innerText()).includes('TB-220'), 'dải tình trạng: đã được chấp nhận');
  await p.locator('.dg-table tbody tr', { hasText: 'Nháp' }).first().click(); await p.waitForTimeout(300);
  const bottom = await p.locator('.split-bottom').innerText();
  say(bottom.includes('08:30:15') && bottom.includes('23:59:59'), 'bảng chứng thư: thời hạn đến giây');
  await p.screenshot({ path: 'erp/erp-220-list.png' });
  await p.locator('.toolbar button', { hasText: 'Sửa' }).click(); await p.waitForTimeout(700);
  const dl = await p.locator('.dlg').innerText();
  say((await p.locator('[data-testid=reg-form-version]').innerText()).includes('Thông tư 91/2026'), 'hộp: mẫu TT 91, XML 2.1.1');
  const rep = await p.locator('[data-testid=reg-rep]').innerText();
  say(rep.includes('Ngày sinh') && rep.includes('Mã quốc tịch') && rep.includes('Số định danh cá nhân (12 số)'), 'mục người đại diện theo pháp luật');
  say(dl.includes('Không có mã của cơ quan thuế khởi tạo từ máy tính tiền') && dl.includes('khoản 1 Điều 11') && dl.includes('01/TTGD')
      && dl.includes('Hoá đơn thương mại') && dl.includes('7. Tổ chức cung cấp dịch vụ') && dl.includes('8. Đơn vị truyền nhận'), 'hộp: các mục mẫu TT 91');
  say(await p.locator('[data-testid=cert-from-0]').inputValue() === '2026-01-01T08:30:15', 'chứng thư: ô ngày giờ');
  const pv = await p.locator('[data-testid=reg-providers] input').evaluateAll((els) => els.map((e) => e.value));
  say(pv.includes('0102030405'), 'tổ chức cung cấp dịch vụ điền sẵn');
  await p.screenshot({ path: 'erp/erp-220-form.png', fullPage: true });
  await p.locator('.dlg .dlg-body, .dlg').first().evaluate((el) => { const b = el.querySelector('.dlg-body') || el; b.scrollTop = b.scrollHeight; });
  await p.waitForTimeout(200);
  await p.screenshot({ path: 'erp/erp-220-form2.png' });
  await p.locator('.dlg button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);

  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();

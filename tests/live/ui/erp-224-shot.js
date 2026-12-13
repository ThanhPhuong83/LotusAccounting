// Kiểm tra mục 6 "Đăng ký ủy nhiệm lập hóa đơn" trên màn tờ khai 01/ĐKTĐ-HĐĐT (180) — sau `python tests/live/t224.py run keep`, trước clean. Tham số: <company_id>.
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

  await p.goto(E + '/#/sales/einvoice-registration'); await p.waitForTimeout(1600);
  const g = flat(await p.locator('.dg-table').first().innerText());
  say(g.includes('Ủy nhiệm lập hoá đơn') && g.includes('Nhận ủy nhiệm lập hoá đơn') && g.includes('Đăng ký mới'), 'danh sách: cột loại tờ khai ghi ủy nhiệm / nhận ủy nhiệm');
  say(flat(await p.locator('[data-testid=reg-status]').innerText()).includes('TB-224-0'), 'đăng ký hiện hành là tờ khai đăng ký (TB-224-0)');
  await p.locator('.dg-table tbody tr', { hasText: 'Nhận ủy nhiệm lập hoá đơn' }).first().click(); await p.waitForTimeout(400);
  const v = flat(await p.locator('[data-testid=reg-delegations-view]').innerText());
  say(v.includes('Bên ủy nhiệm') && v.includes('Ho kinh doanh B') && v.includes('K26MAA') && v.includes('001090012399'), 'chi tiết: mục 6 với cột bên ủy nhiệm');
  await p.screenshot({ path: 'erp/erp-224-list.png' });

  await p.locator('button', { hasText: 'Lập tờ khai' }).click(); await p.waitForTimeout(800);
  const d = p.locator('.dlg').last();
  say(flat(await d.innerText()).includes('1. Hình thức hoá đơn'), 'tờ khai thường: có mục 1–4');
  await d.locator('[data-testid=reg-content]').selectOption('delegator'); await p.waitForTimeout(300);
  const t = flat(await d.innerText());
  say(!t.includes('1. Hình thức hoá đơn') && !t.includes('7. Tổ chức cung cấp') && t.includes('6. Đăng ký ủy nhiệm lập hoá đơn') && t.includes('Bên nhận ủy nhiệm')
      && t.includes('của cả bên ủy nhiệm và bên nhận ủy nhiệm'), 'chọn ủy nhiệm: ẩn mục 1–4, 7, 8; hiện mục 6 (bên nhận ủy nhiệm), chứng thư hai bên');
  await d.locator('[data-testid=deleg-add]').click(); await p.waitForTimeout(200);
  await d.locator('[data-testid=deleg-template-0]').selectOption('7');
  say((await d.locator('[data-testid=deleg-type-0]').inputValue()) === 'Hóa đơn thương mại điện tử', 'chọn mẫu 7: gợi ý tên loại hoá đơn');
  await d.locator('[data-testid=deleg-serial-0]').fill('k26xab');
  say((await d.locator('[data-testid=deleg-serial-0]').inputValue()) === 'K26XAB', 'ký hiệu tự in hoa');
  await d.locator('[data-testid=deleg-party-0]').fill('Cong ty Nhan Uy Nhiem');
  await d.locator('[data-testid=deleg-tax-0]').fill('0109998887');
  await d.locator('[data-testid=deleg-purpose-0]').fill('Lap hoa don ban hang qua san');
  await d.locator('[data-testid=deleg-pay-0]').fill('Ben nhan uy nhiem thu tien');
  await p.screenshot({ path: 'erp/erp-224-dialog.png' });
  await d.locator('[data-testid=reg-content]').selectOption('receiver'); await p.waitForTimeout(200);
  say(flat(await d.locator('[data-testid=reg-delegations]').innerText()).includes('Bên ủy nhiệm'), 'chọn nhận ủy nhiệm: cột 5 là bên ủy nhiệm');
  await d.locator('button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);

  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();

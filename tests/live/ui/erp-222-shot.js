// Kiểm tra màn Hoá đơn › Bảng tổng hợp dữ liệu hoá đơn điện tử 01/TH-HĐĐT (sau `python tests/live/t222.py run`, trước clean). Tham số: <company_id>.
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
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

  await p.goto(E + '/#/invoice/summaries'); await p.waitForTimeout(1500);
  say((await p.locator('body').innerText()).includes('Bảng tổng hợp dữ liệu hoá đơn điện tử'), 'menu Hoá đơn có Bảng tổng hợp 01/TH-HĐĐT');
  say((await p.locator('[data-testid=summary-setup]').innerText()).includes('01/ĐKTĐ'), 'cảnh báo chưa khai phương thức bảng tổng hợp trên 01/ĐKTĐ');
  const g = await p.locator('.dg-table').first().innerText();
  say(g.includes('Tháng 11/2026') && g.includes('Tháng 12/2026') && g.includes('Lần đầu') && g.includes('Bổ sung lần 1') && g.includes('CQT đã tiếp nhận')
      && g.includes('Không tiếp nhận') && g.includes('BK-T222'), 'danh sách: kỳ, lần đầu / bổ sung, trạng thái, bảng kê');
  await p.locator('.dg-table tbody tr', { hasText: 'Tháng 12/2026' }).filter({ hasText: 'Lần đầu' }).first().click(); await p.waitForTimeout(400);
  const bottom = await p.locator('.split-bottom').innerText();
  say(bottom.includes('Thay thế') && bottom.includes('00000001') && bottom.includes('Mới'), 'dòng bảng: trạng thái, hoá đơn liên quan');
  await p.screenshot({ path: 'erp/erp-222-list.png' });
  await p.locator('[data-testid=summary-new]').click(); await p.waitForTimeout(900);
  await p.locator('[data-testid=summary-no]').selectOption('12'); await p.waitForTimeout(700);
  const dl = await p.locator('.dlg').innerText();
  say(dl.includes('Hoá đơn chưa tổng hợp') && dl.includes('mỗi hoá đơn một bảng riêng'), 'hộp lập bảng: hướng dẫn, danh sách hoá đơn chưa tổng hợp');
  await p.screenshot({ path: 'erp/erp-222-new.png' });
  await p.locator('.dlg button', { hasText: 'Huỷ' }).click(); await p.waitForTimeout(300);
  await p.goto(E + '/#/sales/einvoice-series'); await p.waitForTimeout(1500);
  say((await p.locator('.dg-table').first().innerText()).includes('Gửi theo bảng TH'), 'danh mục ký hiệu: cột chuyển theo bảng tổng hợp');

  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok ? 'TẤT CẢ OK' : 'CÓ LỖI');
  await browser.close();
})();

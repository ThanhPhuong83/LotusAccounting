// In và gửi thư đơn mua hàng: nút In mở PDF, hộp Gửi thư (xem trước, gửi, cột Đã gửi thư), mẫu thư; đơn nháp / đã huỷ không gửi được.
// Chạy trong lúc `python tests/live/t318.py run ui` còn đợi Enter (đơn vị T318). Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const ctx = await browser.newContext({ viewport: { width: 1700, height: 950 } }); const p = await ctx.newPage();
    const shot = (n) => (dir ? p.screenshot({ path: `${dir}/326-${n}.png` }) : null);
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/purchase/orders'); await p.reload(); await p.waitForTimeout(2500);
    const bar = p.locator('.toolbar').first(); const send = bar.getByRole('button', { name: 'Gửi thư' });
    await p.locator('tr', { hasText: 'Nháp' }).first().click(); await p.waitForTimeout(500);
    say(await send.isDisabled() && await bar.getByRole('button', { name: 'In', exact: true }).isEnabled(), 'đơn nháp: in được, không gửi được');
    await p.locator('tr', { hasText: 'Hàng tháng 12' }).first().click(); await p.waitForTimeout(500);
    const pdf = p.waitForResponse((r) => /\/orders\/\d+\/pdf/.test(r.url())); await bar.getByRole('button', { name: 'In', exact: true }).click();
    const r = await pdf; say(r.status() === 200 && /pdf/.test(r.headers()['content-type']), 'nút In: lấy PDF'); await p.waitForTimeout(800);
    await p.bringToFront(); await send.click(); await p.waitForTimeout(1500);
    const dl = p.locator('.dlg').last(); let t = flat(await dl.innerText());
    say(await dl.locator('input[type=email]').inputValue() === 'ban.hang@ncc.vn' && /Đã gửi lần gần nhất/.test(t) && /đính kèm PO\d+\.pdf/.test(t), 'hộp gửi: địa chỉ nhà cung cấp, lần gửi trước, tệp kèm'); await shot('gui-thu');
    await dl.locator('textarea').fill('Nhờ giao trước 10 giờ'); await dl.getByRole('button', { name: 'Gửi lại' }).click(); await p.getByText(/Đã gửi PO\d+ tới/).waitFor({ timeout: 15000 }); await p.waitForTimeout(400);
    say(/Đã gửi PO\d+ tới ban.hang@ncc.vn/.test(flat(await p.locator('body').innerText())) && await p.locator('.dlg').count() === 0, 'gửi xong: báo, đóng hộp'); await shot('danh-sach');
    await p.locator('tr', { hasText: 'Hàng tháng 12' }).first().click(); await send.click(); await p.waitForTimeout(1200); await p.locator('.dlg').last().getByRole('button', { name: 'Mẫu thư…' }).click(); await p.waitForTimeout(1500);
    t = flat(await p.locator('.dlg').last().innerText()); say(/Câu đề nghị theo loại đơn/.test(t) && !/Thêm mức/.test(t), 'mẫu thư: trường của đơn hàng, một mẫu'); await shot('mau-thu');
    await p.keyboard.press('Escape'); await p.goto(E + '/#/sales/quotes'); await p.reload(); await p.waitForTimeout(2200);
    say(await p.getByRole('button', { name: 'Gửi thư' }).count() === 1 && flat(await p.locator('thead').first().innerText()).includes('Trạng thái'), 'báo giá: có nút Gửi thư');
    await p.goto(E + '/#/purchase/requests'); await p.reload(); await p.waitForTimeout(2200);
    say(await p.getByRole('button', { name: 'Gửi thư' }).count() === 0 && await p.getByRole('button', { name: 'In', exact: true }).count() === 1, 'đề nghị mua: chỉ in');
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();

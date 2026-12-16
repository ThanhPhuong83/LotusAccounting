// Sổ chi tiết bán hàng có chứng từ ngoại tệ (cột VND + nguyên tệ), màn không dùng tiền mặt có Trả qua tạm ứng, menu theo quyền hiện hành khi mở lại trang.
// Chạy sau `python tests/live/t296.py run` (đơn vị T296), trước clean. Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1900, height: 950 } })).newPage();
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    // Phiên lưu quyền cũ: mở lại trang phải lấy quyền hiện hành.
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; s.user.is_admin = false; s.user.permissions = []; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await p.goto(E + '/#/sales/register'); await p.reload(); await p.waitForTimeout(2500);
    say(await p.evaluate(() => JSON.parse(localStorage.getItem('erp.session')).user.is_admin) === true, 'mở lại trang: quyền hiện hành');
    const range = async () => { const d = p.locator('.toolbar input.inp, .report-bar input').filter({ hasNot: p.locator('[type=checkbox]') }); const n = await d.count(); const idx = []; for (let i = 0; i < n; i++) if (/^\d\d\/\d\d\/\d{4}$/.test(await d.nth(i).inputValue())) idx.push(i); await d.nth(idx[0]).fill('01/03/2026'); await d.nth(idx[1]).fill('31/03/2026'); await p.keyboard.press('Tab'); await p.getByRole('button', { name: 'Xem', exact: true }).click(); await p.waitForTimeout(1800); };
    await range(); let t = flat(await p.locator('body').innerText());
    say(t.includes('Đơn giá ngoại tệ') && t.includes('262.500') && t.includes('10,5'), 'sổ chi tiết bán hàng: đơn giá VND và nguyên tệ'); if (dir) await p.screenshot({ path: `${dir}/325-so-ban-hang.png` });
    await p.goto(E + '/#/tax/noncash'); await p.waitForTimeout(2000); await range(); t = flat(await p.locator('body').innerText());
    say(t.includes('Trả qua tạm ứng') && t.includes('Qua tạm ứng'), 'không dùng tiền mặt: nhắc khoản qua tạm ứng'); if (dir) await p.screenshot({ path: `${dir}/325-tam-ung.png` });
    say(errs.length === 0, 'không có lỗi trang ' + errs.join(' | '));
  } catch (e) { console.log('BAD ' + e.message); ok = false; } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();

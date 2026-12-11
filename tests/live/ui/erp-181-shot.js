// Kiểm tra thanh trạng thái (footer) của web: trang đăng nhập (bản quyền, phiên bản), khung ứng dụng (đơn vị, khoá sổ, người dùng, kết nối, phiên bản),
// mất kết nối (giả lập offline), màn hẹp ẩn bớt mục; hotline / link hướng dẫn (đã thiết lập: `python tests/live/t181.py ui` trước, clean sau; chưa thiết lập:
// quản trị thấy lời nhắc). Chạy với đơn vị 1 (chỉ đọc): node erp-181-shot.js [company_id] [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2] || 1);
  const name = process.argv[3] || 'erp-181';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const p = await ctx.newPage();
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  const E = 'http://localhost:5180';
  await p.goto(E); await p.waitForTimeout(1200);
  await p.evaluate(() => localStorage.removeItem('erp.session')); await p.reload(); await p.waitForTimeout(1000);
  const lg = await p.locator('.login-foot').innerText();
  say(/© \d{4} Scarlet Sails ERP · Phiên bản \d+\.\d+\.\d+/.test(lg), `trang đăng nhập: bản quyền, phiên bản (${lg})`);
  const sup = await p.evaluate(() => fetch('/api/support').then((r) => r.json()));
  if (sup.hotline) {
    say(lg.replace(/\s+/g, ' ').includes(`Hotline ${sup.hotline}`) && lg.includes(sup.guide_label), 'trang đăng nhập: hotline, link hướng dẫn');
    say((await p.locator('.login-foot a[href^="tel:"]').getAttribute('href')) === `tel:${sup.hotline_dial}`, 'đăng nhập: hotline bấm để gọi');
  }
  await p.screenshot({ path: `erp/${name}-login.png` });
  await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
  await p.waitForTimeout(1500);
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(2500);
  const f = p.locator('[data-testid=app-footer]');
  const t = await f.innerText();
  say(t.includes('MST') || t.includes('–'), 'footer: đơn vị');
  say(/(Đã khoá sổ đến tháng|Chưa khoá sổ tháng nào)/.test(t), 'footer: khoá sổ');
  say(t.includes('Đã kết nối') && t.includes('Ctrl K') && /Phiên bản \d/.test(t), `footer: kết nối, phím tắt, phiên bản (${t.replace(/\s+/g, ' ')})`);
  if (sup.hotline) {
    say(t.replace(/\s+/g, ' ').includes(`Hotline ${sup.hotline}`) && t.includes(sup.guide_label), 'footer: hotline, hướng dẫn');
    const g = p.locator('[data-testid=foot-guide]');
    say((await g.getAttribute('href')) === sup.guide_url && (await g.getAttribute('target')) === '_blank', 'footer: link hướng dẫn mở thẻ mới');
    say((await p.locator('[data-testid=foot-hotline]').getAttribute('href')) === `tel:${sup.hotline_dial}`, 'footer: hotline bấm để gọi');
    if (sup.support_email) say((await p.locator('[data-testid=foot-email]').getAttribute('href')) === `mailto:${sup.support_email}`, 'footer: email hỗ trợ bấm để soạn thư');
  } else say(t.includes('Thiết lập hotline, hướng dẫn'), 'chưa thiết lập: quản trị thấy lời nhắc');
  const box = await f.boundingBox();
  say(box && Math.round(box.y + box.height) === 900 && box.height <= 28, `footer nằm đáy màn hình (${JSON.stringify(box)})`);
  await p.screenshot({ path: `erp/${name}-app.png` });
  await ctx.setOffline(true); await p.waitForTimeout(800);
  say((await p.locator('[data-testid=foot-conn]').innerText()).includes('Mất kết nối'), 'mất mạng: báo mất kết nối');
  await p.locator('[data-testid=app-footer]').screenshot({ path: `erp/${name}-offline.png` });
  await ctx.setOffline(false); await p.waitForTimeout(1500);
  say((await p.locator('[data-testid=foot-conn]').innerText()).includes('Đã kết nối'), 'có mạng lại: đã kết nối');
  await p.setViewportSize({ width: 1000, height: 800 }); await p.waitForTimeout(500);
  say(!(await p.locator('[data-testid=app-footer]').innerText()).includes('Ctrl K'), 'màn hẹp: ẩn mục phụ');
  await p.goto(E + '/#/gl/periods'); await p.waitForTimeout(1000);
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
  if (errs.length) console.log('LỖI', errs);
  await browser.close();
})();

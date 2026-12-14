// Webhook & nhật ký API (208) trên đơn vị thử T240 (chạy sau `t240.py run` — bước 22 đã xoá webhook thử, còn nhật ký gọi API, trước clean):
// tự khai webhook trỏ tới cổng đóng (localhost:2599) → Gửi thử báo lỗi, lần gửi hiện Lỗi + nút Gửi lại, mở xem thân JSON; khai sai → báo lỗi; nhật ký gọi API có khoá HRM 240.
// Cuối kịch bản xoá webhook vừa tạo trên màn hình.
// Chạy: node erp-250-shot.js <id đơn vị T240>
const { chromium } = require('playwright');
const E = 'http://localhost:5180';
const cid = Number(process.argv[2]);

(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const pg = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    pg.on('dialog', (d) => d.accept());
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await pg.goto(E + '/#/sys/integrations'); await pg.reload(); await pg.waitForTimeout(1500);
    say(flat(await pg.locator('[data-testid=int-hooks]').innerText()).includes('Chưa khai webhook'), 'chưa có webhook');
    await pg.click('[data-testid=int-add]');
    await pg.fill('[aria-label="Tên webhook"]', 'UI 250');
    await pg.fill('[aria-label="Địa chỉ nhận"]', 'http://localhost:2599/hook');
    await pg.click('[data-testid=int-save]'); await pg.waitForTimeout(600);
    say(await pg.getByText('Chọn ít nhất một sự kiện.').first().isVisible(), 'không chọn sự kiện → báo lỗi');
    await pg.getByLabel('Ghi sổ chứng từ', { exact: true }).check();
    await pg.getByLabel('Sửa đối tượng', { exact: true }).check();
    await pg.click('[data-testid=int-save]'); await pg.waitForTimeout(800);
    const hooks = flat(await pg.locator('[data-testid=int-hooks]').innerText());
    say(hooks.includes('UI 250') && hooks.includes('Ghi sổ chứng từ, Sửa đối tượng'), 'lưu webhook: tên + sự kiện');
    await pg.click('[data-testid=int-ping]');
    // Cổng đóng trên Windows: kết nối bị từ chối sau vài giây (thử IPv6 rồi IPv4).
    say(await pg.getByText(/Gửi thử lỗi/).first().waitFor({ timeout: 20000 }).then(() => true, () => false), 'cổng đóng → gửi thử báo lỗi');
    await pg.waitForTimeout(800);
    await pg.screenshot({ path: 'erp/250-webhooks.png', fullPage: true });
    await pg.click('[data-testid=int-tab-deliveries]'); await pg.waitForTimeout(800);
    const dl = flat(await pg.locator('[data-testid=int-deliveries]').innerText());
    say(dl.includes('UI 250') && dl.includes('Gửi thử') && dl.includes('Lỗi'), 'lần gửi: gửi thử lỗi');
    say(await pg.locator('[data-testid=int-retry]').count() >= 1, 'có nút Gửi lại');
    await pg.locator('[data-testid=int-deliveries] tbody tr').first().click(); await pg.waitForTimeout(300);
    say(flat(await pg.locator('[data-testid=int-deliveries]').innerText()).includes('"event": "ping"'), 'mở xem thân JSON');
    await pg.screenshot({ path: 'erp/250-deliveries.png', fullPage: true });
    await pg.click('[data-testid=int-tab-api]'); await pg.waitForTimeout(500);
    const api = flat(await pg.locator('[data-testid=int-api]').innerText());
    say(api.includes('HRM 240') && api.includes('/api/integrations/payroll'), 'nhật ký gọi API: khoá HRM 240');
    await pg.click('[data-testid=int-tab-hooks]'); await pg.waitForTimeout(300);
    await pg.locator('[data-testid=int-hooks] button[title="Xoá"]').first().click(); await pg.waitForTimeout(800);
    say(flat(await pg.locator('[data-testid=int-hooks]').innerText()).includes('Chưa khai webhook'), 'xoá webhook vừa tạo');
    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo') && !(e.startsWith('400') && e.includes('/api/integrations/'))).length === 0,
      'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();

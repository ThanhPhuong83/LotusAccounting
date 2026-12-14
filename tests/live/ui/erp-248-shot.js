// Tin nhắn SMS / Zalo (206) trên đơn vị thử T240 (chạy sau `t240.py run` — bước 20 đã gửi tin qua nhà cung cấp giả, trước clean): màn cấu hình hiện đúng trường theo
// nhà cung cấp (HTTP: tiêu đề xác thực, mẫu thân; ZNS: mã mẫu), bật khi thiếu địa chỉ → báo lỗi; nhật ký có tin gửi / lỗi / bỏ qua; gửi thử khi kênh tắt → báo lỗi.
// Chạy: node erp-248-shot.js <id đơn vị T240>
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
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await pg.goto(E + '/#/sys/sms'); await pg.reload(); await pg.waitForTimeout(1500);
    const log = flat(await pg.locator('[data-testid=sms-log]').innerText());
    say(log.includes('Đã gửi') && log.includes('Lỗi') && log.includes('Bỏ qua') && log.includes('Nhắc nợ') && log.includes('KH01'), 'nhật ký: gửi / lỗi / bỏ qua, nhắc nợ KH01');
    say(await pg.locator('[aria-label="Mẫu thân"]').count() === 1 && await pg.locator('[aria-label="Mã mẫu ZNS"]').count() === 0, 'HTTP: có mẫu thân, không có mã mẫu ZNS');
    await pg.selectOption('[data-testid=sms-provider]', 'zalo_zns'); await pg.waitForTimeout(200);
    say(await pg.locator('[aria-label="Mẫu thân"]').count() === 0 && await pg.locator('[aria-label="Mã mẫu ZNS"]').count() === 1, 'ZNS: mã mẫu tin, ẩn mẫu thân');
    await pg.selectOption('[data-testid=sms-provider]', 'http');
    await pg.fill('[data-testid=sms-endpoint]', '');
    await pg.check('[data-testid=sms-enabled]');
    await pg.click('[data-testid=sms-save]'); await pg.waitForTimeout(800);
    say(await pg.getByText('Nhập địa chỉ gọi gửi tin').first().isVisible(), 'bật khi thiếu địa chỉ → báo lỗi');
    await pg.fill('[data-testid=sms-phone]', '0912345678');
    await pg.click('[data-testid=sms-test]'); await pg.waitForTimeout(800);
    say(await pg.getByText('Chưa bật kênh tin nhắn.').first().isVisible(), 'kênh đang tắt → gửi thử báo lỗi');
    await pg.screenshot({ path: 'erp/248-sms.png', fullPage: true });
    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo') && !(e.startsWith('400') && e.includes('/api/sms/'))).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();

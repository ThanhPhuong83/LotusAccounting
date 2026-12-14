// Điều khiển tác vụ nền trên màn Vận hành hệ thống (213): mở điều khiển "Dọn tệp nhập dữ liệu" (import-purge) → tạm dừng thiếu lý do báo lỗi;
// đặt chu kỳ riêng 2 giờ + tạm dừng có lý do → bảng hiện "2 giờ · riêng", nhãn Tạm dừng, lý do; "Theo cấu hình máy chủ" → trở lại 6 giờ.
// Cuối kịch bản luôn trả tác vụ về theo cấu hình máy chủ (qua API). Chạy: node erp-255-shot.js
const { chromium } = require('playwright');
const E = 'http://localhost:5180';
const K = 'import-purge';

(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  let pg;
  try {
    pg = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400 && !r.url().endsWith('/control')) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.goto(E + '/#/sys/ops'); await pg.reload(); await pg.waitForTimeout(1800);
    const row = pg.locator(`[data-testid=ops-job][data-key="${K}"]`);
    say(flat(await row.innerText()).includes('6 giờ'), 'mặc định chu kỳ 6 giờ');
    await row.locator('[data-testid=ops-control]').click(); await pg.waitForTimeout(400);
    await pg.check('[data-testid=ojc-paused]');
    await pg.click('[data-testid=ojc-save]'); await pg.waitForTimeout(600);
    say(await pg.getByText('Tạm dừng tác vụ phải ghi lý do.').first().isVisible(), 'tạm dừng thiếu lý do → báo lỗi');
    await pg.check('[data-testid=ojc-custom]');
    await pg.fill('[data-testid=ojc-num]', '2'); await pg.selectOption('[data-testid=ojc-unit]', '3600');
    await pg.fill('[data-testid=ojc-note]', 'Bao tri thu muc tep');
    await pg.screenshot({ path: 'erp/255-job-control.png' });
    await pg.click('[data-testid=ojc-save]'); await pg.waitForTimeout(1200);
    const t = flat(await row.innerText());
    say(t.includes('2 giờ') && t.includes('riêng · máy chủ 6 giờ') && await row.locator('[data-testid=ops-paused]').isVisible() && t.includes('Bao tri thu muc tep'),
      'bảng: 2 giờ (riêng), Tạm dừng, lý do: ' + t.slice(0, 160));
    await pg.screenshot({ path: 'erp/255-jobs.png', fullPage: true });
    await row.locator('[data-testid=ops-control]').click(); await pg.waitForTimeout(400);
    say(await pg.isChecked('[data-testid=ojc-paused]') && await pg.inputValue('[data-testid=ojc-num]') === '2', 'mở lại: giữ tạm dừng, 2 giờ');
    await pg.click('[data-testid=ojc-reset]'); await pg.waitForTimeout(1200);
    const t2 = flat(await row.innerText());
    say(t2.includes('6 giờ') && !t2.includes('riêng') && await row.locator('[data-testid=ops-paused]').count() === 0, 'theo cấu hình máy chủ → 6 giờ, hết tạm dừng');
    say(errs.filter((e) => !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    if (pg) await pg.evaluate((k) => {
      const s = JSON.parse(localStorage.getItem('erp.session'));
      return fetch(`/api/admin/ops/jobs/${k}/control`, { method: 'PUT', headers: { Authorization: 'Bearer ' + s.token, 'Content-Type': 'application/json', 'X-Company-Id': String(s.companyId) },
        body: JSON.stringify({ paused: false, interval_seconds: null, note: null }) });
    }, K).catch(() => undefined);
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();

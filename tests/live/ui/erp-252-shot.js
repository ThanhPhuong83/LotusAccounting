// Hướng dẫn theo màn hình + góp ý / báo lỗi (210) trên đơn vị thử T240 (chạy sau `t240.py run`, trước clean): màn Tin nhắn SMS / Zalo — nút "?" có hướng dẫn chuẩn (240),
// quản trị soạn bản riêng (tiêu đề + gạch đầu dòng) → hiển thị đúng thay bản chuẩn; gửi phiếu góp ý từ màn đó → phiếu ở Góp ý / báo lỗi kèm tên màn; trả lời + đổi trạng thái.
// Tự dọn: bỏ bản riêng (dùng chung), quay lại hướng dẫn chuẩn cuối kịch bản; phiếu nằm trong đơn vị T240 (clean xoá).
// Chạy: node erp-252-shot.js <id đơn vị T240>
const { chromium } = require('playwright');
const E = 'http://localhost:5180';
const cid = Number(process.argv[2]);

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
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    await pg.goto(E + '/#/sys/sms'); await pg.reload(); await pg.waitForTimeout(1500);
    say((await pg.locator('[data-testid=screen-guide]').getAttribute('class')).includes('is-on'), 'có hướng dẫn chuẩn: nút sáng');
    await pg.click('[data-testid=screen-guide]'); await pg.waitForTimeout(500);
    say(await pg.getByText('Hướng dẫn chuẩn của phần mềm.', { exact: false }).first().isVisible(), 'hộp hướng dẫn: bản chuẩn');
    await pg.click('[data-testid=guide-edit]');
    await pg.fill('[aria-label="Nội dung hướng dẫn"]', '# Cấu hình\nChọn nhà cung cấp rồi khai địa chỉ.\n- Bước 1: bật kênh\n- Bước 2: gửi thử\n\nToken đặt trong biến môi trường.');
    await pg.click('[data-testid=guide-save]'); await pg.waitForTimeout(800);
    const g = pg.locator('[data-testid=guide-text]');
    say(await g.locator('h4').innerText() === 'Cấu hình' && await g.locator('li').count() === 2 && await g.locator('p').count() === 2, 'hướng dẫn riêng: tiêu đề, 2 gạch đầu dòng, 2 đoạn');
    say(await pg.getByText('Hướng dẫn riêng của đơn vị', { exact: false }).first().isVisible(), 'hộp hướng dẫn: ghi là bản riêng');
    await pg.screenshot({ path: 'erp/252-guide.png' });
    await pg.keyboard.press('Escape'); await pg.waitForTimeout(300);
    await pg.click('[data-testid=screen-issue]'); await pg.waitForTimeout(400);
    await pg.selectOption('[aria-label="Loại phiếu"]', 'request');
    await pg.fill('[aria-label="Tiêu đề phiếu"]', 'Them nha cung cap moi');
    await pg.fill('[aria-label="Nội dung phiếu"]', 'De nghi them mau tin.');
    await pg.click('[data-testid=issue-send]');
    say(await pg.getByText(/Đã gửi phiếu #\d+/).first().waitFor({ timeout: 5000 }).then(() => true, () => false), 'gửi phiếu góp ý từ màn');
    await pg.goto(E + '/#/sys/issues'); await pg.waitForTimeout(1500);
    const grid = flat(await pg.locator('.dg-table').first().innerText());
    say(grid.includes('Them nha cung cap moi') && grid.includes('Tin nhắn SMS / Zalo') && grid.includes('Đề xuất'), 'danh sách: phiếu kèm tên màn, loại');
    await pg.locator('.dg-table tbody tr', { hasText: 'Them nha cung cap moi' }).first().click(); await pg.waitForTimeout(800);
    await pg.fill('[aria-label="Trả lời"]', 'Da ghi nhan.');
    await pg.click('[data-testid=issue-reply]'); await pg.waitForTimeout(800);
    await pg.selectOption('[aria-label="Trạng thái phiếu"]', 'resolved'); await pg.waitForTimeout(800);
    const det = flat(await pg.locator('[data-testid=issue-detail]').innerText());
    say(det.includes('Da ghi nhan.') && await pg.locator('[aria-label="Trạng thái phiếu"]').inputValue() === 'resolved', 'trả lời + đổi trạng thái Đã xử lý');
    await pg.screenshot({ path: 'erp/252-issues.png', fullPage: true });
    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    // Dọn bản riêng (dùng chung mọi đơn vị) — quay lại hướng dẫn chuẩn.
    try {
      await pg.goto(E + '/#/sys/sms'); await pg.waitForTimeout(1200);
      await pg.click('[data-testid=screen-guide]'); await pg.waitForTimeout(500);
      if (await pg.locator('[data-testid=guide-restore]').count()) {
        await pg.click('[data-testid=guide-restore]'); await pg.waitForTimeout(300);
        await pg.getByRole('button', { name: 'Đồng ý' }).click(); await pg.waitForTimeout(600);
      }
      say(await pg.getByText('Hướng dẫn chuẩn của phần mềm.', { exact: false }).first().isVisible(), 'dọn: quay lại hướng dẫn chuẩn');
    } catch (e) { say(false, 'dọn hướng dẫn: ' + e.message); }
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();

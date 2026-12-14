// Cấu hình cột theo đơn vị (209) trên đơn vị thử T240 (chạy sau `t240.py run`, trước clean): bảng Phê duyệt chứng từ — quản trị mở "Cấu hình cột cho đơn vị",
// ẩn cột Quy trình, đổi tên Người gửi, đưa Đã chờ lên trước Trạng thái → tiêu đề bảng đổi theo; tải lại vẫn giữ; Trả mặc định → như cũ (tự dọn).
// Chạy: node erp-251-shot.js <id đơn vị T240>
const { chromium } = require('playwright');
const E = 'http://localhost:5180';
const cid = Number(process.argv[2]);

(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const heads = async (pg) => (await pg.locator('.dg-table thead tr').first().locator('th').allInnerTexts()).map((s) => s.trim()).filter(Boolean);
  try {
    const pg = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s));
      localStorage.removeItem('erp.grid.approvals'); }, cid);
    await pg.goto(E + '/#/overview/approvals'); await pg.reload(); await pg.waitForTimeout(1500);
    const before = await heads(pg);
    say(before.includes('Quy trình') && before.includes('Người gửi') && before.indexOf('Đã chờ') > before.indexOf('Trạng thái'), 'mặc định: có Quy trình, Người gửi; Đã chờ sau Trạng thái');
    await pg.click('[data-testid=grid-layout]'); await pg.waitForTimeout(400);
    await pg.uncheck('[aria-label="Hiện Quy trình"]');
    await pg.fill('[aria-label="Tên Người gửi"]', 'Người lập đề nghị');
    for (let i = 0; i < 3; i++) await pg.click('[aria-label="Lên Đã chờ"]');
    await pg.screenshot({ path: 'erp/251-grid-layout-dialog.png' });
    await pg.click('[data-testid=gl-save]'); await pg.waitForTimeout(1000);
    const after = await heads(pg);
    say(!after.includes('Quy trình') && after.includes('Người lập đề nghị') && !after.includes('Người gửi') && after.indexOf('Đã chờ') < after.indexOf('Trạng thái'),
      'sau khi lưu: ẩn Quy trình, đổi tên, Đã chờ lên trước Trạng thái');
    await pg.reload(); await pg.waitForTimeout(1800);
    const again = await heads(pg);
    say(again.join('|') === after.join('|'), 'tải lại vẫn giữ cấu hình');
    await pg.screenshot({ path: 'erp/251-grid-layout.png' });
    await pg.click('[data-testid=grid-layout]'); await pg.waitForTimeout(400);
    await pg.click('[data-testid=gl-reset]'); await pg.waitForTimeout(400);
    await pg.getByRole('button', { name: /^(OK|Đồng ý|Xác nhận|Có)$/ }).first().click(); await pg.waitForTimeout(1000);
    const reset = await heads(pg);
    say(reset.join('|') === before.join('|'), 'Trả mặc định → như cũ');
    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();

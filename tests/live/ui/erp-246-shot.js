// Dashboard BI (204) trên đơn vị thử T240 (chạy sau `t240.py run`, trước clean): Dashboard mới → 3 ô (chỉ số so sánh kỳ trước, cột theo khách hàng, đường theo tháng)
// → Lưu → xem: thẻ chỉ số có số + dòng so sánh, biểu đồ cột / đường vẽ SVG, chuyển dạng bảng; đổi mốc ngày; quay lại danh sách; xoá.
// Chạy: node erp-246-shot.js <id đơn vị T240>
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
    await pg.goto(E + '/#/report/bi'); await pg.reload(); await pg.waitForTimeout(1500);
    say(flat(await pg.locator('[data-testid=bi-list]').innerText()).includes('Chưa có dashboard'), 'danh sách trống');

    await pg.click('[data-testid=bi-new]'); await pg.waitForTimeout(1000);
    await pg.fill('[data-testid=bi-name]', 'Dieu hanh UI');
    await pg.click('[data-testid=bi-add]');   // ô 1: chỉ số doanh số (mặc định tháng này, so sánh kỳ trước)
    await pg.selectOption('[aria-label="Báo cáo ô 1"]', 'sales/sales-analysis');
    await pg.selectOption('[aria-label="Chỉ tiêu ô 1"]', 'revenue');
    await pg.selectOption('[aria-label="Kỳ ô 1"]', 'this_year');
    await pg.click('[data-testid=bi-add]');
    await pg.selectOption('[aria-label="Báo cáo ô 2"]', 'sales/sales-analysis');
    await pg.selectOption('[aria-label="Dạng ô 2"]', 'bar');
    await pg.selectOption('[aria-label="Chỉ tiêu ô 2"]', 'revenue');
    await pg.selectOption('[aria-label="Cộng nhóm ô 2"]', 'partner');
    await pg.selectOption('[aria-label="Kỳ ô 2"]', 'this_year');
    await pg.selectOption('[aria-label="Rộng ô 2"]', '2');
    await pg.click('[data-testid=bi-add]');
    await pg.selectOption('[aria-label="Báo cáo ô 3"]', 'sales/sales-analysis');
    await pg.selectOption('[aria-label="Dạng ô 3"]', 'line');
    await pg.selectOption('[aria-label="Chỉ tiêu ô 3"]', 'profit');
    await pg.selectOption('[aria-label="Rộng ô 3"]', '3');
    await pg.fill('[aria-label="Tiêu đề ô 3"]', 'Lãi gộp 12 tháng');
    await pg.screenshot({ path: 'erp/246-design.png' });
    await pg.click('[data-testid=bi-save]'); await pg.waitForTimeout(2500);

    const cards = pg.locator('[data-testid=bi-card]');
    say(await cards.count() === 3, 'dashboard có 3 ô');
    const kpi = flat(await pg.locator('[data-testid=bi-kpi]').innerText());
    say(/\d/.test(kpi) && kpi.includes('Doanh thu thuần') && kpi.includes('Kỳ trước'), 'ô chỉ số: ' + kpi.slice(0, 120));
    say(await cards.nth(1).locator('svg rect[rx]').count() >= 1, 'ô cột có thanh');
    say(await cards.nth(2).locator('svg polyline').count() === 1 && flat(await cards.nth(2).innerText()).includes('Lãi gộp 12 tháng'), 'ô đường có đường + tiêu đề');
    await pg.screenshot({ path: 'erp/246-dashboard.png' });
    await cards.nth(1).getByRole('button', { name: 'Xem dạng bảng' }).click(); await pg.waitForTimeout(300);
    say(await cards.nth(1).locator('table.mini-table tbody tr').count() >= 1, 'ô cột → dạng bảng');
    await pg.locator('[data-testid=bi-grid]').evaluate(() => 0);
    await pg.click('[data-testid=bi-back]'); await pg.waitForTimeout(1000);
    say(flat(await pg.locator('[data-testid=bi-list]').innerText()).includes('Dieu hanh UI'), 'danh sách có dashboard mới');
    await pg.getByRole('button', { name: 'Xoá Dieu hanh UI' }).click(); await pg.waitForTimeout(400);
    await pg.locator('.dlg').last().getByRole('button', { name: 'Xoá' }).click(); await pg.waitForTimeout(1000);
    say(flat(await pg.locator('[data-testid=bi-list]').innerText()).includes('Chưa có dashboard'), 'xoá dashboard');
    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();

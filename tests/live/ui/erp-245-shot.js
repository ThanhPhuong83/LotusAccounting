// Báo cáo tự thiết kế (203) trên đơn vị thử T240 (chạy sau `t240.py run`, trước clean): Thiết kế mới → chọn nguồn Doanh số, cộng nhóm mặt hàng,
// thêm cột tự tính (công thức sai → báo lỗi, sửa lại), sắp xếp theo cột tự tính, chọn cột hiện → Lưu → mở báo cáo, Xem → bảng có cột tự tính theo thứ tự;
// không có nút Hẹn giờ gửi / Tệp xuất; quay lại danh sách; xoá.
// Chạy: node erp-245-shot.js <id đơn vị T240>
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
    await pg.goto(E + '/#/report/custom'); await pg.reload(); await pg.waitForTimeout(1500);
    say(flat(await pg.locator('[data-testid=cr-list]').innerText()).includes('Chưa có báo cáo tự thiết kế'), 'danh sách trống');

    await pg.click('[data-testid=cr-new]'); await pg.waitForTimeout(800);
    await pg.selectOption('[data-testid=cr-source]', 'sales/sales-analysis'); await pg.waitForTimeout(300);
    await pg.fill('[data-testid=cr-name]', 'Lai theo mat hang UI');
    await pg.selectOption('.dlg select[aria-label="Cộng nhóm cấp 1"]', 'item');
    await pg.click('[data-testid=cr-add-formula]');
    await pg.fill('[aria-label="Tên cột tự tính 1"]', 'Lãi / SL');
    await pg.selectOption('[aria-label="Kiểu cột tự tính 1"]', 'price');
    await pg.fill('[aria-label="Công thức 1"]', 'profit / margin');
    await pg.click('[data-testid=cr-save]'); await pg.waitForTimeout(800);
    say(await pg.getByText('Chỉ tiêu "margin" không có trong nguồn').first().isVisible(), 'công thức dùng chỉ tiêu tính → báo lỗi, chưa lưu');
    await pg.fill('[aria-label="Công thức 1"]', 'profit / qty');
    await pg.selectOption('.dlg select[aria-label="Sắp xếp theo"]', 'x1');
    for (const c of ['Nhóm / diễn giải', 'Lãi / SL', 'Số lượng', 'Doanh thu thuần'])
      await pg.locator('.dlg label').filter({ hasText: new RegExp(`^\\s*${c.replace('/', '\\/')}$`) }).locator('input[type=checkbox]').check();
    await pg.screenshot({ path: 'erp/245-design.png' });
    await pg.click('[data-testid=cr-save]'); await pg.waitForTimeout(2000);

    // Lưu xong → mở báo cáo; Xem.
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1800);
    const head = flat(await pg.locator('table.eng-table thead').innerText());
    say(head.startsWith('Mặt hàng') && head.indexOf('Lãi / SL') < head.indexOf('Số lượng') && head.indexOf('Số lượng') < head.indexOf('Doanh thu thuần') && !head.includes('Giá vốn'),
      'bảng theo cột thiết kế: ' + head);
    const vals = await pg.locator('table.eng-table tbody tr.eng-row td:nth-child(2)').allInnerTexts();
    const nums = vals.filter((v) => v.trim()).map((v) => Number(v.replace(/\./g, '').replace(',', '.').replace(/[()]/g, '')));
    say(nums.length > 0 && nums.every((v, i) => i === 0 || nums[i - 1] >= v), 'sắp xếp giảm dần theo Lãi / SL: ' + vals.join(' | '));
    say(await pg.locator('[data-testid=rsch-open]').count() === 0 && await pg.getByRole('button', { name: 'Tệp xuất' }).count() === 0 && await pg.getByTestId('report-more').count() === 0
      && await pg.getByRole('button', { name: 'Excel' }).count() === 1, 'không hẹn giờ / tệp xuất nền; có Excel');
    say(flat(await pg.locator('.fs-note').innerText()).includes('Lãi / SL = profit / qty'), 'ghi chú có công thức');
    await pg.screenshot({ path: 'erp/245-report.png' });

    await pg.click('[data-testid=cr-back]'); await pg.waitForTimeout(1000);
    const list = flat(await pg.locator('[data-testid=cr-list]').innerText());
    say(list.includes('Lai theo mat hang UI') && list.includes('Doanh số bán hàng phân tích'), 'danh sách có báo cáo mới');
    await pg.getByRole('button', { name: 'Xoá Lai theo mat hang UI' }).click(); await pg.waitForTimeout(400);
    await pg.locator('.dlg').last().getByRole('button', { name: 'Xoá' }).click(); await pg.waitForTimeout(1000);
    say(flat(await pg.locator('[data-testid=cr-list]').innerText()).includes('Chưa có báo cáo tự thiết kế'), 'xoá báo cáo');
    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo') && !(e.startsWith('400') && e.includes('/api/custom-reports'))).length === 0,
      'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();

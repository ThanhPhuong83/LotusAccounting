// Kiểm tra dữ liệu trước khi xuất — báo cáo phân tích (động cơ chung) trên đơn vị thử T240 (chạy sau `t240.py run`, trước clean): nút Kiểm tra, hộp cảnh báo
// khi bấm Excel (hoá đơn nháp không có trong báo cáo, giá xuất cần tính lại, kỳ chưa khoá), Huỷ không xuất, Vẫn xuất tải tệp; gồm chứng từ nháp → không hỏi lại.
// Không ghi dữ liệu. Chạy: node erp-241-shot.js <id đơn vị T240>
const { chromium } = require('playwright');
const E = 'http://localhost:5180';
const cid = Number(process.argv[2]);

(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const pg = await browser.newPage({ viewport: { width: 1600, height: 1000 }, acceptDownloads: true });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);
    await pg.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    await pg.goto(E + '/#/sales/sales-analysis'); await pg.reload(); await pg.waitForTimeout(1500);
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);

    await pg.getByRole('button', { name: 'Kiểm tra' }).click(); await pg.waitForTimeout(800);
    const dlg = pg.locator('.dlg');
    const txt = await dlg.innerText();
    say(txt.includes('Kiểm tra dữ liệu') && txt.includes('chứng từ chưa ghi sổ') && txt.includes('chưa khoá sổ'), 'nút Kiểm tra: nháp + kỳ chưa khoá');
    say(await dlg.getByRole('button', { name: 'Xử lý' }).count() >= 1, 'có nút mở màn xử lý');
    await pg.screenshot({ path: 'erp/241-check.png' });
    await dlg.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();

    await pg.getByRole('button', { name: 'Excel' }).click(); await pg.waitForTimeout(800);
    say((await dlg.innerText()).includes('Kiểm tra dữ liệu trước khi xuất'), 'bấm Excel → hỏi lại vì có cảnh báo');
    await pg.screenshot({ path: 'erp/241-before-export.png' });
    await dlg.getByRole('button', { name: 'Huỷ' }).click();
    say(await pg.locator('.dlg').count() === 0, 'Huỷ: không xuất');
    await pg.getByRole('button', { name: 'Excel' }).click(); await pg.waitForTimeout(800);
    const [dl] = await Promise.all([pg.waitForEvent('download', { timeout: 15000 }), dlg.getByRole('button', { name: 'Vẫn xuất' }).click()]);
    say(dl.suggestedFilename().endsWith('.xlsx'), 'Vẫn xuất: tải tệp ' + dl.suggestedFilename());

    // Gồm chứng từ nháp → chỉ còn lưu ý (giá xuất cần tính lại vẫn hỏi nếu có).
    await pg.getByText('Gồm chứng từ chưa ghi sổ').click();
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    await pg.getByRole('button', { name: 'Kiểm tra' }).click(); await pg.waitForTimeout(800);
    say((await dlg.innerText()).includes('Báo cáo gồm 1 chứng từ chưa ghi sổ'), 'gồm chứng từ nháp → lưu ý "Báo cáo gồm …"');
    await dlg.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();

    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();

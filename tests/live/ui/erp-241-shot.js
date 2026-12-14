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

    // Không hỏi lại trong phiên: đánh dấu rồi Vẫn xuất → lần sau xuất thẳng (kể cả tải lại trang), nhắc ngắn; Kiểm tra có "Hỏi lại khi xuất" → hỏi lại.
    await pg.getByRole('button', { name: 'Excel' }).click(); await pg.waitForTimeout(800);
    await dlg.getByLabel('Không hỏi lại các cảnh báo này trong phiên làm việc').check();
    await pg.screenshot({ path: 'erp/241-dont-ask.png' });
    await Promise.all([pg.waitForEvent('download', { timeout: 15000 }), dlg.getByRole('button', { name: 'Vẫn xuất' }).click()]);
    await pg.reload(); await pg.waitForTimeout(1500);
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    const [dl2] = await Promise.all([pg.waitForEvent('download', { timeout: 15000 }), pg.getByRole('button', { name: 'Excel' }).click()]);
    await pg.waitForTimeout(300);
    say(!!dl2 && await pg.locator('.dlg').count() === 0 && (await pg.locator('body').innerText()).includes('đã chọn không hỏi lại'),
      'đã chọn không hỏi lại → xuất thẳng (sau tải lại trang), có nhắc');
    await pg.getByRole('button', { name: 'Kiểm tra' }).click(); await pg.waitForTimeout(800);
    say((await dlg.innerText()).includes('Đã chọn không hỏi lại'), 'Kiểm tra: ghi đã chọn không hỏi lại');
    await dlg.getByRole('button', { name: 'Hỏi lại khi xuất' }).click();
    await dlg.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();
    await pg.getByRole('button', { name: 'Excel' }).click(); await pg.waitForTimeout(800);
    say((await dlg.innerText()).includes('Kiểm tra dữ liệu trước khi xuất'), 'Hỏi lại khi xuất → xuất lại hỏi');
    await dlg.getByRole('button', { name: 'Huỷ' }).click();

    // Gồm chứng từ nháp → chỉ còn lưu ý (giá xuất cần tính lại vẫn hỏi nếu có).
    await pg.getByText('Gồm chứng từ chưa ghi sổ').click();
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    await pg.getByRole('button', { name: 'Kiểm tra' }).click(); await pg.waitForTimeout(800);
    say((await dlg.innerText()).includes('Báo cáo gồm 1 chứng từ chưa ghi sổ'), 'gồm chứng từ nháp → lưu ý "Báo cáo gồm …"');
    await dlg.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();

    // So sánh kỳ: xem tháng 4 (không nháp) so với kỳ tự chọn cả năm 2026 → kiểm cả kỳ so sánh, cảnh báo ghi kèm kỳ so sánh.
    await pg.getByText('Gồm chứng từ chưa ghi sổ', { exact: true }).click();
    const setDate = async (loc, v) => { await loc.fill(v); await loc.press('Tab'); };
    await setDate(pg.locator('label.tb-field:has-text("Từ ngày") input').first(), '01/04/2026');
    await setDate(pg.locator('label.tb-field:has-text("Đến ngày") input').first(), '30/04/2026');
    await pg.selectOption('select[aria-label="Cộng nhóm cấp 1"]', 'item');
    await pg.selectOption('select[aria-label="Kỳ so sánh"]', 'custom');
    await setDate(pg.locator('label.tb-field:has-text("So sánh từ") input').first(), '01/01/2026');
    await setDate(pg.locator('label.tb-field:has-text("đến") >> nth=-1').locator('input').first(), '31/12/2026');
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    await pg.getByRole('button', { name: 'Kiểm tra' }).click(); await pg.waitForTimeout(800);
    const t3 = await dlg.innerText();
    say(t3.includes('(kỳ so sánh 01/01/2026 – 31/12/2026)') && t3.includes('chứng từ chưa ghi sổ'), 'so sánh kỳ: kiểm cả kỳ so sánh (nháp ở kỳ so sánh)');
    await pg.screenshot({ path: 'erp/241-check-compare.png' });
    await dlg.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();

    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();

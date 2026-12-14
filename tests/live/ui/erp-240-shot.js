// Kiểm tra báo cáo phân tích — động cơ chung (196) trên trình duyệt (quản trị, đơn vị 1, chỉ đọc): nhóm "Báo cáo phân tích" ở menu, Doanh số bán hàng
// phân tích cộng nhóm 1 cấp (dòng tổng hợp + TỔNG CỘNG), 2 cấp + dòng chi tiết, tuỳ chọn gồm chứng từ chưa ghi sổ, ghi chú cách tính, nút Excel / PDF;
// báo cáo TSCĐ (nguồn tính bằng C#) và chi phí (sổ cái, không có tuỳ chọn nháp). Không ghi dữ liệu.
const { chromium } = require('playwright');
const E = 'http://localhost:5180';

(async () => {
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  try {
    const pg = await browser.newPage({ viewport: { width: 1600, height: 1000 } });
    pg.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await pg.goto(E);
    await pg.fill('input[autocomplete=username]', 'admin'); await pg.fill('input[type=password]', 'Admin@123'); await pg.keyboard.press('Enter');
    await pg.waitForTimeout(1500);

    await pg.goto(E + '/#/sales/sales-analysis'); await pg.waitForTimeout(1500);
    say(await pg.getByText('Báo cáo phân tích').first().isVisible().catch(() => false), 'menu có nhóm "Báo cáo phân tích"');
    say(await pg.locator('.fs-note').innerText().then((t) => t.includes('trả lại')), 'ghi chú cách tính');
    say(await pg.getByText('Gồm chứng từ chưa ghi sổ').isVisible(), 'tuỳ chọn gồm chứng từ chưa ghi sổ');
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    const groups = await pg.locator('tr.eng-row').count();
    const totalTxt = await pg.locator('tr.eng-total').innerText();
    say(groups > 0 && totalTxt.includes('TỔNG CỘNG'), `cộng theo khách hàng: ${groups} dòng + TỔNG CỘNG`);
    say(await pg.getByRole('button', { name: 'Excel' }).isEnabled() && await pg.getByRole('button', { name: 'PDF' }).isEnabled(), 'nút Excel / PDF');
    await pg.screenshot({ path: 'erp/240-sales-g1.png' });

    await pg.selectOption('select[aria-label="Cộng nhóm cấp 1"]', 'item');
    await pg.selectOption('select[aria-label="Cộng nhóm cấp 2"]', 'month');
    await pg.getByText('Hiện dòng chi tiết').click();
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    const l1 = await pg.locator('tr.eng-group.eng-l1').count();
    const l2 = await pg.locator('tr.eng-group.eng-l2').count();
    const det = await pg.locator('tr.eng-detail').count();
    say(l1 > 0 && l2 >= l1 && det >= l2, `2 cấp + chi tiết: ${l1} nhóm hàng, ${l2} nhóm tháng, ${det} dòng chi tiết`);
    say((await pg.locator('.report-head .muted').innerText()).includes('mặt hàng / tháng'), 'tiêu đề phụ ghi chiều cộng nhóm');
    await pg.screenshot({ path: 'erp/240-sales-g2.png' });

    // Sắp theo doanh thu giảm dần + 3 nhóm đầu (các nhóm sau gộp một dòng).
    await pg.selectOption('select[aria-label="Cộng nhóm cấp 2"]', '');
    await pg.getByText('Hiện dòng chi tiết').click();
    await pg.selectOption('select[aria-label="Sắp theo chỉ tiêu"]', 'revenue');
    await pg.fill('input[aria-label="Số nhóm đầu"]', '3');
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    const topRows = await pg.locator('tr.eng-row').count();
    const other = await pg.locator('tr.eng-other').count();
    const sub = await pg.locator('.report-head .muted').innerText();
    say(topRows <= 3 && sub.includes('giảm dần') && sub.includes('3 nhóm đầu'), `Top 3 theo doanh thu: ${topRows} dòng, ${other} dòng gộp — ${sub}`);
    await pg.screenshot({ path: 'erp/240-sales-top.png' });

    // So sánh cùng kỳ năm trước theo doanh thu, sắp theo % tăng / giảm.
    await pg.fill('input[aria-label="Số nhóm đầu"]', '');
    await pg.selectOption('select[aria-label="Kỳ so sánh"]', 'year');
    // Chọn chỉ tiêu so sánh (ô tích): bật Doanh thu thuần, tắt chỉ tiêu mặc định.
    const pickOnly = async (labels) => {
      await pg.getByRole('button', { name: 'Chỉ tiêu so sánh' }).click();
      const menu = pg.getByRole('group', { name: 'Các chỉ tiêu so sánh' });
      for (const l of labels) await menu.getByLabel('So sánh ' + l, { exact: true }).check();
      for (const box of await menu.locator('input[type=checkbox]').all())
        if (!labels.includes((await box.getAttribute('aria-label')).replace('So sánh ', '')) && await box.isChecked()) await box.uncheck();
      await pg.keyboard.press('Escape'); await pg.locator('.report-head').click({ position: { x: 5, y: 5 } }).catch(() => {});
    };
    await pickOnly(['Doanh thu thuần']);
    await pg.selectOption('select[aria-label="Sắp theo chỉ tiêu"]', 'cmp_pct');
    say(!(await pg.getByText('Hiện dòng chi tiết').isVisible().catch(() => false)), 'so sánh kỳ: ẩn tuỳ chọn dòng chi tiết');
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    const head = await pg.locator('thead').innerText();
    const sub2 = await pg.locator('.report-head .muted').innerText();
    say(head.includes('cùng kỳ năm trước') && head.includes('Chênh lệch') && head.includes('% tăng / giảm') && sub2.includes('01/01/2025'),
      `cột so sánh cùng kỳ năm trước — ${sub2}`);
    await pg.screenshot({ path: 'erp/240-sales-compare.png' });

    // Nhiều chỉ tiêu: thêm Lãi gộp → mỗi chỉ tiêu có cột so sánh ngay sau, tên cột chênh lệch ghi kèm chỉ tiêu; sắp theo chênh lệch lãi gộp.
    await pickOnly(['Doanh thu thuần', 'Lãi gộp']);
    say((await pg.getByRole('button', { name: 'Chỉ tiêu so sánh' }).innerText()).includes('(+1)'), 'nút chỉ tiêu ghi (+1)');
    await pg.selectOption('select[aria-label="Sắp theo chỉ tiêu"]', 'cmp_diff.profit');
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    const hm = (await pg.locator('thead th').allInnerTexts()).map((t) => t.trim());
    const iRev = hm.indexOf('Doanh thu thuần'), iMar = hm.indexOf('Lãi gộp');
    say(hm[iRev + 1] === 'Doanh thu thuần cùng kỳ năm trước' && hm[iRev + 2] === 'Chênh lệch doanh thu thuần' && hm[iMar + 1] === 'Lãi gộp cùng kỳ năm trước'
      && hm[iMar + 2] === 'Chênh lệch lãi gộp' && (await pg.locator('.report-head .muted').innerText()).includes('Sắp theo chênh lệch lãi gộp'),
      `so sánh 2 chỉ tiêu: ${hm.join(' | ')}`);
    await pg.screenshot({ path: 'erp/240-sales-compare-multi.png' });

    // Cộng nhóm theo tháng, so với cùng kỳ năm trước: mỗi tháng 2026 ghép đúng tháng đó năm 2025 (đơn vị 1 có số liệu cả hai năm).
    await pg.selectOption('select[aria-label="Cộng nhóm cấp 1"]', 'month');
    await pg.selectOption('select[aria-label="Sắp theo chỉ tiêu"]', '');
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    const mRows = await pg.locator('tr.eng-row').allInnerTexts();
    const withCmp = mRows.filter((t) => /Tháng \d\d\/2026/.test(t) && (t.match(/\d{1,3}(\.\d{3})+/g) ?? []).length >= 3);
    say(mRows.length > 0 && mRows.every((t) => t.includes('/2026')) && withCmp.length > 0, `theo tháng so cùng kỳ năm trước: ${mRows.length} tháng, ${withCmp.length} tháng có số so sánh`);
    await pg.screenshot({ path: 'erp/240-sales-compare-month.png' });
    await pg.selectOption('select[aria-label="Cộng nhóm cấp 1"]', 'item');
    await pickOnly(['Doanh thu thuần']);
    await pg.selectOption('select[aria-label="Sắp theo chỉ tiêu"]', 'cmp_pct');
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);

    // Kỳ tự chọn: gợi ý cùng kỳ năm trước, sửa thành 01/07/2025 – 31/12/2025; cột + tiêu đề phụ ghi kỳ so sánh. Xong trả lại cùng kỳ năm trước.
    await pg.selectOption('select[aria-label="Kỳ so sánh"]', 'custom');
    const cmpFrom = pg.locator('label.tb-field:has-text("So sánh từ") input').first();
    const cmpTo = pg.locator('label.tb-field:has-text("đến") >> nth=-1').locator('input').first();
    say((await cmpFrom.inputValue()).endsWith('/2025'), `kỳ tự chọn gợi ý năm trước: ${await cmpFrom.inputValue()} – ${await cmpTo.inputValue()}`);
    await cmpFrom.fill('01/07/2025'); await cmpFrom.press('Tab');
    await cmpTo.fill('31/12/2025'); await cmpTo.press('Tab');
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    const head3 = await pg.locator('thead').innerText();
    const sub3 = await pg.locator('.report-head .muted').innerText();
    say(head3.includes('kỳ so sánh') && sub3.includes('01/07/2025') && sub3.includes('31/12/2025'), `so sánh kỳ tự chọn — ${sub3}`);
    await pg.screenshot({ path: 'erp/240-sales-compare-custom.png' });
    await pg.selectOption('select[aria-label="Kỳ so sánh"]', 'year');
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);

    // Chọn cột: ẩn Thuế GTGT, đưa Giá vốn lên trên Doanh thu thuần (cột so sánh đi theo doanh thu), giữ sau khi tải lại trang, Mặc định trả lại.
    const ths = async () => (await pg.locator('thead th').allInnerTexts()).map((t) => t.trim());
    await pg.getByRole('button', { name: 'Cột', exact: true }).click();
    await pg.getByLabel('Hiện cột Thuế GTGT').uncheck();
    await pg.getByLabel('Đưa Giá vốn lên').click();
    await pg.getByLabel('Đưa Giá vốn lên').click();
    await pg.screenshot({ path: 'erp/240-columns.png' });
    await pg.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();
    let h = await ths();
    say(!h.includes('Thuế GTGT') && h.indexOf('Giá vốn') < h.indexOf('Doanh thu thuần') && h.indexOf('Doanh thu thuần') + 1 === h.indexOf('Doanh thu thuần cùng kỳ năm trước'),
      `ẩn Thuế GTGT, Giá vốn trước Doanh thu thuần, cột so sánh theo sau: ${h.join(' | ')}`);
    await pg.waitForTimeout(500);
    // "Máy khác": phiên trình duyệt mới (không có bộ nhớ trên máy) vẫn thấy lựa chọn cột — lưu theo tài khoản ở máy chủ (196).
    const ctx2 = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
    const pg2 = await ctx2.newPage();
    pg2.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    pg2.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await pg2.goto(E);
    await pg2.fill('input[autocomplete=username]', 'admin'); await pg2.fill('input[type=password]', 'Admin@123'); await pg2.keyboard.press('Enter');
    await pg2.waitForTimeout(1500);
    await pg2.goto(E + '/#/sales/sales-analysis'); await pg2.waitForTimeout(1500);
    await pg2.getByRole('button', { name: 'Xem' }).click(); await pg2.waitForTimeout(1500);
    h = (await pg2.locator('thead th').allInnerTexts()).map((t) => t.trim());
    say(!h.includes('Thuế GTGT') && h.indexOf('Giá vốn') < h.indexOf('Doanh thu thuần'), `máy khác (phiên mới) vẫn giữ lựa chọn cột: ${h.join(' | ')}`);
    await pg2.getByRole('button', { name: 'Cột', exact: true }).click();
    say(await pg2.getByLabel('Hiện cột Doanh thu thuần').isEnabled(), 'còn nhiều chỉ tiêu: bỏ chọn được');
    await pg2.getByRole('button', { name: 'Mặc định' }).click();
    await pg2.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();
    h = (await pg2.locator('thead th').allInnerTexts()).map((t) => t.trim());
    say(h.includes('Thuế GTGT') && h.indexOf('Giá vốn') > h.indexOf('Doanh thu thuần'), 'Mặc định: trả cột theo khai báo');
    await pg2.waitForTimeout(500);

    // Lựa chọn cũ chỉ lưu trên máy (trước 196) được đẩy lên tài khoản một lần, khoá cũ bị bỏ; xong trả Mặc định.
    // (Đăng nhập lần hai làm phiên đầu hết hạn — làm tiếp trên phiên mới.)
    await pg2.evaluate(() => localStorage.setItem('erp.engine.cols.sales/sales-analysis', JSON.stringify({ hidden: ['vat'], order: [] })));
    await pg2.reload(); await pg2.waitForTimeout(1500);
    await pg2.getByRole('button', { name: 'Xem' }).click(); await pg2.waitForTimeout(1500);
    h = (await pg2.locator('thead th').allInnerTexts()).map((t) => t.trim());
    const legacy = await pg2.evaluate(() => localStorage.getItem('erp.engine.cols.sales/sales-analysis'));
    say(!h.includes('Thuế GTGT') && legacy === null, `chuyển lựa chọn cũ trên máy lên tài khoản: ${h.join(' | ')}`);
    await pg2.getByRole('button', { name: 'Cột', exact: true }).click();
    await pg2.getByRole('button', { name: 'Mặc định' }).click();
    await pg2.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();
    await pg2.waitForTimeout(500);
    // Mẫu điều kiện lọc lưu kèm lựa chọn cột: ẩn Thuế GTGT → lưu mẫu → Mặc định → áp mẫu từ menu Mẫu = ẩn lại; mở mẫu từ Trung tâm báo cáo (sessionStorage)
    // cũng áp cột; mẫu cũ không kèm cột giữ nguyên cột đang dùng. Cuối: Mặc định + xoá mẫu thử (đơn vị 1 không để lại gì).
    const th2 = async () => (await pg2.locator('thead th').allInnerTexts()).map((t) => t.trim());
    const colsDefault = async () => {
      await pg2.getByRole('button', { name: 'Cột', exact: true }).click();
      await pg2.getByRole('button', { name: 'Mặc định' }).click();
      await pg2.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();
    };
    const openSales = async (payload) => {
      await pg2.goto(E + '/#/gl/expense-analysis'); await pg2.waitForTimeout(1000);
      if (payload) await pg2.evaluate((v) => sessionStorage.setItem('erp.preset.sales/sales-analysis', v), JSON.stringify(payload));
      await pg2.goto(E + '/#/sales/sales-analysis'); await pg2.waitForTimeout(1500);
      await pg2.getByRole('button', { name: 'Xem' }).click(); await pg2.waitForTimeout(1500);
    };
    await pg2.getByRole('button', { name: 'Cột', exact: true }).click();
    await pg2.getByLabel('Hiện cột Thuế GTGT').uncheck();
    await pg2.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();
    pg2.once('dialog', (d) => d.accept('T240 mẫu cột'));
    await pg2.getByRole('button', { name: 'Mẫu' }).click();
    await pg2.getByRole('button', { name: '+ Lưu mẫu hiện tại' }).click(); await pg2.waitForTimeout(800);
    await colsDefault(); await pg2.waitForTimeout(300);
    say((await th2()).includes('Thuế GTGT'), 'Mặc định sau khi lưu mẫu: hiện lại Thuế GTGT');
    await pg2.getByRole('button', { name: 'Mẫu' }).click(); await pg2.waitForTimeout(500);
    const item = pg2.locator('.saved-item', { hasText: 'T240 mẫu cột' });
    say(await item.getByText('kèm cột').isVisible(), 'mẫu ghi "kèm cột"');
    await pg2.screenshot({ path: 'erp/240-preset-cols.png' });
    await item.getByRole('button', { name: 'T240 mẫu cột' }).click();
    await pg2.getByRole('button', { name: 'Xem' }).click(); await pg2.waitForTimeout(1500);
    say(!(await th2()).includes('Thuế GTGT'), 'áp mẫu từ menu: dùng bộ cột của mẫu (ẩn Thuế GTGT)');
    await colsDefault(); await pg2.waitForTimeout(300);
    await openSales({ group1: 'item', _cols: { hidden: ['vat', 'zz'], order: ['cost'] } });
    let hp = await th2();
    say(!hp.includes('Thuế GTGT') && hp.indexOf('Giá vốn') < hp.indexOf('Doanh thu thuần') && hp[0] === 'Mặt hàng',
      `mở mẫu từ Trung tâm báo cáo: áp cả điều kiện lẫn cột — ${hp.join(' | ')}`);
    await openSales(null);
    hp = await th2();
    say(!hp.includes('Thuế GTGT'), 'cột của mẫu đã lưu theo tài khoản (mở lại không mẫu vẫn giữ)');
    await openSales({ group1: 'partner' });
    hp = await th2();
    say(!hp.includes('Thuế GTGT') && hp[0] !== 'Mặt hàng', `mẫu cũ không kèm cột: giữ cột đang dùng — ${hp.join(' | ')}`);
    await colsDefault(); await pg2.waitForTimeout(300);
    await pg2.getByRole('button', { name: 'Mẫu' }).click(); await pg2.waitForTimeout(500);
    await pg2.locator('.saved-item', { hasText: 'T240 mẫu cột' }).getByTitle('Xoá mẫu').click(); await pg2.waitForTimeout(800);
    say(await pg2.locator('.saved-item', { hasText: 'T240 mẫu cột' }).count() === 0, 'xoá mẫu thử');
    await pg2.keyboard.press('Escape');

    await pg2.goto(E + '/#/assets/asset-analysis'); await pg2.waitForTimeout(1500);
    await pg2.getByRole('button', { name: 'Xem' }).click(); await pg2.waitForTimeout(1500);
    say(await pg2.locator('tr.eng-total').count() === 1 && (await pg2.locator('thead').innerText()).includes('Giá trị còn lại'), 'TSCĐ phân tích: cột giá trị còn lại + tổng cộng');
    await pg2.screenshot({ path: 'erp/240-assets.png' });

    await pg2.goto(E + '/#/gl/expense-analysis'); await pg2.waitForTimeout(1500);
    say(!(await pg2.getByText('Gồm chứng từ chưa ghi sổ').isVisible().catch(() => false)), 'chi phí (sổ cái): không có tuỳ chọn nháp');
    await pg2.getByRole('button', { name: 'Xem' }).click(); await pg2.waitForTimeout(1500);
    say(await pg2.locator('tr.eng-row').count() > 0, 'chi phí phân tích theo tài khoản cấp 1');
    await pg2.screenshot({ path: 'erp/240-expense.png' });

    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();

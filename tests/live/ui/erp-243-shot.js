// Xuất nền báo cáo phân tích (197) trên đơn vị thử T240 (chạy sau `t240.py run`, trước clean): việc đưa vào hàng chờ → trình theo dõi ở khung ứng dụng
// tự tải tệp về + thông báo khi xong; việc lỗi → thông báo lỗi; hộp Tệp xuất: trạng thái, Tải về, Xoá. Màn hình chỉ xuất nền khi kết quả bị cắt
// 20.000 dòng (đơn vị thử không đủ dòng) — kịch bản gửi yêu cầu xuất nền như web (POST .../xlsx background + đánh dấu việc của thẻ) rồi kiểm phần còn lại.
// Chạy: node erp-243-shot.js <id đơn vị T240>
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

    // Như queueExport của web: POST background + ghi việc của thẻ + báo trình theo dõi.
    const queue = (body) => pg.evaluate(async ({ body, cid }) => {
      const s = JSON.parse(localStorage.getItem('erp.session'));
      const r = await fetch('/api/report-engine/sales/sales-analysis/xlsx', {
        method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: 'Bearer ' + s.token, 'X-Company-Id': String(cid) },
        body: JSON.stringify({ ...body, background: true }),
      });
      const j = await r.json();
      const l = JSON.parse(sessionStorage.getItem('erp.exports.pending') ?? '[]');
      sessionStorage.setItem('erp.exports.pending', JSON.stringify([...l, { id: j.id, company: cid }]));
      window.dispatchEvent(new CustomEvent('erp:export-queued'));
      return j.id;
    }, { body, cid });
    const q = { from: '2026-01-01', to: '2026-12-31', group1: 'item', detail: true };

    const [dl] = await Promise.all([
      pg.waitForEvent('download', { timeout: 20000 }),
      queue({ query: q, columns: [], title: 'DOANH SO NEN', file_name: 'T243 doanh so nen' }),
    ]);
    say(dl.suggestedFilename() === 'T243 doanh so nen.xlsx', 'xuất nền xong → tự tải tệp ' + dl.suggestedFilename());
    await pg.waitForTimeout(300);
    say(await pg.getByText('Đã xuất xong Doanh số bán hàng phân tích').isVisible(), 'thông báo đã xuất xong');
    await pg.screenshot({ path: 'erp/243-done-toast.png' });
    say(await pg.evaluate(() => sessionStorage.getItem('erp.exports.pending')) === null, 'không còn việc chờ của thẻ');

    await queue({ query: q, columns: ['label', 'zz'] });
    await pg.waitForTimeout(4500);
    say(await pg.getByText(/Xuất nền Doanh số bán hàng phân tích lỗi: Báo cáo không có cột "zz"/).isVisible(), 'việc lỗi → thông báo lỗi');

    await pg.getByTestId('report-more').click(); await pg.getByRole('menuitem', { name: 'Tệp xuất' }).click(); await pg.waitForTimeout(800);
    const tb = pg.getByRole('table', { name: 'Tệp xuất nền' });
    const rows = await tb.locator('tbody tr').allInnerTexts();
    say(rows.length === 2 && rows.some((r) => r.includes('Xong') && r.includes('T243 doanh so nen.xlsx')) && rows.some((r) => r.includes('Lỗi')),
      `hộp Tệp xuất: ${rows.map((r) => r.replace(/\s+/g, ' ')).join(' / ')}`);
    say((await pg.locator('.dlg').innerText()).includes('Tệp được giữ 24 giờ'), 'ghi số giờ giữ tệp');
    await pg.screenshot({ path: 'erp/243-files.png' });
    const done = tb.locator('tbody tr', { hasText: 'Xong' });
    const [dl2] = await Promise.all([pg.waitForEvent('download', { timeout: 10000 }), done.getByRole('button', { name: 'Tải về' }).click()]);
    say(dl2.suggestedFilename() === 'T243 doanh so nen.xlsx', 'Tải về lại từ hộp Tệp xuất');
    for (let i = 0; i < 2; i++) { await tb.locator('tbody tr').first().getByRole('button', { name: 'Xoá' }).click(); await pg.waitForTimeout(600); }
    say(await pg.getByText('Chưa có tệp xuất nền nào').isVisible(), 'xoá hết → danh sách trống');
    await pg.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();

    // Nút CSV (198): luôn xuất nền; liệt kê từng dòng → tệp .csv (UTF-8 BOM, dấu phẩy) tự tải về; qua hộp kiểm tra trước khi xuất như Excel.
    await pg.selectOption('select[aria-label="Cộng nhóm cấp 1"]', '');
    await pg.getByRole('button', { name: 'Xem' }).click(); await pg.waitForTimeout(1500);
    await pg.getByRole('button', { name: 'CSV', exact: true }).click();
    await pg.getByRole('menuitem', { name: /CSV chuẩn/ }).click(); await pg.waitForTimeout(800);
    const vx = pg.locator('.dlg').getByRole('button', { name: 'Vẫn xuất' });
    const [dl3] = await Promise.all([pg.waitForEvent('download', { timeout: 20000 }),
      (await vx.count()) ? vx.click() : Promise.resolve()]);
    const buf = require('fs').readFileSync(await dl3.path());
    const head = buf.toString('utf8').replace(/^\uFEFF/, '').split('\r\n')[0];
    say(dl3.suggestedFilename().endsWith('.csv') && buf[0] === 0xef && buf[1] === 0xbb && head.startsWith('Ngày,Số chứng từ') && head.includes('Doanh thu thuần'),
      `CSV xuất nền tự tải về: ${dl3.suggestedFilename()} — ${head}`);
    // Kiểu Excel tiếng Việt: dấu ; + số dấu phẩy thập phân + ngày dd/mm/yyyy (đã chọn không hỏi lại? hộp kiểm tra có thể hiện lại → Vẫn xuất).
    await pg.getByRole('button', { name: 'CSV', exact: true }).click();
    await pg.screenshot({ path: 'erp/243-csv-menu.png' });
    await pg.getByRole('menuitem', { name: /Excel tiếng Việt/ }).click(); await pg.waitForTimeout(800);
    const [dl5] = await Promise.all([pg.waitForEvent('download', { timeout: 20000 }), (await vx.count()) ? vx.click() : Promise.resolve()]);
    const vnTxt = require('fs').readFileSync(await dl5.path()).toString('utf8').replace(/^\uFEFF/, '').split('\r\n');
    say(vnTxt[0].startsWith('Ngày;Số chứng từ') && /^\d\d\/\d\d\/2026;/.test(vnTxt[1]), `CSV Excel tiếng Việt: ${vnTxt[0].slice(0, 40)}… / ${vnTxt[1].slice(0, 30)}…`);
    say(await pg.evaluate(() => localStorage.getItem('erp.engine.csvStyle')) === 'excel-vn', 'nhớ kiểu CSV đã chọn');
    await pg.screenshot({ path: 'erp/243-csv.png' });
    await pg.getByTestId('report-more').click(); await pg.getByRole('menuitem', { name: 'Tệp xuất' }).click(); await pg.waitForTimeout(800);
    const csvRow = tb.locator('tbody tr', { hasText: '.csv' });
    say(await csvRow.count() === 2 && (await csvRow.first().innerText()).includes('Xong'), 'hộp Tệp xuất có 2 tệp .csv');
    for (let i = 0; i < 2; i++) { await csvRow.first().getByRole('button', { name: 'Xoá' }).click(); await pg.waitForTimeout(600); }
    await pg.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();

    // PDF xuất nền (199): ít dòng → một tệp .pdf tự tải về (nhiều phần → zip, kiểm ở tests/load/engine_pdf.py).
    const [dl4] = await Promise.all([
      pg.waitForEvent('download', { timeout: 20000 }),
      queue({ query: q, columns: [], format: 'pdf', title: 'DOANH SO PDF', file_name: 'T243 pdf' }),
    ]);
    const pb = require('fs').readFileSync(await dl4.path());
    say(dl4.suggestedFilename() === 'T243 pdf.pdf' && pb.subarray(0, 5).toString() === '%PDF-', 'PDF xuất nền tự tải về ' + dl4.suggestedFilename());
    await pg.getByTestId('report-more').click(); await pg.getByRole('menuitem', { name: 'Tệp xuất' }).click(); await pg.waitForTimeout(800);
    await tb.locator('tbody tr', { hasText: 'T243 pdf.pdf' }).getByRole('button', { name: 'Xoá' }).click(); await pg.waitForTimeout(600);
    await pg.locator('.dlg-foot').getByRole('button', { name: 'Đóng' }).click();

    say(errs.filter((e) => !e.includes('/auth/') && !e.includes('/api/todo')).length === 0, 'không lỗi trang / API: ' + errs.join(' | '));
  } finally {
    await browser.close();
  }
  console.log(ok ? 'ALL OK' : 'CÓ LỖI');
  process.exit(ok ? 0 : 1);
})();

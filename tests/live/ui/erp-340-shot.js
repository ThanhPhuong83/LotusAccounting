// Chất lượng trong sản xuất (272): công đoạn phải kiểm, báo cáo có lý do hỏng, báo cáo làm lại, phiếu kiểm trước khi giao, phiếu không phù hợp, tỷ lệ hỏng, chi phí làm lại, lý do hỏng.
// Chạy trong lúc `python tests/live/t330.py run ui` còn đợi Enter (đơn vị T330, hoá đơn bàn đang nháp chờ kiểm). Tham số: <company_id> <thư mục ảnh>.
const { chromium } = require('playwright');
const E = process.env.WEB || 'http://localhost:5180';
(async () => {
  const cid = Number(process.argv[2]); const dir = process.argv[3];
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = []; let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  try {
    const p = await (await browser.newContext({ viewport: { width: 1600, height: 950 } })).newPage();
    const shot = (n) => dir && p.screenshot({ path: `${dir}/340-${n}.png` });
    const dlg = () => p.locator('.dlg').last();
    const id = (t) => p.locator(`[data-testid="${t}"]`);
    const body = async () => flat(await p.locator('body').innerText());
    const text = async (t) => flat(await id(t).innerText());
    const go = async (r) => { await p.goto(E + '/#/' + r); await p.reload(); await p.waitForTimeout(2500); };
    const money = async (i, v) => { await i.click(); await i.fill(String(v)); await i.press('Tab'); };
    const combo = async (scope, n, code) => { const i = scope.locator('.combo input').nth(n); await i.click(); await i.fill(code); await p.waitForTimeout(350); await i.press('Enter'); await p.waitForTimeout(350); };
    p.on('pageerror', (e) => errs.push(e.message));
    p.on('response', (r) => { if (r.status() >= 500) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((c) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = c; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);

    // Quy trình: cột Phải kiểm
    await go('costing/operations'); await id('op-tabs').getByRole('button', { name: 'Quy trình công nghệ' }).click(); await p.waitForTimeout(900);
    await p.getByText('GHE', { exact: true }).first().dblclick(); await p.waitForTimeout(1200);
    const qc20 = await id('rt-qc-20').locator('select').inputValue().catch(() => ''); say(qc20 !== '' && /Công đoạn cuối/.test(await text('rt-qc-30')), 'quy trình: công đoạn Ráp phải kiểm, công đoạn cuối không đặt được'); await shot('quy-trinh');
    await dlg().getByRole('button', { name: 'Huỷ' }).click(); await p.waitForTimeout(300);

    // Báo cáo công đoạn có phần cần làm lại, lý do
    await id('op-tabs').getByRole('button', { name: 'Công việc theo trung tâm' }).click(); await p.waitForTimeout(1200);
    say(/phải kiểm/.test(await body()) && /Chờ làm lại/.test(await body()), 'danh sách công đoạn có cột Chờ làm lại, Chờ kiểm'); await shot('cong-viec');
    await p.locator('.dg tbody tr', { hasText: 'Hoàn thiện' }).first().click(); await id('op-report').click(); await p.waitForTimeout(900);
    const inputs = dlg().locator('.form-grid input');
    await money(id('op-rp-rework').locator('input'), 2); await p.waitForTimeout(300);
    say(await id('df-table').count() === 1, 'nhập số cần làm lại: hiện bảng lý do'); await id('df-add').click(); await p.waitForTimeout(300);
    await combo(id('df-table'), 0, 'LECH'); await shot('bao-cao-ly-do');
    await dlg().getByRole('button', { name: 'Huỷ' }).click(); await p.waitForTimeout(300);

    // Kiểm trước khi giao
    await go('inventory/quality-checks'); say(/Trước khi giao/.test(await body()) && /BAN/.test(await body()), 'phiếu chờ kiểm trước khi giao của bàn'); await shot('cho-kiem');
    await p.locator('.dg tbody tr', { hasText: 'BAN' }).first().dblclick(); await p.waitForTimeout(1200);
    const res = dlg().locator('[data-testid="qc-results"] tbody tr');
    await money(res.nth(0).locator('input').first(), 100); await res.nth(1).locator('select').selectOption('1');
    await money(id('qk-decide-form').locator('input').first(), 2); await p.waitForTimeout(300); say(/8/.test(await text('qk-accepted')), 'nhập 2 không đạt: tự tính đạt 8');
    await id('qk-decide').click(); await p.waitForTimeout(900); say(/lý do/i.test(await text('qk-err').catch(() => '')), 'không đạt phải có lý do');
    await id('qk-reason').fill('Xước mặt bàn'); await id('qk-decide').click(); await p.waitForTimeout(1500); say(/không đạt 2/.test(await text('qk-result')), 'kết luận đạt 8, không đạt 2'); await shot('ket-luan');
    say(await id('qk-recheck').count() === 1 && await id('qk-ncr').count() === 1, 'có nút kiểm lại phần không đạt và lập phiếu không phù hợp');
    await id('qk-undecide').click(); await p.waitForTimeout(500); await dlg().locator('.btn-danger, .btn-primary').last().click(); await p.waitForTimeout(1200); say(await id('qk-decide').count() === 1, 'huỷ kết luận: phiếu về chờ kiểm');
    await p.keyboard.press('Escape'); await p.waitForTimeout(400);

    // Phiếu không phù hợp
    await go('inventory/ncr'); say(/KPH\d{4}-003/.test(await body()), 'danh sách phiếu không phù hợp đang mở'); await p.getByText(/KPH\d{4}-003/).first().click(); await p.waitForTimeout(900);
    say(/Ghế lung lay/.test(await text('nc-detail')) && /Chưa ghi/.test(await text('nc-detail')), 'chi tiết: chưa có nguyên nhân'); await shot('ncr');
    await id('nc-add-action').click(); await p.waitForTimeout(500); await id('na-save').click(); await p.waitForTimeout(500); say(/hạn|nội dung|người làm/i.test(await text('na-err')), 'việc thiếu thông tin thì báo');
    await id('na-who').fill('Tổ ráp'); await id('na-desc').fill('Siết lại mộng ghế'); const dd = dlg().locator('.date-input input').first(); await dd.click(); await dd.fill(new Date(Date.now() + 3 * 864e5).toLocaleDateString('vi-VN', { day: '2-digit', month: '2-digit', year: 'numeric' })); await dd.press('Tab');
    await id('na-save').click(); await p.waitForTimeout(1200); say(/Siết lại mộng ghế/.test(await text('nc-actions')) && /nguyên nhân/.test(await text('nc-problem')), 'thêm việc khắc phục, nêu lý do chưa đóng được'); await shot('ncr-viec');
    await id('nc-edit').click(); await p.waitForTimeout(700); await id('nc-cause').fill('Mộng khoan sai cữ'); await id('nc-save').click(); await p.waitForTimeout(1200); say(/Mộng khoan sai cữ/.test(await text('nc-detail')) && /Còn việc chưa xong/.test(await text('nc-problem')), 'ghi nguyên nhân: còn chờ việc xong');

    // Tỷ lệ hỏng, chi phí làm lại, lý do
    await go('costing/defects'); say(/Cắt/.test(await body()) && /Ráp/.test(await body()) && /hỏng 9/.test(await text('dr-total')), 'tỷ lệ hỏng theo công đoạn, tổng hỏng 9'); await shot('ty-le');
    await id('dr-by').selectOption('reason'); await p.waitForTimeout(1200); say(/Nứt gỗ/.test(await body()) && /Chưa ghi lý do/.test(await body()), 'gộp theo lý do'); await shot('ty-le-ly-do');
    await id('dr-tabs').getByRole('button', { name: 'Chi phí làm lại' }).click(); await p.waitForTimeout(1200); say(/Lệnh làm lại của/.test(await body()) && /Ngay trong lệnh/.test(await body()) && /230[.,]000/.test(await body()), 'chi phí làm lại hai lệnh'); await shot('lam-lai');
    await id('dr-tabs').getByRole('button', { name: 'Lý do hỏng' }).click(); await p.waitForTimeout(900); await id('dr-new').click(); await p.waitForTimeout(400); await id('dd-code').fill('NUT'); await id('dd-name').fill('Trùng'); await id('dd-save').click(); await p.waitForTimeout(700);
    say(/đã có/.test(await text('dd-err')), 'mã lý do trùng thì báo'); await id('dd-code').fill('XUOC'); await id('dd-name').fill('Xước bề mặt'); await id('dd-repairable').check(); await id('dd-save').click(); await p.waitForTimeout(1000); say(/Xước bề mặt/.test(await body()), 'thêm lý do sửa được'); await shot('ly-do');

    // Lệnh sản xuất: báo cáo công đoạn, lệnh làm lại
    await go('costing/production-orders'); await p.getByRole('button', { name: 'Tất cả', exact: true }).first().click(); await p.waitForTimeout(900);
    say(/Làm lại của/.test(await body()), 'danh sách lệnh có cột Làm lại của'); await p.waitForTimeout(1200); await p.locator('.dg tbody tr', { hasText: /^\s*LSX\d{4}-001/ }).first().click(); await p.waitForTimeout(1200);
    await id('po-tab-opreports').click(); await p.waitForTimeout(600); say(/Kết luận kiểm/.test(await body()) && /Lệch mộng/.test(await body()), 'báo cáo công đoạn có dòng kết luận kiểm, lý do'); await shot('lenh-bao-cao');
    await id('po-redo').click(); await p.waitForTimeout(1200); say(await id('rs-fields').count() === 1 && /Ráp/.test(await text('rs-fields')), 'hộp lệnh làm lại liệt kê công đoạn của lệnh gốc'); await shot('lenh-lam-lai'); await dlg().getByRole('button', { name: 'Huỷ' }).click();

    // Khiếu nại, kế hoạch kiểm
    await go('crm/cases'); await p.getByText('Ghế lung lay').first().dblclick(); await p.waitForTimeout(1000); say(await id('case-ncr').count() === 1, 'phiếu khiếu nại có nút lập phiếu không phù hợp'); await p.keyboard.press('Escape');
    await go('inventory/quality'); await id('qc-tabs').getByRole('button', { name: 'Kế hoạch kiểm' }).click(); await p.waitForTimeout(900); say(/Tại công đoạn/.test(await body()) && /Trước khi giao/.test(await body()), 'kế hoạch kiểm có cột Dùng khi'); await shot('ke-hoach');
    await p.setViewportSize({ width: 1100, height: 800 }); await go('inventory/ncr'); await shot('hep'); say(await p.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 2), 'màn hẹp không tràn ngang');
    say(errs.length === 0, 'không lỗi trang: ' + errs.join(' | '));
  } catch (e) { say(false, String(e).slice(0, 600)); } finally { await browser.close(); }
  process.exit(ok ? 0 : 1);
})();

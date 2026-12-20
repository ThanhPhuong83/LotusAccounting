// Kiểm tra danh mục khoá sổ (sau `python tests/live/t210.py run`, trước clean): kỳ chưa có danh mục, danh mục tháng 03/2026 (tiến độ, việc tự hoàn thành,
// lọc, tiến độ theo nhóm / người, nhật ký, tệp đính kèm), mẫu việc (hộp sửa: hạn, gắn kèm, phụ thuộc), tuỳ chọn, sinh danh mục tháng 04/2026 từ giao diện,
// khoá sổ tháng 04 bị chặn → quản trị thấy ô lý do khoá vượt.
// Tham số: <company_id> [tiền tố tên ảnh].
const { chromium } = require('playwright');
(async () => {
  const cid = Number(process.argv[2]);
  const name = process.argv[3] || 'erp-210';
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const ctx = await browser.newContext({ viewport: { width: 1600, height: 1000 } });
  const p = await ctx.newPage();
  p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
  // 409 khi khoá sổ tháng 04 là chủ đích (danh mục chặn).
  p.on('response', (r) => { if (r.status() >= 400 && !(r.status() === 409 && r.url().includes('/periods/2026/4'))) errs.push(r.status() + ' ' + r.url()); });
  const E = 'http://localhost:5180';
  const flat = (s) => s.replace(/\s+/g, ' ');
  await p.goto(E);
  if (await p.locator('input[autocomplete=username]').count()) {
    await p.fill('input[autocomplete=username]', 'admin'); await p.fill('input[type=password]', 'Admin@123'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
  }
  await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
  await p.reload(); await p.waitForTimeout(1200);
  const rows = p.locator('.split-top .dg-table tbody tr');
  const closeDlg = async (d) => { await d.locator('.dlg-foot button', { hasText: /^(Đóng|Huỷ)$/ }).first().click(); await p.waitForTimeout(400); };
  const pickMonth = async (loc, v) => { const [y, m] = v.split('-'); await loc.locator('select').nth(1).selectOption(String(+y)); await loc.locator('select').nth(0).selectOption(String(+m)); };
  const month = async (v) => { await pickMonth(p.locator('[data-testid="cl-month"]'), v); await p.waitForTimeout(2500); };

  // 1) Kỳ mặc định (tháng trước) chưa có danh mục.
  await p.goto(E + '/#/gl/close-checklist'); await p.waitForTimeout(2500);
  let sum = flat(await p.locator('[data-testid="cl-summary"]').innerText());
  say(sum.includes('chưa có danh mục') && sum.includes('mẫu việc áp dụng'), `tháng trước chưa có danh mục (${sum})`);
  say(await p.locator('[data-testid="cl-generate"]').count() === 1, 'nút sinh danh mục');

  // 2) Danh mục tháng 03/2026.
  await month('2026-03');
  sum = flat(await p.locator('[data-testid="cl-summary"]').innerText());
  say(sum.includes('19/19') && sum.includes('Sẵn sàng khoá sổ'), `tiến độ 03/2026 (${sum})`);
  let txt = (await rows.allInnerTexts()).map(flat);
  say(txt.length === 19, `19 việc (${txt.length})`);
  say(txt.some((t) => t.includes('Trích khấu hao TSCĐ') && t.includes('tự động') && t.includes('Hệ thống')), 'việc tự hoàn thành: Hệ thống');
  say(txt.some((t) => t.includes('Đối chiếu tiền gửi') && t.includes('Không áp dụng') && t.includes('không có tài khoản ngân hàng')), 'việc không áp dụng + lý do');
  const groups = flat(await p.locator('[data-testid="cl-groups"]').innerText());
  const people = flat(await p.locator('[data-testid="cl-people"]').innerText());
  say(groups.includes('Kho') && groups.includes('Tiền') && people.includes('Nguoi dung KT210') && people.includes('(Chưa phân công)'), 'tiến độ theo nhóm / người');
  await p.screenshot({ path: `erp/${name}-period.png` });
  await rows.filter({ hasText: 'Đối chiếu sổ quỹ' }).first().click(); await p.waitForTimeout(300);
  say(flat(await p.locator('[data-testid="cl-files"]').innerText()).includes('(1)'), 'việc quỹ có 1 tệp');
  await p.locator('[data-testid="cl-events"]').click(); await p.waitForTimeout(1000);
  let d = p.locator('.dlg').last();
  txt = (await d.locator('[data-testid="cl-events-table"] tbody tr').allInnerTexts()).map(flat);
  say(txt.length === 6 && txt.some((t) => t.includes('Thiếu biên bản')), `nhật ký việc quỹ (${txt.join(' | ')})`);
  await p.screenshot({ path: `erp/${name}-events.png` });
  await closeDlg(d);
  await p.locator('[data-testid="cl-files"]').click(); await p.waitForTimeout(1200);
  d = p.locator('.dlg').last();
  say(flat(await d.innerText()).includes('bien-ban-kiem-ke-quy.pdf'), 'tệp đính kèm của việc');
  await p.screenshot({ path: `erp/${name}-files.png` });
  await p.locator('.dlg').last().locator('.dlg-foot button', { hasText: 'Đóng' }).click(); await p.waitForTimeout(400);
  await p.locator('[data-testid="cl-filter"] button', { hasText: 'Việc của tôi' }).click(); await p.waitForTimeout(400);
  say(await rows.filter({ hasText: 'Đối chiếu' }).count() === 0, 'việc của tôi (quản trị không phụ trách việc nào)');
  await p.locator('[data-testid="cl-filter"] button', { hasText: 'Tất cả' }).click(); await p.waitForTimeout(400);
  await rows.filter({ hasText: 'Kết chuyển lãi lỗ' }).first().dblclick(); await p.waitForTimeout(1200);
  d = p.locator('.dlg').last();
  say(await d.locator('[data-testid="cl-deps"] input:checked').count() >= 5, 'sửa việc kỳ: phụ thuộc đã chọn');
  await p.screenshot({ path: `erp/${name}-task.png` });
  await closeDlg(d);

  // 3) Mẫu việc.
  await p.locator('[data-testid="cl-tabs"] button', { hasText: 'Mẫu việc' }).click(); await p.waitForTimeout(1500);
  const trows = p.locator('.dg-table tbody tr');
  txt = (await trows.allInnerTexts()).map(flat);
  say(txt.length === 19 && txt.some((t) => t.includes('Ngày 20 tháng sau')) && txt.some((t) => t.includes('Cuối năm')), `mẫu việc (${txt.length})`);
  await p.screenshot({ path: `erp/${name}-templates.png` });
  await trows.filter({ hasText: 'Lập và nộp tờ khai thuế GTGT' }).first().dblclick(); await p.waitForTimeout(1200);
  d = p.locator('.dlg').last();
  say(await d.locator('[data-testid="tpl-mode"]').inputValue() === 'calendar', 'mẫu tờ khai: hạn theo ngày cố định');
  await p.screenshot({ path: `erp/${name}-template.png` });
  await closeDlg(d);
  await p.locator('[data-testid="cl-settings"]').click(); await p.waitForTimeout(1000);
  d = p.locator('.dlg').last();
  say(await d.locator('[data-testid="cl-workdays"] input:checked').count() === 5, 'tuỳ chọn: 5 ngày làm việc');
  await p.screenshot({ path: `erp/${name}-settings.png` });
  await closeDlg(d);

  // 4) Sinh danh mục tháng 04/2026 từ giao diện.
  await p.locator('[data-testid="cl-tabs"] button', { hasText: 'Danh mục của kỳ' }).click(); await p.waitForTimeout(1500);
  await month('2026-04');
  await p.locator('[data-testid="cl-generate"]').click(); await p.waitForTimeout(3000);
  sum = flat(await p.locator('[data-testid="cl-summary"]').innerText());
  say(/\/18 việc xong/.test(sum), `sinh danh mục tháng 04: 18 việc (${sum})`);
  await p.screenshot({ path: `erp/${name}-april.png` });

  // 5) Khoá sổ tháng 04: bị chặn, quản trị thấy ô lý do khoá vượt.
  await p.goto(E + '/#/gl/periods'); await p.waitForTimeout(2000);
  await p.locator('select.tb-select').selectOption('2026'); await p.waitForTimeout(1200);
  await p.locator('.period').nth(3).locator('button', { hasText: 'Khoá sổ' }).click(); await p.waitForTimeout(4000);
  d = p.locator('.dlg').last();
  const ack = d.locator('.cc-ack input');
  if (await ack.count()) await ack.check();
  await d.locator('[data-testid="cc-lock"]').click(); await p.waitForTimeout(2500);
  const bl = flat(await d.locator('[data-testid="cc-blocked"]').innerText().catch(() => ''));
  say(bl.includes('Danh mục khoá sổ tháng 04/2026') && await d.locator('[data-testid="cc-reason"]').count() === 1, `khoá bị chặn + ô lý do (${bl.slice(0, 160)})`);
  say(await d.locator('[data-testid="cc-lock"]').isDisabled(), 'chưa ghi lý do: nút khoá vượt tắt');
  await p.screenshot({ path: `erp/${name}-lock-blocked.png` });
  await closeDlg(d);

  const bad = errs.filter((e) => !e.includes('favicon'));
  say(bad.length === 0, `không lỗi trang / API (${bad.join(' ; ')})`);
  console.log(ok ? 'UI OK' : 'UI FAIL');
  await browser.close();
  process.exit(ok ? 0 : 1);
})();

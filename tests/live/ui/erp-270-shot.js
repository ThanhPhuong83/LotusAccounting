// CRM — hồ sơ khách hàng 360° (229) trên trình duyệt; chạy sau `python -I tests/live/t270.py run`, trước clean: node erp-270-shot.js <id đơn vị T270>.
// Giám đốc: từ màn Phân hạng bấm tên khách → hồ sơ 360°, lọc chứng từ, mở phiếu yêu cầu từ dòng thời gian, lập phiếu mới (khách điền sẵn);
// nhân viên t270s1: chọn khách, không thấy chứng từ (báo không hiện). Dữ liệu thuộc đơn vị T270 — `t270.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T270') { console.log('Cần id đơn vị T270 (chạy t270.py run trước).'); process.exit(1); }
  const browser = await chromium.launch(process.env.CHANNEL ? { channel: process.env.CHANNEL } : {});
  const errs = [];
  let ok = true;
  const say = (cond, msg) => { console.log((cond ? 'OK  ' : 'BAD ') + msg); if (!cond) ok = false; };
  const flat = (s) => s.replace(/\s+/g, ' ');
  const enter = async (user) => {
    const ctx = await browser.newContext({ viewport: { width: 1450, height: 950 } });
    const p = await ctx.newPage();
    p.on('dialog', (d) => d.accept(d.type() === 'prompt' ? 'Da thay linh kien' : undefined));
    p.on('pageerror', (e) => errs.push('pageerror: ' + e.message));
    p.on('response', (r) => { if (r.status() >= 400) errs.push(r.status() + ' ' + r.url()); });
    await p.goto(E);
    await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', user === 'admin' ? 'Admin@123' : 'T270@pass1'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    return p;
  };
  const pick = async (p, testid, text) => {
    const inp = p.locator(`[data-testid=${testid}] input`).first();
    await inp.click(); await inp.fill(text); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  };
  try {
    // 1. Giám đốc.
    const b = await enter('t270boss');
    await b.goto(E + '/#/crm/segments'); await b.reload(); await b.waitForTimeout(1800);
    await b.locator('[data-testid=seg-360-KH01]').click(); await b.waitForTimeout(1800);
    say(flat(await b.locator('[data-testid=c360-head]').innerText()).includes('Khach mot'), 'từ Phân hạng mở hồ sơ 360° của KH01');
    const kpi = flat(await b.locator('[data-testid=c360-kpi]').innerText());
    say(kpi.includes('2.000.000') && kpi.includes('1.700.000'), 'KPI doanh số 12 tháng / đang nợ');
    await b.locator('[data-testid=c360-k-voucher]').click(); await b.waitForTimeout(400);
    say(await b.locator('[data-testid=c360-timeline] .act-item').count() === 3, 'lọc chứng từ: 3 dòng');
    await b.locator('[data-testid=c360-k-case]').click(); await b.waitForTimeout(400);
    await b.locator('[data-testid=c360-timeline] .act-item', { hasText: 'Khieu nai giao cham' }).click(); await b.waitForTimeout(1200);
    say(await b.locator('[data-testid=case-subject]').inputValue() === 'Khieu nai giao cham', 'mở phiếu yêu cầu từ dòng thời gian');
    await b.getByRole('button', { name: 'Đóng', exact: true }).last().click(); await b.waitForTimeout(500);
    await b.locator('[data-testid=c360-new-case]').click(); await b.waitForTimeout(800);
    await b.fill('[data-testid=case-subject]', 'Yeu cau tu ho so 360');
    await b.locator('[data-testid=case-save]').click(); await b.waitForTimeout(1200);
    say(sql(`select p.code from crm_cases c join partners p on p.id = c.partner_id where c.company_id = ${cid} and c.subject = 'Yeu cau tu ho so 360'`) === 'KH01', 'phiếu mới: khách điền sẵn');
    await b.getByRole('button', { name: 'Đóng', exact: true }).last().click(); await b.waitForTimeout(1000);
    await b.locator('[data-testid=c360-k-case]').click(); await b.waitForTimeout(400);
    say(await b.locator('[data-testid=c360-timeline] .act-item').count() === 3, 'dòng thời gian tải lại sau khi lập phiếu');
    await b.locator('[data-testid=c360-filter] button').first().click(); await b.waitForTimeout(300);
    await b.screenshot({ path: 'erp/erp-270-360.png', fullPage: true });

    // 2. Nhân viên.
    const s = await enter('t270s1');
    await s.goto(E + '/#/crm/customer360'); await s.reload(); await s.waitForTimeout(1500);
    await pick(s, 'c360-partner', 'Khach mot'); await s.waitForTimeout(1200);
    say(await s.locator('[data-testid=c360-hidden]').count() === 1 && await s.locator('[data-testid=c360-k-voucher]').count() === 0, 'nhân viên: không thấy chứng từ, có ghi chú');
    say(await s.locator('[data-testid=c360-timeline] .act-item', { hasText: 'Goi lon cua giam doc' }).count() === 0, 'nhân viên: không thấy cơ hội của giám đốc');
  } finally {
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();

// CRM — chiến dịch email / SMS và đồng ý nhận quảng cáo (232) trên trình duyệt; chạy sau `python -I tests/live/t273.py run`, trước clean: node erp-273-shot.js <id đơn vị T273>.
// Trưởng phòng: bảng chiến dịch, lập chiến dịch mới + danh sách người nhận (cột đồng ý); ghi đồng ý cho b@t273.vn (cách thức Đ11.2 + căn cứ), xem lịch sử;
// quản trị: thẻ Cấu hình quảng cáo đổi nhãn [AD]; nhân viên t273s1: không lập chiến dịch. Dữ liệu thuộc đơn vị T273 — `t273.py clean` xoá.
const { chromium } = require('playwright');
const { execFileSync } = require('child_process');
const E = 'http://localhost:5180';
const PSQL = 'C:/Program Files/PostgreSQL/17/bin/psql.exe';
const sql = (q) => execFileSync(PSQL, ['-h', 'localhost', '-p', '55700', '-U', 'postgres', '-d', 'erp_dev', '-Atc', q], { encoding: 'utf8' }).trim();
const cid = Number(process.argv[2]);

(async () => {
  if (!cid || sql(`select code from companies where id = ${cid}`) !== 'T273') { console.log('Cần id đơn vị T273 (chạy t273.py run trước).'); process.exit(1); }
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
    await p.fill('input[autocomplete=username]', user); await p.fill('input[type=password]', user === 'admin' ? 'Admin@123' : 'T273@pass1'); await p.keyboard.press('Enter');
    await p.waitForTimeout(1500);
    await p.evaluate((id) => { const s = JSON.parse(localStorage.getItem('erp.session')); s.companyId = id; localStorage.setItem('erp.session', JSON.stringify(s)); }, cid);
    return p;
  };
  const pick = async (p, testid, text) => {
    const inp = p.locator(`[data-testid=${testid}] input`).first();
    await inp.click(); await inp.fill(text); await p.waitForTimeout(400); await p.keyboard.press('Enter'); await p.waitForTimeout(300);
  };
  try {
    const b = await enter('t273boss');
    await b.goto(E + '/#/crm/campaigns'); await b.reload(); await b.waitForTimeout(1800);
    const grid = flat(await b.locator('[data-testid=cp-grid]').innerText());
    say(grid.includes('Thang 12 G1') && grid.includes('SMS thang 12') && grid.includes('Đã gửi xong'), 'bảng chiến dịch');
    await b.locator('[data-testid=cp-add]').click(); await b.waitForTimeout(700);
    await b.fill('[data-testid=cp-name]', 'Tri an cuoi nam');
    await b.fill('[data-testid=cp-subject]', 'Thu tri an');
    await b.fill('[data-testid=cp-body]', 'Kinh gui {ten}, cam on Quy khach.');
    await b.locator('[data-testid=cp-src-partners]').check();
    await b.locator('[data-testid=cp-prepare]').click(); await b.waitForTimeout(1500);
    const n = sql(`select count(*) || '|' || c.subject || '|' || c.status from crm_campaign_recipients r join crm_campaigns c on c.id = r.campaign_id
      where c.company_id = ${cid} and c.name = 'Tri an cuoi nam' group by c.subject, c.status`);
    say(n === '3|Thu tri an|draft', 'lưu + lập danh sách (người liên hệ + khách): ' + n);
    const rc = flat(await b.locator('[data-testid=cp-recipients]').innerText());
    say(rc.includes('Từ chối') && rc.includes('Chưa có'), 'danh sách người nhận hiện trạng thái đồng ý');
    await b.screenshot({ path: 'erp/erp-273-campaign.png', fullPage: true });
    await b.getByRole('button', { name: 'Đóng', exact: true }).last().click(); await b.waitForTimeout(500);

    await b.locator('[data-testid=mk-tab-consents]').click(); await b.waitForTimeout(1000);
    await b.locator('[data-testid=cs-add]').click(); await b.waitForTimeout(600);
    await b.fill('[data-testid=cs-address]', 'b@t273.vn');
    await b.locator('[data-testid=cs-save]').click(); await b.waitForTimeout(800);
    say((await b.locator('[data-testid=cs-error]').innerText()).includes('căn cứ'), 'thiếu căn cứ → báo lỗi');
    { const i = errs.findIndex((x) => x.startsWith('400 ') && x.endsWith('/api/crm/marketing/consents')); if (i >= 0) errs.splice(i, 1); }   // lỗi 400 dự kiến
    await b.selectOption('[data-testid=cs-method]', 'software');
    await b.fill('[data-testid=cs-evidence]', 'Dang ky tren ung dung luc 09:00');
    await b.locator('[data-testid=cs-save]').click(); await b.waitForTimeout(1000);
    say(sql(`select status || '|' || method from crm_consents where company_id = ${cid} and address = 'b@t273.vn'`) === 'opt_in|software', 'ghi đồng ý (Đ11.2.d)');
    await b.locator('[data-testid=cs-grid]').locator('text=a@t273.vn').first().dblclick(); await b.waitForTimeout(900);
    const h = flat(await b.locator('[data-testid=cs-history]').innerText());
    say(h.includes('Từ chối') && h.includes('Đồng ý') && h.includes('liên kết'), 'lịch sử đồng ý / từ chối của a@');
    await b.screenshot({ path: 'erp/erp-273-consents.png', fullPage: true });

    const a = await enter('admin');
    await a.goto(E + '/#/crm/campaigns'); await a.reload(); await a.waitForTimeout(1500);
    await a.locator('[data-testid=mk-tab-settings]').click(); await a.waitForTimeout(800);
    await a.selectOption('[data-testid=ms-label]', '[AD]');
    await a.locator('[data-testid=ms-save]').click(); await a.waitForTimeout(1000);
    say(sql(`select label from crm_marketing_settings where company_id = ${cid}`) === '[AD]', 'quản trị đổi nhãn [AD]');
    await a.screenshot({ path: 'erp/erp-273-settings.png', fullPage: true });

    const s = await enter('t273s1');
    await s.goto(E + '/#/crm/campaigns'); await s.reload(); await s.waitForTimeout(1500);
    say(await s.locator('[data-testid=cp-add]').isDisabled(), 'nhân viên: không lập chiến dịch');
  } finally {
    await browser.close();
  }
  say(errs.length === 0, 'không lỗi trang / HTTP' + (errs.length ? ': ' + errs.join(' | ') : ''));
  console.log(ok && errs.length === 0 ? 'TẤT CẢ OK' : 'CÓ LỖI');
})();

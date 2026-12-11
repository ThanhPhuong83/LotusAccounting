import { useEffect, useMemo, useState } from 'react';
import { ListChecks, Mail, RefreshCw, Save, Send } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime } from '../../lib/format';

type MailForm = {
  enabled: boolean; host: string; port: number; use_tls: boolean; username: string; password_env: string;
  from_address: string; from_name: string; remind_overdue: boolean; remind_debt: boolean; remind_debt_days: number; notify_recurring: boolean;
  todo_digest: boolean; todo_digest_hour: number; todo_digest_last?: string | null; password_found?: boolean;
  remind_advance?: boolean; remind_advance_days?: number; remind_other?: boolean; remind_prepay?: boolean; remind_prepay_days?: number;
};
type LogRow = { id: number; kind: string; to_address: string; subject: string; status: string; error: string | null; created_at: string };

const KIND: Record<string, string> = {
  test: 'Thư thử', 'crm-reminder': 'Nhắc việc CRM', 'debt-reminder': 'Nhắc nợ quá hạn', 'debt-confirm': 'Đối chiếu công nợ', einvoice: 'Hoá đơn điện tử',
  'recurring-error': 'Lỗi chứng từ định kỳ', 'todo-digest': 'Việc cần làm mỗi sáng', 'advance-reminder': 'Nhắc hoàn ứng tạm ứng',
  'prepay-reminder': 'Nhắc giao hàng khoản trả trước', 'invoice-request': 'Đề nghị gửi hoá đơn',
};
type DigestResult = { items: number; recipients: number; sent: number; note: string | null };

/** Cấu hình gửi thư của đơn vị (SMTP), gửi thử, nhật ký gửi. Mật khẩu nằm ở biến môi trường máy chủ, không lưu CSDL. */
export function MailSettingsScreen() {
  const [f, setF] = useState<MailForm | null>(null);
  const [log, setLog] = useState<LogRow[]>([]);
  const [to, setTo] = useState('');
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');

  const load = async () => {
    try {
      const s = await get<MailForm>('/mail/settings');
      setF({ ...s, host: s.host ?? '', username: s.username ?? '', password_env: s.password_env ?? '', from_address: s.from_address ?? '', from_name: s.from_name ?? '' });
      setLog(await get<LogRow[]>('/mail/log'));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  };
  useEffect(() => {
    load();
  }, []);

  const columns = useMemo<Column<LogRow>[]>(() => [
    { key: 'created_at', title: 'Lúc', width: 140, value: (r) => fmtDateTime(r.created_at) },
    { key: 'kind', title: 'Loại', width: 120, value: (r) => KIND[r.kind] ?? r.kind },
    { key: 'to_address', title: 'Gửi tới', width: 220 },
    { key: 'subject', title: 'Tiêu đề', width: 280 },
    { key: 'status', title: 'Kết quả', width: 90, value: (r) => (r.status === 'sent' ? 'Đã gửi' : 'Lỗi'), cellClass: (r) => (r.status === 'sent' ? 'text-ok' : 'text-err') },
    { key: 'error', title: 'Lỗi', width: 320 },
  ], []);

  if (!f) return <div className="page-pad muted">Đang tải…</div>;
  const set = (p: Partial<MailForm>) => setF({ ...f, ...p });

  async function save() {
    setErr('');
    setBusy(true);
    try {
      const v = f!;
      await put('/mail/settings', { ...v, host: v.host || null, username: v.username || null, password_env: v.password_env || null,
        from_address: v.from_address || null, from_name: v.from_name || null });
      toast('Đã lưu cấu hình thư.');
      await load();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  /** Email việc cần làm: gửi ngay cho mọi người nhận, hoặc gửi thử tới địa chỉ ở ô "Gửi thử tới…". */
  async function digest(testOnly: boolean) {
    setErr('');
    setBusy(true);
    try {
      const r = await post<DigestResult>(testOnly ? '/mail/todo-digest/test' : '/mail/todo-digest/send-now', testOnly ? { to } : {});
      toast(r.note ?? (testOnly ? `Đã gửi thử tóm tắt ${r.items} việc tới ${to}.` : `Đã gửi tóm tắt ${r.items} việc cho ${r.sent}/${r.recipients} người.`),
        r.sent ? undefined : 'error');
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
      load();
    }
  }
  async function test() {
    setErr('');
    setBusy(true);
    try {
      await post('/mail/test', { to });
      toast(`Đã gửi thư thử tới ${to}.`);
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
      load();
    }
  }

  return (
    // Khung cấu hình hiện đủ (trước đây bị bảng nhật ký ép, che mất nút); nhật ký giữ tối thiểu 280px, màn thấp thì cả trang cuộn.
    <div className="split" style={{ overflow: 'auto' }}>
      <div className="page-pad" style={{ flex: '0 0 auto', overflow: 'visible' }}>
        <div className="card einv-settings">
          <div className="card-title"><Mail size={16} /> Gửi thư điện tử (SMTP)</div>
          <div className="form-grid two">
            <label className="fld-check span2"><input type="checkbox" checked={f.enabled} onChange={(e) => set({ enabled: e.target.checked })} /> Bật gửi thư</label>
            <label className="fld">Máy chủ SMTP<input className="inp" value={f.host} onChange={(e) => set({ host: e.target.value })} placeholder="smtp.gmail.com" /></label>
            <label className="fld">Cổng<input className="inp" type="number" value={f.port} onChange={(e) => set({ port: Number(e.target.value) })} /></label>
            <label className="fld-check span2"><input type="checkbox" checked={f.use_tls} onChange={(e) => set({ use_tls: e.target.checked })} /> Mã hoá STARTTLS (cổng 587)</label>
            <label className="fld">Tài khoản đăng nhập<input className="inp" value={f.username} onChange={(e) => set({ username: e.target.value })} placeholder="để trống nếu máy chủ không cần" /></label>
            <label className="fld">Biến môi trường chứa mật khẩu
              <input className="inp mono" value={f.password_env} onChange={(e) => set({ password_env: e.target.value })} placeholder="ERP_SMTP_PASSWORD" />
            </label>
            <label className="fld">Địa chỉ gửi<input className="inp" value={f.from_address} onChange={(e) => set({ from_address: e.target.value })} placeholder="ketoan@congty.vn" /></label>
            <label className="fld">Tên người gửi<input className="inp" value={f.from_name} onChange={(e) => set({ from_name: e.target.value })} placeholder="Phòng Kế toán" /></label>
            <label className="fld-check span2"><input type="checkbox" checked={f.remind_overdue} onChange={(e) => set({ remind_overdue: e.target.checked })} /> Tự nhắc qua email các việc CRM quá hạn (mỗi việc nhắc một lần, đổi hạn thì nhắc lại)</label>
            <label className="fld-check span2" title="Gửi cho người lưu mẫu (người đó không nhận được thì gửi quản trị đơn vị); mỗi lỗi báo một lần, không lặp lại mỗi giờ">
              <input type="checkbox" checked={f.notify_recurring ?? true} onChange={(e) => set({ notify_recurring: e.target.checked })} /> Gửi email khi chứng từ định kỳ
              không tự lập được (cho người lưu mẫu)</label>
            <label className="fld-check span2"><input type="checkbox" checked={f.remind_debt} onChange={(e) => set({ remind_debt: e.target.checked })} /> Tự gửi thư nhắc nợ quá hạn cho khách hàng có email (TK 131)</label>
            <label className="fld">Nhắc lại cùng khách sau (ngày)<input className="inp num" type="number" min={1} max={90} disabled={!f.remind_debt} value={f.remind_debt_days}
              onChange={(e) => set({ remind_debt_days: Number(e.target.value) || 7 })} /></label>
            <label className="fld-check span2">
              <input type="checkbox" checked={f.remind_other ?? false} onChange={(e) => set({ remind_other: e.target.checked })} /> Tự gửi thư nhắc khoản phải thu
              nội bộ / phải thu khác quá hạn cho đối tượng có email (TK 136, 138)</label>
            <div className="fld muted small" style={{ alignSelf: 'center' }}>Dùng mẫu thư nhắc nợ; nhắc lại cùng đối tượng theo số ngày nhắc lại nợ khách hàng ở trên.</div>
            <label className="fld-check span2" title="Số trả trước chưa trừ vào hoá đơn, quá hạn giao hàng / hoá đơn (ngày trả + số ngày ở Tuỳ chọn đơn vị, hoặc hạn đặt riêng)">
              <input type="checkbox" checked={f.remind_prepay ?? false} onChange={(e) => set({ remind_prepay: e.target.checked })} /> Tự gửi thư nhắc nhà cung cấp
              giao hàng / xuất hoá đơn cho khoản đã trả trước quá hạn (dư Nợ TK 331)</label>
            <label className="fld">Nhắc lại cùng nhà cung cấp sau (ngày)<input className="inp num" type="number" min={1} max={90} disabled={!f.remind_prepay}
              value={f.remind_prepay_days ?? 7} onChange={(e) => set({ remind_prepay_days: Number(e.target.value) || 7 })} /></label>
            <label className="fld-check span2"><input type="checkbox" checked={f.remind_advance ?? false} onChange={(e) => set({ remind_advance: e.target.checked })} /> Tự gửi thư nhắc
              nhân viên có email hoàn ứng tạm ứng quá hạn (TK 141)</label>
            <label className="fld">Nhắc lại cùng nhân viên sau (ngày)<input className="inp num" type="number" min={1} max={90} disabled={!f.remind_advance} value={f.remind_advance_days ?? 7}
              onChange={(e) => set({ remind_advance_days: Number(e.target.value) || 7 })} /></label>
            <label className="fld-check span2" title="Gửi cho người dùng có email, có quyền lập chứng từ hoặc quản trị; mỗi người tự tắt ở menu tài khoản (góc phải). Ngày không có việc thì không gửi.">
              <input type="checkbox" checked={f.todo_digest ?? true} onChange={(e) => set({ todo_digest: e.target.checked })} /> Gửi email tóm tắt Việc cần làm mỗi sáng
              (thứ 2 – thứ 7) cho kế toán, quản trị</label>
            <label className="fld">Giờ gửi (giờ Việt Nam)
              <select className="inp" disabled={!f.todo_digest} value={f.todo_digest_hour ?? 7} onChange={(e) => set({ todo_digest_hour: Number(e.target.value) })}>
                {[5, 6, 7, 8, 9, 10, 11].map((h) => <option key={h} value={h}>{h} giờ sáng</option>)}
              </select></label>
            <div className="fld muted small" style={{ alignSelf: 'end' }}>{f.todo_digest_last ? `Gửi gần nhất: ${fmtDate(f.todo_digest_last)}` : 'Chưa gửi lần nào'}</div>
          </div>
          <div className="muted small">
            Mật khẩu không lưu trong phần mềm: đặt biến môi trường trên máy chủ API rồi ghi tên biến ở đây.
            {f.password_env && (f.password_found ? <span className="text-ok"> Máy chủ đã có biến {f.password_env}.</span> : <span className="text-err"> Máy chủ chưa có biến {f.password_env}.</span>)}
          </div>
          {err && <div className="form-error">{err}</div>}
          <div className="row-inline costing-actions">
            <button className="btn btn-primary" disabled={busy} onClick={save}><Save size={14} /> Lưu</button>
            <span className="toolbar-sep" />
            <input className="inp w-220" value={to} onChange={(e) => setTo(e.target.value)} placeholder="Gửi thử tới…" />
            <button className="btn" disabled={busy || !to.trim()} onClick={test}><Send size={14} /> Gửi thử</button>
            <span className="toolbar-sep" />
            <button className="btn" disabled={busy || !to.trim()} onClick={() => digest(true)} title="Gửi tóm tắt việc cần làm hôm nay tới địa chỉ ở ô Gửi thử">
              <ListChecks size={14} /> Thử tóm tắt việc</button>
            <button className="btn" disabled={busy} onClick={() => digest(false)} title="Gửi ngay cho mọi người nhận; sáng nay chương trình không gửi lại">
              <Send size={14} /> Gửi tóm tắt việc ngay</button>
          </div>
        </div>
        <div className="section-title row-inline">Nhật ký gửi thư <button className="icon-btn" title="Tải lại" onClick={load}><RefreshCw size={13} /></button></div>
      </div>
      <div className="split-fill" style={{ minHeight: 280 }}>
        <DataGrid rows={log} columns={columns} rowKey={(r) => r.id} storageKey="mail-log" exportName="Nhat ky gui thu" emptyText="Chưa gửi thư nào" />
      </div>
    </div>
  );
}

import { useEffect, useState } from 'react';
import { Save, Send } from 'lucide-react';
import { toast } from '../../components/ui';
import { errorText, get, post, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';

/**
 * Kênh SMS / Zalo ZNS (206): cấu hình theo đơn vị — cổng SMS bất kỳ gọi HTTP (địa chỉ, tiêu đề xác thực, mẫu thân JSON) hoặc Zalo ZNS (mẫu tin đã duyệt);
 * token đọc từ biến môi trường trên máy chủ; khung giờ, giới hạn tin / ngày; nhắc nợ quá hạn qua tin nhắn; gửi thử; nhật ký.
 */
type S = { enabled: boolean; provider: 'http' | 'zalo_zns'; endpoint: string | null; token_env: string | null; auth_header: string; auth_scheme: string; sender: string | null;
  phone_format: '0' | '84'; body_template: string | null; zns_debt_template: string | null; send_from_hour: number; send_to_hour: number; daily_limit: number;
  remind_debt: boolean; remind_debt_days: number; debt_text: string | null };
type Resp = { settings: S; token_found: boolean; problems: string[]; default_body: string; default_debt_text: string; default_zns_endpoint: string;
  debt_placeholders: string[]; zns_params: string[] };
type Log = { id: number; kind: string; provider: string; to_phone: string; partner_code: string | null; partner_name: string | null; body: string | null; status: string;
  provider_ref: string | null; error: string | null; created_by: string | null; at: string };
const STATUS: Record<string, string> = { sent: 'Đã gửi', failed: 'Lỗi', skipped: 'Bỏ qua' };
const KIND: Record<string, string> = { test: 'Gửi thử', debt: 'Nhắc nợ' };

export function SmsSettingsScreen() {
  const [r, setR] = useState<Resp | null>(null);
  const [s, setS] = useState<S | null>(null);
  const [log, setLog] = useState<Log[]>([]);
  const [phone, setPhone] = useState('');
  const [text, setText] = useState('');
  const load = () => {
    get<Resp>('/sms/settings').then((x) => { setR(x); setS(x.settings); }, (e) => toast(errorText(e), 'error'));
    get<Log[]>('/sms/log').then(setLog, () => undefined);
  };
  useEffect(load, []);
  if (!s || !r) return <div className="page-pad muted">Đang tải…</div>;
  const set = (p: Partial<S>) => setS({ ...s, ...p });
  const save = async () => {
    try { await put('/sms/settings', s); toast('Đã lưu cấu hình tin nhắn.'); load(); } catch (e) { toast(errorText(e), 'error'); }
  };
  const test = async () => {
    try {
      const x = await post<{ status: string; ref: string | null; error: string | null }>('/sms/test', { phone, text: text || null });
      toast(x.status === 'sent' ? `Đã gửi (mã ${x.ref ?? '—'}).` : `${STATUS[x.status]}: ${x.error}`, x.status === 'sent' ? 'ok' : 'error');
      load();
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const zns = s.provider === 'zalo_zns';
  const row = (label: string, el: React.ReactNode, hint?: string) => <><label>{label}</label><div>{el}{hint && <div className="muted small">{hint}</div>}</div></>;
  return (
    <div className="page-pad" style={{ maxWidth: 1100 }}>
      <h2 style={{ marginTop: 0 }}>Tin nhắn SMS / Zalo</h2>
      {r.problems.length > 0 && <div className="check-strip warn">{r.problems.join(' ')}</div>}
      <div style={{ display: 'grid', gridTemplateColumns: '220px 1fr', gap: '8px 12px', alignItems: 'start' }}>
        {row('Bật kênh tin nhắn', <label><input type="checkbox" checked={s.enabled} onChange={(e) => set({ enabled: e.target.checked })} data-testid="sms-enabled" /> Bật</label>)}
        {row('Nhà cung cấp', <select className="inp" aria-label="Nhà cung cấp" value={s.provider} onChange={(e) => set({ provider: e.target.value as S['provider'] })} data-testid="sms-provider">
          <option value="http">Cổng SMS qua HTTP (khai địa chỉ, mẫu thân)</option><option value="zalo_zns">Zalo ZNS (mẫu tin đã duyệt)</option></select>,
          zns ? 'Zalo ZNS chỉ gửi theo mẫu tin do Zalo duyệt cho Official Account; access token cấp từ Zalo — đặt vào biến môi trường trên máy chủ.'
            : 'Dùng được với cổng SMS nhận yêu cầu HTTP POST JSON. Đọc tài liệu kết nối của nhà cung cấp để khai địa chỉ, tiêu đề xác thực và mẫu thân.')}
        {row('Địa chỉ gọi (endpoint)', <input className="inp" style={{ width: '100%' }} aria-label="Địa chỉ gọi" value={s.endpoint ?? ''} placeholder={zns ? r.default_zns_endpoint : 'https://…'}
          onChange={(e) => set({ endpoint: e.target.value || null })} data-testid="sms-endpoint" />, zns ? 'Để trống = địa chỉ mặc định của Zalo ZNS.' : undefined)}
        {row('Biến môi trường chứa token', <><input className="inp" aria-label="Biến môi trường token" value={s.token_env ?? ''} placeholder="vd SMS_TOKEN"
          onChange={(e) => set({ token_env: e.target.value || null })} /> {s.token_env && <span className={r.token_found ? 'muted small' : 'small text-err'}>
          {r.token_found ? 'đã có trên máy chủ' : 'chưa có trên máy chủ'}</span>}</>, 'Token / khoá không lưu trong CSDL — đặt trong biến môi trường của máy chủ ứng dụng.')}
        {!zns && <>
          {row('Tiêu đề xác thực', <span style={{ display: 'flex', gap: 6 }}>
            <input className="inp" aria-label="Tên tiêu đề xác thực" value={s.auth_header} onChange={(e) => set({ auth_header: e.target.value })} style={{ width: 180 }} />
            <input className="inp" aria-label="Kiểu xác thực" value={s.auth_scheme} onChange={(e) => set({ auth_scheme: e.target.value })} style={{ width: 120 }} placeholder="Bearer / trống" />
          </span>, 'Giá trị gửi = <kiểu> <token> (kiểu trống = chỉ token).')}
          {row('Tên người gửi (brandname)', <input className="inp" aria-label="Tên người gửi" maxLength={30} value={s.sender ?? ''} onChange={(e) => set({ sender: e.target.value || null })} />)}
          {row('Dạng số điện thoại', <select className="inp" aria-label="Dạng số" value={s.phone_format} onChange={(e) => set({ phone_format: e.target.value as S['phone_format'] })}>
            <option value="84">84912345678</option><option value="0">0912345678</option></select>)}
          {row('Mẫu thân yêu cầu (JSON)', <textarea className="inp" aria-label="Mẫu thân" rows={3} style={{ width: '100%', fontFamily: 'monospace' }} value={s.body_template ?? ''}
            placeholder={r.default_body} onChange={(e) => set({ body_template: e.target.value || null })} />, 'Thay {{to}}, {{text}}, {{sender}}. Để trống = mẫu mặc định.')}
        </>}
        {row('Khung giờ gửi tự động', <span>từ <input className="inp" style={{ width: 50 }} aria-label="Từ giờ" value={s.send_from_hour} onChange={(e) => set({ send_from_hour: Number(e.target.value) || 0 })} /> giờ
          đến <input className="inp" style={{ width: 50 }} aria-label="Đến giờ" value={s.send_to_hour} onChange={(e) => set({ send_to_hour: Number(e.target.value) || 0 })} /> giờ</span>,
          'Giờ Việt Nam; tin tự động ngoài khung giờ chờ lượt sau. Đơn vị tự đặt theo quy định về tin nhắn và thoả thuận với khách hàng.')}
        {row('Giới hạn tin mỗi ngày', <input className="inp" style={{ width: 90 }} aria-label="Giới hạn tin" value={s.daily_limit} onChange={(e) => set({ daily_limit: Number(e.target.value) || 0 })} />)}
        {row('Nhắc nợ quá hạn qua tin nhắn', <label><input type="checkbox" checked={s.remind_debt} onChange={(e) => set({ remind_debt: e.target.checked })} data-testid="sms-remind" /> Bật — nhắc lại sau
          {' '}<input className="inp" style={{ width: 50 }} aria-label="Nhắc lại sau" value={s.remind_debt_days} onChange={(e) => set({ remind_debt_days: Number(e.target.value) || 0 })} /> ngày</label>,
          'Khách hàng (TK 131) có hoá đơn quá hạn và số di động trong danh mục đối tượng; chạy cùng lượt nhắc nợ.')}
        {zns ? row('Mã mẫu tin nhắc nợ (ZNS)', <input className="inp" aria-label="Mã mẫu ZNS" value={s.zns_debt_template ?? ''} onChange={(e) => set({ zns_debt_template: e.target.value || null })} />,
          `Mẫu tin trên Zalo cần khai các tham số: ${r.zns_params.join(', ')}.`)
          : row('Nội dung tin nhắc nợ', <textarea className="inp" aria-label="Nội dung nhắc nợ" rows={2} maxLength={480} style={{ width: '100%' }} value={s.debt_text ?? ''}
            placeholder={r.default_debt_text} onChange={(e) => set({ debt_text: e.target.value || null })} />,
            `Thay ${r.debt_placeholders.map((x) => `{{${x}}}`).join(', ')}. Tin có dấu tiếng Việt thường tính phí theo nhiều tin hơn — tuỳ nhà cung cấp.`)}
      </div>
      <div style={{ marginTop: 12 }}><button className="btn btn-primary" onClick={() => void save()} data-testid="sms-save"><Save size={14} /> Lưu</button></div>

      <h3>Gửi thử</h3>
      <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
        <input className="inp" aria-label="Số điện thoại thử" placeholder="Số di động" value={phone} onChange={(e) => setPhone(e.target.value)} style={{ width: 160 }} data-testid="sms-phone" />
        {!zns && <input className="inp" aria-label="Nội dung thử" placeholder="Nội dung (để trống = tin thử mặc định)" value={text} onChange={(e) => setText(e.target.value)} style={{ width: 420 }} />}
        <button className="btn" onClick={() => void test()} data-testid="sms-test"><Send size={14} /> Gửi thử</button>
        {zns && <span className="muted small">Zalo ZNS gửi mẫu nhắc nợ với số liệu mẫu.</span>}
      </div>

      <h3>Nhật ký gửi (500 gần nhất)</h3>
      <table className="grid-table" data-testid="sms-log">
        <thead><tr><th>Lúc</th><th>Loại</th><th>Số</th><th>Đối tượng</th><th>Nội dung</th><th>Trạng thái</th><th>Mã / lỗi</th><th>Người gửi</th></tr></thead>
        <tbody>
          {log.length === 0 && <tr><td colSpan={8} className="muted c">Chưa gửi tin nào.</td></tr>}
          {log.map((l) => (
            <tr key={l.id}>
              <td style={{ whiteSpace: 'nowrap' }}>{fmtDateTime(l.at)}</td><td>{KIND[l.kind] ?? l.kind}{l.provider === 'zalo_zns' ? ' (ZNS)' : ''}</td><td>{l.to_phone}</td>
              <td>{l.partner_code ? `${l.partner_code} - ${l.partner_name}` : ''}</td><td className="small">{l.body}</td>
              <td className={l.status === 'failed' ? 'text-err' : l.status === 'skipped' ? 'muted' : undefined}>{STATUS[l.status]}</td>
              <td className="small">{l.provider_ref ?? l.error}</td><td>{l.created_by ?? (l.kind === 'test' ? '' : 'tự động')}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

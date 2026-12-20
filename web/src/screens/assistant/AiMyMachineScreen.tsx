import { useEffect, useState } from 'react';
import { AlertTriangle, CheckCircle2, Copy, Download, MonitorSmartphone, PlugZap, RefreshCw, Trash2 } from 'lucide-react';
import { confirmDialog, Spinner, toast } from '../../components/ui';
import { del, download, errorText, get, post, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';

type Runner = {
  id: string; label: string; machine: string | null; version: string | null; created_at: string; last_seen: string | null; online: boolean; outdated: boolean;
  engines: { engine: string; version: string }[];
};
type State = {
  allowed: boolean; enabled: boolean; engine: string; model: string; active: boolean; runners: Runner[];
  engines: { code: string; name: string; models: string[] }[];
};
const MODEL_LABEL: Record<string, string> = { sonnet: 'Sonnet — cân bằng, khuyên dùng', haiku: 'Haiku — nhanh, tốn ít nhất', opus: 'Opus — mạnh nhất, tốn nhiều nhất' };
const SCRIPT = 'scarlet-ai-runner.ps1';
const RUN = `powershell -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\\Downloads\\${SCRIPT}"`;

/**
 * AI trên máy của tôi (248): trợ lý AI chạy bằng tài khoản Claude / ChatGPT của chính người dùng, qua lệnh đã đăng nhập trên máy họ.
 * Phần mềm không nhận đăng nhập AI; chương trình trên máy chỉ nhận việc của chính người đã ghép máy.
 */
export function AiMyMachineScreen() {
  const [s, setS] = useState<State | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [token, setToken] = useState<string | null>(null);
  const [model, setModel] = useState('');

  async function load(quiet = false) {
    try {
      const r = await get<State>('/ai-cli');
      setS(r);
      if (!quiet) setModel(r.model);
    } catch (e) {
      if (!quiet) toast(errorText(e), 'error');
    }
  }
  useEffect(() => {
    void load();
    const t = window.setInterval(() => { if (document.visibilityState === 'visible') void load(true); }, 10_000);
    return () => window.clearInterval(t);
  }, []);

  async function act(label: string, f: () => Promise<unknown>, done?: string) {
    setBusy(label);
    try {
      await f();
      if (done) toast(done);
      await load();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(null);
    }
  }
  const save = (patch: Partial<Pick<State, 'enabled' | 'engine' | 'model'>>) =>
    act('save', () => put('/ai-cli', { enabled: s!.enabled, engine: s!.engine, model: s!.model, ...patch }), 'Đã lưu.');
  const pair = () => act('pair', async () => setToken((await post<{ token: string }>('/ai-cli/pair', { label: '' })).token));
  async function revoke(r: Runner) {
    if (await confirmDialog(<>Thu hồi máy <b>{r.machine ?? 'chưa chạy lần nào'}</b>? Chương trình trên máy đó sẽ tự dừng.</>, { danger: true, okText: 'Thu hồi' }))
      await act('revoke', () => del(`/ai-cli/runners/${r.id}`), 'Đã thu hồi.');
  }
  const test = () => act('test', async () => {
    const r = await post<{ text: string; model: string; ms: number }>('/ai-cli/test', {});
    toast(`${r.model} trả lời "${r.text}" sau ${(r.ms / 1000).toLocaleString('vi-VN', { maximumFractionDigits: 1 })} giây.`);
  });
  const copy = (text: string) => navigator.clipboard?.writeText(text).then(() => toast('Đã chép lệnh.'), () => toast('Không chép được — bôi đen rồi chép tay.', 'warn'));

  if (!s) return <div className="pad"><Spinner /></div>;
  const eng = s.engines.find((e) => e.code === s.engine) ?? s.engines[0];
  const online = s.runners.some((r) => r.online);
  const first = token ? `${RUN} -Server "${window.location.origin}" -Token "${token}"` : '';
  return (
    <div className="page-pad ai-mine" data-testid="ai-mine">
      {!s.allowed && <div className="check-strip warn"><AlertTriangle size={14} /> Đơn vị chưa cho phép dùng tài khoản AI cá nhân. Quản trị bật ở Trợ lý AI › Quản trị AI › Nhà cung cấp AI.</div>}
      {s.allowed && s.enabled && (s.active
        ? <div className="check-strip ok" data-testid="ai-mine-on"><CheckCircle2 size={14} /> Đang chạy — trợ lý AI của bạn dùng {eng.name} trên máy của bạn.</div>
        : <div className="check-strip warn"><AlertTriangle size={14} /> {!s.runners.length ? 'Chưa ghép máy nào.' : online ? `Máy đang chạy chưa có ${eng.name} — cài, đăng nhập rồi chạy lại chương trình.` : 'Máy chưa chạy chương trình — mở lại lệnh bên dưới.'} Trong lúc đó trợ lý dùng nhà cung cấp AI của đơn vị (nếu có).</div>)}

      <div className="card">
        <div className="card-title">Dùng tài khoản AI của tôi</div>
        <div className="form-grid">
          <label className="fld fld-check span3"><input type="checkbox" data-testid="ai-mine-enable" checked={s.enabled} disabled={!!busy || (!s.allowed && !s.enabled)} onChange={(e) => void save({ enabled: e.target.checked })} />
            Chạy trợ lý AI bằng tài khoản AI của tôi, qua chương trình trên máy của tôi</label>
          <label className="fld"><span>Tài khoản</span>
            <select className="inp" data-testid="ai-mine-engine" value={s.engine} disabled={!!busy} onChange={(e) => void save({ engine: e.target.value, model: '' })}>
              {s.engines.map((e) => <option key={e.code} value={e.code}>{e.name}</option>)}
            </select></label>
          <label className="fld"><span>Mô hình</span>
            {eng.models.length
              ? <select className="inp" value={s.model} disabled={!!busy} onChange={(e) => void save({ model: e.target.value })}>
                {!eng.models.includes(s.model) && <option value={s.model}>{s.model}</option>}
                {eng.models.map((m) => <option key={m} value={m}>{MODEL_LABEL[m] ?? m}</option>)}
              </select>
              : <input className="inp" value={model} maxLength={40} placeholder="Trống = mặc định của gói" disabled={!!busy} onChange={(e) => setModel(e.target.value)} onBlur={() => { if (model !== s.model) void save({ model }); }} />}</label>
        </div>
        <p className="muted small">Chỉ cho việc của chính bạn. Câu hỏi, số liệu bạn được xem và ảnh phiếu được gửi tới {s.engine === 'codex' ? 'OpenAI' : 'Anthropic'} qua tài khoản của bạn và tính vào hạn mức gói của bạn.
          Phần mềm không nhận, không lưu đăng nhập AI. Câu hỏi chạy theo lịch không dùng tài khoản này.</p>
      </div>

      <div className="card">
        <div className="card-title">Máy đã ghép
          <span style={{ display: 'flex', gap: 6 }}>
            <button className="btn btn-sm" disabled={!!busy || !s.active} onClick={() => void test()} data-testid="ai-mine-test"><PlugZap size={13} /> {busy === 'test' ? 'Đang thử…' : 'Thử kết nối'}</button>
            <button className="btn btn-sm btn-primary" disabled={!!busy || !s.allowed || s.runners.length >= 5} onClick={() => void pair()} data-testid="ai-mine-pair"><MonitorSmartphone size={13} /> Ghép máy này</button>
            <button className="icon-btn" title="Làm tươi" onClick={() => void load()}><RefreshCw size={14} /></button>
          </span>
        </div>
        {!s.runners.length ? <div className="muted">Chưa có máy nào.</div> : (
          <table className="mini-table">
            <thead><tr><th>Máy</th><th>Tình trạng</th><th>AI có trên máy</th><th>Ghép lúc</th><th style={{ width: 40 }} /></tr></thead>
            <tbody>{s.runners.map((r) => (
              <tr key={r.id} data-testid="ai-mine-runner">
                <td>{r.machine ?? <span className="muted">chưa chạy lần nào</span>}</td>
                <td><span className={'badge ' + (r.online ? 'badge-ok' : '')}>{r.online ? 'Đang chạy' : 'Không chạy'}</span>{!r.online && r.last_seen ? <span className="muted small"> lần cuối {fmtDateTime(r.last_seen)}</span> : null}
                  {r.outdated && <span className="badge badge-warn" title="Tải lại chương trình rồi chạy lại">bản cũ</span>}</td>
                <td>{r.engines.map((e) => `${s.engines.find((x) => x.code === e.engine)?.name ?? e.engine} ${e.version}`).join(', ')}</td>
                <td>{fmtDateTime(r.created_at)}</td>
                <td><button className="icon-btn" title="Thu hồi máy" aria-label={`Thu hồi ${r.machine ?? 'máy'}`} disabled={!!busy} onClick={() => void revoke(r)}><Trash2 size={14} /></button></td>
              </tr>
            ))}</tbody>
          </table>
        )}
      </div>

      <div className="card">
        <div className="card-title">{token ? 'Làm trên máy của bạn — mã chỉ hiện một lần' : 'Chạy chương trình trên máy'}
          <button className="btn btn-sm" onClick={() => void download('/ai-cli/runner-script', SCRIPT).catch((e) => toast(errorText(e), 'error'))} data-testid="ai-mine-download"><Download size={13} /> Tải chương trình</button></div>
        <ol className="ai-mine-steps">
          <li>{s.engine === 'codex' ? <>Cài Codex, đăng nhập bằng tài khoản ChatGPT (lệnh <code>codex login</code>).</> : <>Cài Claude Code, mở cửa sổ lệnh gõ <code>claude</code> và đăng nhập tài khoản của bạn.</>}</li>
          <li>Bấm Tải chương trình, lưu vào thư mục Tải về (Downloads).</li>
          <li>{token ? 'Mở PowerShell, dán lệnh dưới đây rồi Enter:' : 'Lần đầu: bấm Ghép máy này để lấy lệnh có mã kết nối. Các lần sau mở PowerShell, chạy:'}
            <div className="ai-mine-cmd"><textarea className="inp" readOnly aria-label="Lệnh chạy trên máy của bạn" rows={token ? 3 : 2} value={token ? first : RUN} onFocus={(e) => e.currentTarget.select()} data-testid="ai-mine-cmd" />
              <button className="btn btn-sm" onClick={() => void copy(token ? first : RUN)}><Copy size={13} /> Chép</button></div></li>
          <li>Để cửa sổ đó mở trong lúc dùng trợ lý. Đóng cửa sổ là ngừng dùng tài khoản của bạn.</li>
        </ol>
        {token && <button className="btn btn-sm" onClick={() => setToken(null)}>Đã chép xong</button>}
      </div>
    </div>
  );
}

import { useEffect, useState } from 'react';
import { RefreshCw, Save, Settings } from 'lucide-react';
import { Empty, toast } from '../../components/ui';
import { ImportRunDialog, RunCounts, RunFile, RunStatus, type RunPage } from '../../components/ImportHistory';
import { errorText, get, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';

type Source = { code: string; label: string; screen: string; undoable: boolean };
type ImportSettings = { file_retention_days: number; run_retention_days: number | null; max_store_mb: number; store_preview: 'never' | 'errors' | 'always'; updated_at: string | null };
type User = { id: number; username: string; full_name: string | null };

const SIZE = 50;

/** Lịch sử nhập dữ liệu (194) — quản trị xem mọi lần nhập của đơn vị đang làm việc, tải tệp gốc, hoàn tác; cấu hình giữ tệp. */
export function ImportHistoryScreen() {
  const [sources, setSources] = useState<Source[]>([]);
  const [users, setUsers] = useState<User[]>([]);
  const [source, setSource] = useState('');
  const [user, setUser] = useState('');
  const [status, setStatus] = useState('');
  const [mode, setMode] = useState('');
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [q, setQ] = useState('');
  const [page, setPage] = useState(1);
  const [data, setData] = useState<RunPage | null>(null);
  const [open, setOpen] = useState<number | null>(null);
  const [showSettings, setShowSettings] = useState(false);

  useEffect(() => {
    get<Source[]>('/import-history/sources').then(setSources, () => undefined);
    get<User[]>('/users').then(setUsers, () => undefined);
  }, []);

  async function load(p = page) {
    try {
      setData(await get<RunPage>('/import-history', {
        all: true, source: source || undefined, user: user || undefined, status: status || undefined, mode: mode || undefined,
        from: from || undefined, to: to || undefined, q: q.trim() || undefined, page: p, size: SIZE,
      }));
    } catch (e) { toast(errorText(e), 'error'); }
  }
  useEffect(() => { setPage(1); load(1); }, [source, user, status, mode, from, to]);

  const pages = data ? Math.max(1, Math.ceil(data.total / SIZE)) : 1;
  const catalog = sources.filter((s) => s.code.startsWith('import:'));
  const docs = sources.filter((s) => !s.code.startsWith('import:'));
  return (
    <div className="split">
      <div className="toolbar ih-filters">
        <select aria-label="Loại nhập" className="inp" value={source} onChange={(e) => setSource(e.target.value)} style={{ width: 260 }} data-testid="ih-source">
          <option value="">Mọi loại nhập</option>
          <optgroup label="Chứng từ / hoá đơn / sao kê">{docs.map((s) => <option key={s.code} value={s.code}>{s.label}</option>)}</optgroup>
          <optgroup label="Danh mục / số dư đầu kỳ">
            <option value="import:*">Mọi loại danh mục</option>
            {catalog.map((s) => <option key={s.code} value={s.code}>{s.label.replace('Nhập danh mục: ', '')}</option>)}
          </optgroup>
        </select>
        <select aria-label="Người nhập" className="inp" value={user} onChange={(e) => setUser(e.target.value)} style={{ width: 180 }}>
          <option value="">Mọi người dùng</option>
          {users.map((u) => <option key={u.id} value={u.id}>{u.full_name || u.username}</option>)}
        </select>
        <div className="seg" data-testid="ih-status">
          {[['', 'Tất cả'], ['ok', 'Thành công'], ['partial', 'Một phần'], ['error', 'Có lỗi'], ['failed', 'Bị từ chối'], ['undone', 'Đã hoàn tác']].map(([v, l]) => (
            <button key={v} className={status === v ? 'on' : ''} onClick={() => setStatus(v)}>{l}</button>
          ))}
        </div>
        <select aria-label="Lần ghi / kiểm tra thử" className="inp" value={mode} onChange={(e) => setMode(e.target.value)} style={{ width: 150 }}>
          <option value="">Ghi + kiểm tra thử</option><option value="apply">Chỉ lần ghi</option><option value="preview">Chỉ kiểm tra thử</option>
        </select>
        <input className="inp" type="date" value={from} onChange={(e) => setFrom(e.target.value)} style={{ width: 140 }} title="Từ ngày" />
        <input className="inp" type="date" value={to} onChange={(e) => setTo(e.target.value)} style={{ width: 140 }} title="Đến ngày" />
        <input className="inp" placeholder="Tìm tệp, thông báo, người, mã lỗi…" value={q} onChange={(e) => setQ(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter') { setPage(1); load(1); } }} style={{ width: 220 }} data-testid="ih-search" />
        <button className="icon-btn" onClick={() => load()} title="Làm tươi"><RefreshCw size={16} /></button>
        <span className="grow" />
        <button className="btn" onClick={() => setShowSettings((v) => !v)} data-testid="ih-settings-toggle"><Settings size={15} /> Cấu hình lưu tệp</button>
      </div>
      <div className="split-fill" style={{ overflow: 'auto' }}>
        <div className="page-pad" style={{ display: 'flex', flexDirection: 'column', gap: 12 }}>
          {showSettings && <SettingsCard onSaved={() => load()} />}
          <div className="card">
            {!data ? <div className="muted">Đang tải…</div> : data.rows.length === 0 ? <Empty text="Không có lần nhập nào khớp điều kiện." /> : <>
              <table className="mini-table el-table" data-testid="ih-table">
                <thead><tr><th style={{ width: 130 }}>Lúc</th><th style={{ width: 220 }}>Loại nhập</th><th style={{ width: 140 }}>Người nhập</th><th style={{ width: 190 }}>Kết quả</th>
                  <th style={{ width: 250 }}>Tệp</th><th style={{ width: 190 }}>Số liệu</th><th>Ghi chú</th></tr></thead>
                <tbody>
                  {data.rows.map((r) => (
                    <tr key={r.id} className="clickable" onClick={() => setOpen(r.id)} data-testid="ih-row">
                      <td className="small">{fmtDateTime(r.started_at)}</td>
                      <td className="small">{r.source_label}</td>
                      <td className="small">{r.user_name || r.username || '—'}</td>
                      <td><RunStatus r={r} /></td>
                      <td><RunFile r={r} /></td>
                      <td><RunCounts r={r} />{r.docs > 0 && <div className="muted small">{r.docs} chứng từ / bản ghi tạo ra</div>}</td>
                      <td className="small">{r.undo_summary ?? r.message}{r.error_ref && <span className="muted"> ({r.error_ref})</span>}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
              <div className="toolbar" style={{ padding: '8px 0 0' }}>
                <span className="muted small">{data.total.toLocaleString('vi-VN')} lần nhập · tệp gốc giữ {data.file_retention_days} ngày</span>
                <span className="grow" />
                <button className="btn btn-sm" disabled={page <= 1} onClick={() => { setPage(page - 1); load(page - 1); }}>Trước</button>
                <span className="small">Trang {page}/{pages}</span>
                <button className="btn btn-sm" disabled={page >= pages} onClick={() => { setPage(page + 1); load(page + 1); }}>Sau</button>
              </div>
            </>}
          </div>
        </div>
      </div>
      {open !== null && <ImportRunDialog id={open} onClose={() => setOpen(null)} onChanged={() => load()} />}
    </div>
  );
}

function SettingsCard({ onSaved }: { onSaved: () => void }) {
  const [s, setS] = useState<ImportSettings | null>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => { get<ImportSettings>('/admin/import-history/settings').then(setS, (e) => toast(errorText(e), 'error')); }, []);
  if (!s) return null;
  async function save() {
    setBusy(true);
    try {
      setS(await put<ImportSettings>('/admin/import-history/settings', s));
      toast('Đã lưu cấu hình lịch sử nhập.');
      onSaved();
    } catch (e) { toast(errorText(e), 'error'); }
    finally { setBusy(false); }
  }
  return (
    <div className="card el-settings" data-testid="ih-settings">
      <div className="el-sec">Cấu hình lưu tệp gốc {s.updated_at && <span className="muted small">(sửa lần cuối {fmtDateTime(s.updated_at)})</span>}</div>
      <div className="el-form">
        <label>Giữ tệp gốc (ngày)
          <input className="inp" type="number" min={1} max={3650} value={s.file_retention_days} onChange={(e) => setS({ ...s, file_retention_days: Number(e.target.value) })} /></label>
        <label>Giữ dòng lịch sử (ngày, trống = mãi)
          <input className="inp" type="number" min={30} value={s.run_retention_days ?? ''} onChange={(e) => setS({ ...s, run_retention_days: e.target.value ? Number(e.target.value) : null })} /></label>
        <label>Không lưu tệp lớn hơn (MB)
          <input className="inp" type="number" min={1} max={1024} value={s.max_store_mb} onChange={(e) => setS({ ...s, max_store_mb: Number(e.target.value) })} /></label>
        <label>Lưu tệp của lần kiểm tra thử
          <select className="inp" value={s.store_preview} onChange={(e) => setS({ ...s, store_preview: e.target.value as ImportSettings['store_preview'] })}>
            <option value="errors">Chỉ khi có lỗi</option><option value="always">Luôn lưu</option><option value="never">Không lưu</option>
          </select></label>
        <div><button className="btn btn-primary" onClick={save} disabled={busy} data-testid="ih-settings-save"><Save size={14} /> Lưu</button></div>
      </div>
      <div className="muted small" style={{ marginTop: 8 }}>
        Tệp lưu theo nơi lưu tệp đính kèm của máy chủ (CSDL / thư mục / S3) kèm mã SHA-256. Hết hạn: tác vụ nền "Dọn tệp nhập dữ liệu" xoá tệp, dòng lịch sử vẫn giữ.
        Lần ghi và lần bị từ chối luôn lưu tệp; hoá đơn XML luôn lưu tệp vì là chứng từ gốc của bút toán lập ra.
      </div>
    </div>
  );
}

import { useEffect, useState } from 'react';
import { Plus, Save, Star, Trash2 } from 'lucide-react';
import { confirmDialog, toast } from '../../components/ui';
import { del, errorText, post, put } from '../../lib/api';
import { usePipelines, type CrmStage } from './CrmScreens';

/** Cấu hình quy trình bán hàng + giai đoạn (226) — quản trị. won / lost: đổi tên được, không xoá / tắt; xác suất cố định 100 / 0. */
type Row = CrmStage & { dirty?: boolean };
const KIND_LABEL: Record<string, string> = { open: 'Đang mở', won: 'Kết thúc — thành công', lost: 'Kết thúc — không thành' };

export function PipelinesScreen() {
  const [ver, setVer] = useState(0);
  const pipelines = usePipelines(ver);
  const [pid, setPid] = useState<number | null>(null);
  const [rows, setRows] = useState<Row[]>([]);
  const [neu, setNeu] = useState({ code: '', name: '', probability: 20, stale_days: '' });
  const [np, setNp] = useState({ code: '', name: '' });
  const pipe = pipelines.find((p) => p.id === pid);
  useEffect(() => { if (pipelines.length && !pipelines.some((p) => p.id === pid)) setPid((pipelines.find((p) => p.is_default) ?? pipelines[0]).id); }, [pipelines, pid]);
  useEffect(() => { setRows((pipe?.stages ?? []).map((s) => ({ ...s })).sort((a, b) => a.sort - b.sort)); }, [pipe]);
  const reload = () => setVer((v) => v + 1);
  const run = async (fn: () => Promise<unknown>, msg: string) => {
    try { await fn(); toast(msg); reload(); } catch (e) { toast(errorText(e), 'error'); }
  };
  const patch = (id: number, p: Partial<Row>) => setRows((rs) => rs.map((r) => (r.id === id ? { ...r, ...p, dirty: true } : r)));
  const saveRow = (r: Row) => run(() => put(`/crm/stages/${r.id}`, { code: r.code, name: r.name, probability: r.probability, sort: r.sort, color: r.color,
    stale_days: r.stale_days, is_active: r.is_active }), `Đã lưu giai đoạn ${r.name}.`);

  return (
    <div className="page-pad" style={{ maxWidth: 1100 }} data-testid="crm-pipes">
      <div className="toolbar" style={{ padding: 0, marginBottom: 8, flexWrap: 'wrap' }}>
        <select className="inp tb-select" value={pid ?? ''} onChange={(e) => setPid(Number(e.target.value))} data-testid="pipe-select" aria-label="Quy trình">
          {pipelines.map((p) => <option key={p.id} value={p.id}>{p.name}{p.is_default ? ' (mặc định)' : ''}{p.is_active ? '' : ' — đang tắt'}</option>)}
        </select>
        {pipe && !pipe.is_default && (
          <>
            <button className="btn btn-sm" onClick={() => run(() => put(`/crm/pipelines/${pipe.id}`, { code: pipe.code, name: pipe.name, is_default: true, is_active: true }), 'Đã đặt làm mặc định.')}
              data-testid="pipe-default"><Star size={13} /> Đặt làm mặc định</button>
            <button className="btn btn-sm" onClick={() => run(() => put(`/crm/pipelines/${pipe.id}`, { code: pipe.code, name: pipe.name, is_default: false, is_active: !pipe.is_active }),
              pipe.is_active ? 'Đã tắt quy trình.' : 'Đã bật quy trình.')}>{pipe.is_active ? 'Tắt quy trình' : 'Bật quy trình'}</button>
            {pipe.opportunities === 0 && <button className="btn btn-sm" onClick={async () => {
              if (await confirmDialog(<>Xoá quy trình <b>{pipe.name}</b>?</>, { danger: true, okText: 'Xoá' })) run(() => del(`/crm/pipelines/${pipe.id}`), 'Đã xoá quy trình.');
            }}><Trash2 size={13} /> Xoá</button>}
          </>
        )}
        <span className="toolbar-sep" />
        <input className="inp" style={{ width: 110 }} placeholder="Mã (VD DU_AN)" value={np.code} data-testid="pipe-new-code" onChange={(e) => setNp({ ...np, code: e.target.value })} />
        <input className="inp w-220" placeholder="Tên quy trình mới" value={np.name} data-testid="pipe-new-name" onChange={(e) => setNp({ ...np, name: e.target.value })} />
        <button className="btn btn-sm" disabled={!np.code.trim() || !np.name.trim()} data-testid="pipe-add"
          onClick={() => run(async () => { const r = await post<{ id: number }>('/crm/pipelines', { code: np.code, name: np.name, is_default: false, is_active: true }); setPid(r.id); setNp({ code: '', name: '' }); }, 'Đã thêm quy trình.')}>
          <Plus size={13} /> Thêm quy trình</button>
      </div>
      <table className="mini-table" data-testid="stage-table">
        <thead><tr><th>Thứ tự</th><th>Mã</th><th>Tên giai đoạn</th><th>Loại</th><th className="num">Xác suất %</th><th>Màu</th><th className="num">Cảnh báo đứng yên (ngày)</th><th>Dùng</th><th className="num">Cơ hội</th><th /></tr></thead>
        <tbody>
          {rows.map((r) => {
            const end = r.kind !== 'open';
            return (
              <tr key={r.id} data-testid={`stage-${r.code}`}>
                <td><input className="inp num" style={{ width: 60 }} type="number" aria-label={`Thứ tự — ${r.name}`} value={r.sort} onChange={(e) => patch(r.id, { sort: Number(e.target.value) })} /></td>
                <td><code>{r.code}</code></td>
                <td><input className="inp" aria-label={`Tên giai đoạn ${r.code}`} value={r.name} data-testid={`stage-name-${r.code}`} onChange={(e) => patch(r.id, { name: e.target.value })} /></td>
                <td className="small">{KIND_LABEL[r.kind]}</td>
                <td><input className="inp num" style={{ width: 70 }} type="number" aria-label={`Xác suất % — ${r.name}`} value={r.probability} disabled={end} data-testid={`stage-prob-${r.code}`} onChange={(e) => patch(r.id, { probability: Number(e.target.value) })} /></td>
                <td><input type="color" aria-label={`Màu — ${r.name}`} value={r.color ?? '#8a948c'} onChange={(e) => patch(r.id, { color: e.target.value })} /></td>
                <td><input className="inp num" style={{ width: 70 }} type="number" aria-label={`Cảnh báo đứng yên (ngày) — ${r.name}`} value={r.stale_days ?? ''} disabled={end} placeholder="—" data-testid={`stage-stale-${r.code}`}
                  onChange={(e) => patch(r.id, { stale_days: e.target.value ? Number(e.target.value) : null })} /></td>
                <td><input type="checkbox" aria-label="Đang dùng" checked={r.is_active} disabled={end} onChange={(e) => patch(r.id, { is_active: e.target.checked })} /></td>
                <td className="num">{r.opportunities}</td>
                <td style={{ whiteSpace: 'nowrap' }}>
                  <button className="icon-btn" disabled={!r.dirty} title="Lưu" onClick={() => saveRow(r)} data-testid={`stage-save-${r.code}`}><Save size={14} /></button>
                  {!end && r.opportunities === 0 && <button className="icon-btn" title="Xoá" onClick={async () => {
                    if (await confirmDialog(<>Xoá giai đoạn <b>{r.name}</b>?</>, { danger: true, okText: 'Xoá' })) run(() => del(`/crm/stages/${r.id}`), 'Đã xoá giai đoạn.');
                  }}><Trash2 size={14} /></button>}
                </td>
              </tr>
            );
          })}
          {pipe && (
            <tr>
              <td /><td><input className="inp" style={{ width: 100 }} placeholder="ma_moi" aria-label="Mã giai đoạn mới" value={neu.code} data-testid="stage-new-code" onChange={(e) => setNeu({ ...neu, code: e.target.value })} /></td>
              <td><input className="inp" placeholder="Tên giai đoạn mới" aria-label="Tên giai đoạn mới" value={neu.name} data-testid="stage-new-name" onChange={(e) => setNeu({ ...neu, name: e.target.value })} /></td>
              <td className="small">Đang mở</td>
              <td><input className="inp num" style={{ width: 70 }} type="number" aria-label="Xác suất % — giai đoạn mới" value={neu.probability} onChange={(e) => setNeu({ ...neu, probability: Number(e.target.value) })} /></td>
              <td />
              <td><input className="inp num" style={{ width: 70 }} type="number" aria-label="Cảnh báo đứng yên (ngày) — giai đoạn mới" value={neu.stale_days} placeholder="—" onChange={(e) => setNeu({ ...neu, stale_days: e.target.value })} /></td>
              <td colSpan={3}>
                <button className="btn btn-sm" disabled={!neu.code.trim() || !neu.name.trim()} data-testid="stage-add"
                  onClick={() => run(async () => {
                    const sort = Math.max(0, ...rows.filter((x) => x.kind === 'open').map((x) => x.sort)) + 1;
                    await post(`/crm/pipelines/${pipe.id}/stages`, { code: neu.code, name: neu.name, probability: neu.probability, sort, color: null,
                      stale_days: neu.stale_days ? Number(neu.stale_days) : null, is_active: true });
                    setNeu({ code: '', name: '', probability: 20, stale_days: '' });
                  }, 'Đã thêm giai đoạn.')}><Plus size={13} /> Thêm giai đoạn</button>
              </td>
            </tr>
          )}
        </tbody>
      </table>
      <div className="muted small" style={{ marginTop: 8 }}>
        Mã giai đoạn không đổi sau khi tạo (cơ hội lưu theo mã). Hai giai đoạn kết thúc Thành công / Không thành có trong mọi quy trình — đổi tên được, không xoá.
        Giai đoạn đang có cơ hội: không xoá được (tắt để không chọn mới). "Cảnh báo đứng yên": cơ hội nằm ở giai đoạn quá số ngày này hiện cảnh báo trên bảng cơ hội.
      </div>
    </div>
  );
}

import { useEffect, useState } from 'react';
import { CheckCircle2, ExternalLink, Pencil, Plus, Trash2 } from 'lucide-react';
import { DateInput } from '../../components/inputs';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDate, fmtDateTime } from '../../lib/format';
import { can } from '../../lib/session';

/**
 * Văn bản pháp luật + soát tham số (205). Danh mục văn bản dùng chung mọi đơn vị (người dùng tự nhập / cập nhật — phần mềm không tự tải hay đánh giá hiệu lực văn bản).
 * Soát tham số: các giá trị theo quy định đang cố định trong phần mềm + mục tự thêm; gắn văn bản căn cứ, chu kỳ soát, đánh dấu đã soát.
 */
type Area = { code: string; label: string };
type Doc = { id: number; doc_no: string; title: string; doc_type: string; issuer: string | null; issued_on: string | null; effective_from: string | null;
  effective_to: string | null; status: string; replaced_by: number | null; replaced_by_no: string | null; url: string | null; summary: string | null; areas: string[];
  params: number; updated_at: string };
type Param = { code: string; area: string; label: string; value: string | null; used_in: string | null; basis: string | null; valid_until: string | null; built_in: boolean;
  document: { id: number; doc_no: string; title: string; status: string; effective_to: string | null; replaced_by_no: string | null } | null; review_months: number;
  reviewed_at: string | null; reviewed_by: string | null; next_review_on: string | null; note: string | null; issues: string[] };

const TYPES: Record<string, string> = { law: 'Luật', decree: 'Nghị định', circular: 'Thông tư', decision: 'Quyết định', resolution: 'Nghị quyết', dispatch: 'Công văn',
  standard: 'Chuẩn mực', other: 'Khác' };
const STATUS: Record<string, string> = { draft: 'Dự thảo', active: 'Còn hiệu lực', amended: 'Đã sửa đổi một phần', replaced: 'Bị thay thế', expired: 'Hết hiệu lực' };

export function LegalDocumentsScreen() {
  const [data, setData] = useState<{ items: Doc[]; areas: Area[] } | null>(null);
  const [q, setQ] = useState('');
  const [status, setStatus] = useState('');
  const [area, setArea] = useState('');
  const [edit, setEdit] = useState<Partial<Doc> | null>(null);
  const admin = can('sys.admin');
  const load = () => get<{ items: Doc[]; areas: Area[] }>('/legal/documents', { q: q || undefined, status: status || undefined, area: area || undefined })
    .then(setData, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); }, [status, area]); // eslint-disable-line react-hooks/exhaustive-deps
  const remove = async (d: Doc) => {
    if (!await confirmDialog(<>Xoá văn bản <b>{d.doc_no}</b>?</>, { danger: true, okText: 'Xoá' })) return;
    try { await del(`/legal/documents/${d.id}`); toast('Đã xoá.'); void load(); } catch (e) { toast(errorText(e), 'error'); }
  };
  const areaLabel = (c: string) => data?.areas.find((a) => a.code === c)?.label ?? c;
  return (
    <div className="page-pad">
      <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap', marginBottom: 8 }}>
        <h2 style={{ margin: 0 }}>Văn bản pháp luật</h2>
        <input className="inp" placeholder="Tìm số hiệu, trích yếu, tóm tắt…" value={q} onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && void load()}
          aria-label="Tìm văn bản" style={{ width: 260 }} />
        <select className="inp" style={{ width: 'auto' }} aria-label="Trạng thái" value={status} onChange={(e) => setStatus(e.target.value)}>
          <option value="">(Mọi trạng thái)</option>{Object.entries(STATUS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>
        <select className="inp" style={{ width: 'auto' }} aria-label="Lĩnh vực" value={area} onChange={(e) => setArea(e.target.value)}>
          <option value="">(Mọi lĩnh vực)</option>{data?.areas.map((a) => <option key={a.code} value={a.code}>{a.label}</option>)}</select>
        <button className="btn" onClick={() => void load()}>Tìm</button>
        {admin && <button className="btn btn-primary" style={{ marginLeft: 'auto' }} data-testid="lg-new"
          onClick={() => setEdit({ doc_type: 'circular', status: 'active', areas: [] })}><Plus size={14} /> Thêm văn bản</button>}
      </div>
      <div className="muted small" style={{ marginBottom: 8 }}>Danh mục do quản trị cập nhật để làm căn cứ soát tham số — phần mềm không tự tải văn bản hay tự xác định còn hiệu lực.</div>
      <table className="grid-table" data-testid="lg-docs">
        <thead><tr><th>Số hiệu</th><th>Loại</th><th>Trích yếu</th><th>Cơ quan ban hành</th><th>Hiệu lực</th><th>Trạng thái</th><th>Lĩnh vực</th><th className="r">Tham số</th><th /></tr></thead>
        <tbody>
          {data && data.items.length === 0 && <tr><td colSpan={9} className="muted c">Chưa có văn bản.</td></tr>}
          {data?.items.map((d) => (
            <tr key={d.id}>
              <td style={{ whiteSpace: 'nowrap' }}>{d.url ? <a href={d.url} target="_blank" rel="noreferrer noopener">{d.doc_no} <ExternalLink size={11} /></a> : d.doc_no}</td>
              <td>{TYPES[d.doc_type]}</td>
              <td>{d.title}{d.summary && <div className="muted small">{d.summary.length > 160 ? d.summary.slice(0, 160) + '…' : d.summary}</div>}</td>
              <td>{d.issuer}</td>
              <td style={{ whiteSpace: 'nowrap' }}>{d.effective_from ? fmtDate(d.effective_from) : ''}{d.effective_to ? ` – ${fmtDate(d.effective_to)}` : ''}</td>
              <td>{STATUS[d.status]}{d.replaced_by_no && <div className="muted small">thay bởi {d.replaced_by_no}</div>}</td>
              <td className="small">{d.areas.map(areaLabel).join(', ')}</td>
              <td className="r">{d.params || ''}</td>
              <td style={{ whiteSpace: 'nowrap' }}>{admin && <>
                <button className="icon-btn" aria-label={`Sửa ${d.doc_no}`} onClick={() => setEdit(d)}><Pencil size={14} /></button>
                <button className="icon-btn" aria-label={`Xoá ${d.doc_no}`} onClick={() => void remove(d)}><Trash2 size={14} /></button>
              </>}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {edit && data && <DocDialog doc={edit} areas={data.areas} docs={data.items} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); void load(); }} />}
    </div>
  );
}

function DocDialog({ doc, areas, docs, onClose, onSaved }: { doc: Partial<Doc>; areas: Area[]; docs: Doc[]; onClose: () => void; onSaved: () => void }) {
  const [d, setD] = useState(doc);
  const [saving, setSaving] = useState(false);
  const save = async () => {
    setSaving(true);
    try {
      const body = { doc_no: d.doc_no, title: d.title, doc_type: d.doc_type, issuer: d.issuer || null, issued_on: d.issued_on || null, effective_from: d.effective_from || null,
        effective_to: d.effective_to || null, status: d.status, replaced_by: d.replaced_by || null, url: d.url || null, summary: d.summary || null, areas: d.areas ?? [] };
      if (d.id) await put(`/legal/documents/${d.id}`, body); else await post('/legal/documents', body);
      toast('Đã lưu văn bản.');
      onSaved();
    } catch (e) { toast(errorText(e), 'error'); } finally { setSaving(false); }
  };
  const field = (label: string, el: React.ReactNode) => <><label>{label}</label>{el}</>;
  return (
    <Dialog title={d.id ? `Sửa văn bản ${doc.doc_no}` : 'Thêm văn bản'} onClose={onClose} width={760}
      footer={<><button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={saving} onClick={() => void save()} data-testid="lg-save">Lưu</button></>}>
      <div style={{ display: 'grid', gridTemplateColumns: '150px 1fr', gap: '6px 10px', alignItems: 'center' }}>
        {field('Số hiệu', <input className="inp" aria-label="Số hiệu" maxLength={60} value={d.doc_no ?? ''} onChange={(e) => setD({ ...d, doc_no: e.target.value })} placeholder="vd 91/2026/TT-BTC" />)}
        {field('Loại', <select className="inp" aria-label="Loại văn bản" value={d.doc_type} onChange={(e) => setD({ ...d, doc_type: e.target.value })}>
          {Object.entries(TYPES).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>)}
        {field('Trích yếu', <input className="inp" aria-label="Trích yếu" maxLength={300} value={d.title ?? ''} onChange={(e) => setD({ ...d, title: e.target.value })} />)}
        {field('Cơ quan ban hành', <input className="inp" aria-label="Cơ quan ban hành" maxLength={150} value={d.issuer ?? ''} onChange={(e) => setD({ ...d, issuer: e.target.value })} />)}
        {field('Ngày ban hành', <span style={{ width: 150 }}><DateInput value={d.issued_on?.slice(0, 10)} onChange={(v) => setD({ ...d, issued_on: v })} /></span>)}
        {field('Hiệu lực từ', <span style={{ width: 150 }}><DateInput value={d.effective_from?.slice(0, 10)} onChange={(v) => setD({ ...d, effective_from: v })} /></span>)}
        {field('Hết hiệu lực', <span style={{ width: 150 }}><DateInput value={d.effective_to?.slice(0, 10)} onChange={(v) => setD({ ...d, effective_to: v })} /></span>)}
        {field('Trạng thái', <select className="inp" aria-label="Trạng thái văn bản" value={d.status} onChange={(e) => setD({ ...d, status: e.target.value })}>
          {Object.entries(STATUS).map(([k, v]) => <option key={k} value={k}>{v}</option>)}</select>)}
        {field('Bị thay thế bởi', <select className="inp" aria-label="Văn bản thay thế" value={d.replaced_by ?? ''} onChange={(e) => setD({ ...d, replaced_by: e.target.value ? Number(e.target.value) : null })}>
          <option value="">(Không)</option>{docs.filter((x) => x.id !== d.id).map((x) => <option key={x.id} value={x.id}>{x.doc_no} — {x.title.slice(0, 60)}</option>)}</select>)}
        {field('Đường dẫn', <input className="inp" aria-label="Đường dẫn" maxLength={500} value={d.url ?? ''} onChange={(e) => setD({ ...d, url: e.target.value })} placeholder="https://…" />)}
        {field('Tóm tắt / điểm chính', <textarea className="inp" aria-label="Tóm tắt" rows={4} value={d.summary ?? ''} onChange={(e) => setD({ ...d, summary: e.target.value })} />)}
        {field('Lĩnh vực', <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10 }}>{areas.map((a) => <label key={a.code}><input type="checkbox" checked={d.areas?.includes(a.code) ?? false}
          onChange={(e) => setD({ ...d, areas: e.target.checked ? [...(d.areas ?? []), a.code] : (d.areas ?? []).filter((x) => x !== a.code) })} /> {a.label}</label>)}</div>)}
      </div>
    </Dialog>
  );
}

export function LegalParamsScreen() {
  const [data, setData] = useState<{ items: Param[]; areas: Area[]; today: string } | null>(null);
  const [docs, setDocs] = useState<Doc[]>([]);
  const [edit, setEdit] = useState<Param | null>(null);
  const [onlyIssues, setOnlyIssues] = useState(false);
  const load = () => get<{ items: Param[]; areas: Area[]; today: string }>('/legal/params').then(setData, (e) => toast(errorText(e), 'error'));
  useEffect(() => { void load(); get<{ items: Doc[] }>('/legal/documents').then((d) => setDocs(d.items), () => undefined); }, []);
  const review = async (p: Param) => {
    try { await post(`/legal/params/${encodeURIComponent(p.code)}/review`, {}); toast(`Đã đánh dấu soát "${p.label}".`); void load(); } catch (e) { toast(errorText(e), 'error'); }
  };
  const items = (data?.items ?? []).filter((p) => !onlyIssues || p.issues.length > 0);
  const issueCount = data?.items.filter((p) => p.issues.length).length ?? 0;
  const areaLabel = (c: string) => data?.areas.find((a) => a.code === c)?.label ?? c;
  return (
    <div className="page-pad">
      <div style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap', marginBottom: 8 }}>
        <h2 style={{ margin: 0 }}>Soát tham số theo quy định</h2>
        <span className={issueCount ? 'badge' : 'muted small'} data-testid="lp-count">{issueCount ? `${issueCount} tham số cần xem` : 'Không có tham số cần xem'}</span>
        <label><input type="checkbox" checked={onlyIssues} onChange={(e) => setOnlyIssues(e.target.checked)} /> Chỉ tham số cần xem</label>
        <button className="btn" style={{ marginLeft: 'auto' }} data-testid="lp-new"
          onClick={() => setEdit({ code: 'user.', area: 'other', label: '', value: '', used_in: null, basis: null, valid_until: null, built_in: false, document: null, review_months: 12,
            reviewed_at: null, reviewed_by: null, next_review_on: null, note: null, issues: [] })}><Plus size={14} /> Thêm mục tự theo dõi</button>
      </div>
      <div className="muted small" style={{ marginBottom: 8 }}>Giá trị "có sẵn" đọc trực tiếp từ phần mềm — khi văn bản thay đổi, cần cập nhật phiên bản phần mềm. Gắn văn bản căn cứ và soát định kỳ để
        không bỏ sót thay đổi quy định.</div>
      <table className="grid-table" data-testid="lp-table">
        <thead><tr><th>Lĩnh vực</th><th>Tham số</th><th>Giá trị trong phần mềm</th><th>Căn cứ</th><th>Soát gần nhất</th><th>Hạn soát</th><th>Cần xem</th><th /></tr></thead>
        <tbody>
          {items.map((p) => (
            <tr key={p.code} data-testid="lp-row">
              <td>{areaLabel(p.area)}</td>
              <td>{p.label}<div className="muted small">{p.code}{p.used_in ? ` · ${p.used_in}` : ''}</div></td>
              <td>{p.value}{!p.built_in && <div className="muted small">tự theo dõi</div>}</td>
              <td>{p.document ? <>{p.document.doc_no}<div className="muted small">{STATUS[p.document.status]}{p.document.replaced_by_no ? ` → ${p.document.replaced_by_no}` : ''}</div></>
                : <span className="muted">{p.basis ? `(ghi trong phần mềm: ${p.basis})` : '(chưa gắn)'}</span>}</td>
              <td>{p.reviewed_at ? <>{fmtDateTime(p.reviewed_at).slice(0, 10)}<div className="muted small">{p.reviewed_by}</div></> : ''}</td>
              <td>{p.next_review_on ? fmtDate(p.next_review_on) : ''}<div className="muted small">mỗi {p.review_months} tháng</div></td>
              <td className="small">{p.issues.map((i) => <div key={i}>• {i}</div>)}</td>
              <td style={{ whiteSpace: 'nowrap' }}>
                <button className="btn btn-sm" onClick={() => void review(p)} title="Đã đối chiếu với quy định hiện hành"><CheckCircle2 size={13} /> Đã soát</button>
                <button className="icon-btn" aria-label={`Sửa ${p.code}`} onClick={() => setEdit(p)}><Pencil size={14} /></button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {edit && data && <ParamDialog p={edit} areas={data.areas} docs={docs} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); void load(); }} />}
    </div>
  );
}

function ParamDialog({ p, areas, docs, onClose, onSaved }: { p: Param; areas: Area[]; docs: Doc[]; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState({ code: p.code, label: p.label, area: p.area, value: p.value ?? '', doc: p.document?.id ?? null as number | null, months: p.review_months, note: p.note ?? '' });
  const isNew = !p.built_in && !p.reviewed_at && !p.document && p.code === 'user.';
  const save = async () => {
    try {
      await put(`/legal/params/${encodeURIComponent(f.code.trim())}`, { label: f.label, area: f.area, current_value: f.value || null, legal_document_id: f.doc, review_months: f.months, note: f.note || null });
      toast('Đã lưu.');
      onSaved();
    } catch (e) { toast(errorText(e), 'error'); }
  };
  const remove = async () => {
    if (!await confirmDialog(p.built_in ? 'Bỏ thông tin soát của tham số này (về chưa soát, chưa gắn văn bản)?' : 'Xoá mục tự theo dõi này?', { danger: true, okText: 'Xoá' })) return;
    try { await del(`/legal/params/${encodeURIComponent(p.code)}`); toast('Đã xoá.'); onSaved(); } catch (e) { toast(errorText(e), 'error'); }
  };
  return (
    <Dialog title={p.built_in ? `Tham số: ${p.label}` : isNew ? 'Thêm mục tự theo dõi' : `Mục tự theo dõi: ${p.label}`} onClose={onClose} width={640}
      footer={<>
        {!isNew && (p.reviewed_at || p.document || !p.built_in) && <button className="btn" style={{ marginRight: 'auto' }} onClick={() => void remove()}><Trash2 size={13} /> Xoá</button>}
        <button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" onClick={() => void save()} data-testid="lp-save">Lưu</button></>}>
      <div style={{ display: 'grid', gridTemplateColumns: '150px 1fr', gap: '6px 10px', alignItems: 'center' }}>
        <label>Mã</label>
        {isNew ? <input className="inp" aria-label="Mã tham số" value={f.code} onChange={(e) => setF({ ...f, code: e.target.value.toLowerCase() })} placeholder="user.muc_luong_toi_thieu" />
          : <span>{p.code}</span>}
        {!p.built_in && <>
          <label>Tên</label><input className="inp" aria-label="Tên tham số" maxLength={200} value={f.label} onChange={(e) => setF({ ...f, label: e.target.value })} />
          <label>Lĩnh vực</label><select className="inp" aria-label="Lĩnh vực tham số" value={f.area} onChange={(e) => setF({ ...f, area: e.target.value })}>
            {areas.map((a) => <option key={a.code} value={a.code}>{a.label}</option>)}</select>
          <label>Giá trị đang áp dụng</label><input className="inp" aria-label="Giá trị" maxLength={300} value={f.value} onChange={(e) => setF({ ...f, value: e.target.value })} />
        </>}
        {p.built_in && <><label>Giá trị trong phần mềm</label><span>{p.value}</span></>}
        <label>Văn bản căn cứ</label>
        <select className="inp" aria-label="Văn bản căn cứ" value={f.doc ?? ''} onChange={(e) => setF({ ...f, doc: e.target.value ? Number(e.target.value) : null })}>
          <option value="">(Chưa gắn)</option>{docs.map((d) => <option key={d.id} value={d.id}>{d.doc_no} — {d.title.slice(0, 70)}</option>)}</select>
        <label>Chu kỳ soát (tháng)</label>
        <input className="inp" style={{ width: 80 }} aria-label="Chu kỳ soát" inputMode="numeric" value={f.months} onChange={(e) => setF({ ...f, months: Number(e.target.value.replace(/\D/g, '')) || 0 })} />
        <label>Ghi chú</label><textarea className="inp" aria-label="Ghi chú tham số" rows={3} value={f.note} onChange={(e) => setF({ ...f, note: e.target.value })} />
      </div>
    </Dialog>
  );
}

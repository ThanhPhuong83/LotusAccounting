import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { FilePlus2, Pencil, RefreshCw, Save, Search, Trash2, Upload } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put, upload } from '../../lib/api';
import { fmtDateTime, fmtMoney } from '../../lib/format';

type ConfigRow = {
  company_id: number | null; assistant_name: string | null; greeting: string | null; suggestions: string[]; instructions: string | null;
  disabled_tools: string[]; pinned_max_chars: number; updated_at: string; updated_by_name: string | null;
};
type ConfigData = {
  system: ConfigRow | null;
  companies: {
    id: number; code: string; name: string; row: ConfigRow | null;
    effective: { name: string; greeting: string; suggestions: string[]; disabled_tools: string[]; instructions: number; documents: number; pinned: number };
  }[];
  tools: { name: string; description: string }[];
  defaults: { name: string; greeting: string; suggestions: string[]; pinned_max_chars: number };
  limits: { name: number; greeting: number; suggestions: number; suggestion: number; instructions: number; pinned_max_chars: number };
};

/**
 * Cấu hình trợ lý (186): chung hệ thống + riêng từng đơn vị. Tên / lời chào / gợi ý của đơn vị thay chung (để trống = theo chung);
 * hướng dẫn đơn vị nối sau hướng dẫn chung; công cụ tắt = tắt ở chung hoặc ở đơn vị.
 */
export function AssistantConfigPanel() {
  const [d, setD] = useState<ConfigData | null>(null);
  const [scope, setScope] = useState(0);
  const load = useCallback(() => {
    get<ConfigData>('/admin/ai/assistant-config').then(setD).catch((e) => toast(errorText(e), 'error'));
  }, []);
  useEffect(load, [load]);
  if (!d) return null;
  const company = d.companies.find((c) => c.id === scope) ?? null;
  return (
    <div className="page-pad" style={{ display: 'grid', gridTemplateColumns: '300px 1fr', gap: 12, alignItems: 'start', maxWidth: 1400 }} data-testid="ai-config">
      <div className="card" style={{ padding: 0 }}>
        <table className="mini-table">
          <tbody>
            <tr style={{ cursor: 'pointer', background: scope === 0 ? 'var(--row-sel)' : undefined }} onClick={() => setScope(0)} data-testid="ai-config-scope-0">
              <td><b>Chung hệ thống</b><div className="muted small">{d.system ? `Đã cấu hình · ${fmtDateTime(d.system.updated_at)}` : 'Theo mặc định'}</div></td>
            </tr>
            {d.companies.map((c) => (
              <tr key={c.id} style={{ cursor: 'pointer', background: scope === c.id ? 'var(--row-sel)' : undefined }} onClick={() => setScope(c.id)} data-testid={`ai-config-scope-${c.code}`}>
                <td>{c.code} — {c.name}
                  <div className="muted small">{c.row ? <span className="badge badge-ok">Có cấu hình riêng</span> : 'Theo chung'} · {c.effective.name} · {c.effective.documents} tài liệu
                    {c.effective.disabled_tools.length > 0 ? ` · tắt ${c.effective.disabled_tools.length} công cụ` : ''}</div></td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <ConfigForm key={scope} d={d} scope={scope} company={company} onSaved={load} />
    </div>
  );
}

function ConfigForm({ d, scope, company, onSaved }: { d: ConfigData; scope: number; company: ConfigData['companies'][number] | null; onSaved: () => void }) {
  const row = scope === 0 ? d.system : company?.row ?? null;
  const sys = d.system;
  const [f, setF] = useState({
    assistant_name: row?.assistant_name ?? '', greeting: row?.greeting ?? '', suggestions: [...(row?.suggestions ?? []), '', '', '', '', '', ''].slice(0, d.limits.suggestions),
    instructions: row?.instructions ?? '', disabled_tools: row?.disabled_tools ?? [], pinned_max_chars: row?.pinned_max_chars ?? d.defaults.pinned_max_chars,
  });
  const [busy, setBusy] = useState(false);
  const set = (x: Partial<typeof f>) => setF({ ...f, ...x });
  // Giá trị kế thừa khi để trống: đơn vị → chung → mặc định; chung → mặc định.
  const inherit = {
    name: (scope !== 0 && sys?.assistant_name) || d.defaults.name,
    greeting: (scope !== 0 && sys?.greeting) || d.defaults.greeting,
    suggestions: (scope !== 0 && sys?.suggestions.length ? sys.suggestions : null) ?? d.defaults.suggestions,
  };
  const sysDisabled = new Set(scope !== 0 ? sys?.disabled_tools ?? [] : []);
  async function save() {
    setBusy(true);
    try {
      await put(`/admin/ai/assistant-config/${scope}`, { ...f, suggestions: f.suggestions.filter((s) => s.trim()), pinned_max_chars: scope === 0 ? f.pinned_max_chars : null });
      toast('Đã lưu cấu hình trợ lý — áp dụng từ câu hỏi tiếp theo.');
      onSaved();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  async function remove() {
    if (!(await confirmDialog(scope === 0 ? 'Xoá cấu hình chung — trợ lý về mặc định của phần mềm?' : `Xoá cấu hình riêng của ${company?.code} — đơn vị dùng cấu hình chung?`, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/admin/ai/assistant-config/${scope}`);
      toast('Đã xoá cấu hình.');
      onSaved();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  return (
    <div className="card" data-testid="ai-config-form">
      <div className="card-title">{scope === 0 ? 'Cấu hình chung hệ thống' : `Cấu hình riêng — ${company?.code} ${company?.name}`}
        <span style={{ display: 'flex', gap: 6 }}>
          {row && <button className="btn btn-sm" onClick={remove} data-testid="ai-config-delete"><Trash2 size={13} /> {scope === 0 ? 'Về mặc định' : 'Xoá cấu hình riêng'}</button>}
          <button className="btn btn-sm btn-primary" disabled={busy} onClick={save} data-testid="ai-config-save"><Save size={13} /> Lưu</button>
        </span>
      </div>
      <div className="muted small" style={{ marginBottom: 8 }}>
        {scope === 0 ? 'Áp dụng cho mọi đơn vị; đơn vị có cấu hình riêng thì tên / lời chào / gợi ý riêng thay cho chung, hướng dẫn riêng nối sau hướng dẫn chung, công cụ tắt ở đâu cũng tắt.'
          : 'Ô để trống dùng cấu hình chung. Hướng dẫn ở đây nối sau hướng dẫn chung. Công cụ đã tắt ở cấu hình chung không bật lại được ở đơn vị.'}
      </div>
      <div className="form-grid">
        <label className="fld"><span>Tên trợ lý (tối đa {d.limits.name} ký tự)</span>
          <input className="inp" maxLength={d.limits.name} value={f.assistant_name} placeholder={inherit.name} onChange={(e) => set({ assistant_name: e.target.value })} data-testid="ai-config-name" /></label>
        {scope === 0 && (
          <label className="fld"><span>Ký tự tối đa của tài liệu ghim (0–{fmtMoney(d.limits.pinned_max_chars)})</span>
            <input className="inp" type="number" value={f.pinned_max_chars} onChange={(e) => set({ pinned_max_chars: Number(e.target.value) })} data-testid="ai-config-pinned" />
            <span className="muted small">Tài liệu ghim gửi kèm mọi câu hỏi (tốn token mỗi lượt); vượt giới hạn thì tài liệu sau bị cắt / bỏ.</span></label>
        )}
        <label className="fld" style={{ gridColumn: '1 / -1' }}><span>Lời chào (tối đa {d.limits.greeting} ký tự)</span>
          <textarea className="inp" rows={2} maxLength={d.limits.greeting} value={f.greeting} placeholder={inherit.greeting} onChange={(e) => set({ greeting: e.target.value })} data-testid="ai-config-greeting" /></label>
        <div className="fld" style={{ gridColumn: '1 / -1' }}><span>Câu hỏi gợi ý (tối đa {d.limits.suggestions}, mỗi câu {d.limits.suggestion} ký tự; để trống hết = {scope === 0 ? 'mặc định' : 'theo chung'})</span>
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 6 }}>
            {f.suggestions.map((s, i) => (
              <input key={i} className="inp" maxLength={d.limits.suggestion} value={s} placeholder={inherit.suggestions[i] ?? ''} data-testid={`ai-config-sugg-${i}`}
                onChange={(e) => set({ suggestions: f.suggestions.map((x, j) => (j === i ? e.target.value : x)) })} />
            ))}
          </div>
        </div>
        <label className="fld" style={{ gridColumn: '1 / -1' }}>
          <span>Hướng dẫn thêm cho trợ lý ({f.instructions.length.toLocaleString('vi-VN')} / {d.limits.instructions.toLocaleString('vi-VN')} ký tự)</span>
          <textarea className="inp" rows={8} maxLength={d.limits.instructions} value={f.instructions} onChange={(e) => set({ instructions: e.target.value })} data-testid="ai-config-instructions"
            placeholder="VD: Gọi người dùng là anh / chị. Khi nói về công nợ, luôn nêu số ngày quá hạn. Doanh thu nội bộ tập đoàn hạch toán TK 5118." />
          <span className="muted small">Được đặt sau các quy tắc cố định của phần mềm (chỉ đọc số liệu, không bịa số, trả lời tiếng Việt…) và không ghi đè được các quy tắc đó.
            Áp dụng cho hỏi đáp số liệu.</span>
        </label>
        <div className="fld" style={{ gridColumn: '1 / -1' }}><span>Tắt công cụ tra cứu (trợ lý sẽ không dùng — kể cả với người có quyền)</span>
          <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(320px, 1fr))', gap: 4 }} data-testid="ai-config-tools">
            {d.tools.map((t) => {
              const fromSys = sysDisabled.has(t.name);
              return (
                <label key={t.name} className="fld-check" style={{ display: 'flex', gap: 6, alignItems: 'flex-start' }} title={t.description}>
                  <input type="checkbox" disabled={fromSys} checked={fromSys || f.disabled_tools.includes(t.name)} data-testid={`ai-config-tool-${t.name}`}
                    onChange={(e) => set({ disabled_tools: e.target.checked ? [...f.disabled_tools, t.name] : f.disabled_tools.filter((x) => x !== t.name) })} />
                  <span><code>{t.name}</code>{fromSys && <span className="muted small"> (tắt ở cấu hình chung)</span>}<br /><span className="muted small">{t.description}</span></span>
                </label>
              );
            })}
          </div>
        </div>
      </div>
      {row?.updated_at && <div className="muted small" style={{ marginTop: 8 }}>Cập nhật {fmtDateTime(row.updated_at)}{row.updated_by_name ? ` — ${row.updated_by_name}` : ''}</div>}
    </div>
  );
}

type Doc = {
  id: number; company_id: number | null; company_code: string | null; company_name: string | null; title: string; source_kind: string; file_name: string | null;
  pinned: boolean; is_active: boolean; chars: number; created_at: string; updated_at: string; updated_by_name: string | null;
};
type DocEdit = { id: number | null; company_id: number | null; title: string; content: string; source_kind: string; file_name: string | null; pinned: boolean; is_active: boolean; truncated?: boolean };
type SearchResult = {
  results: { doc_id: number; title: string; part: number; score: number; text: string }[];
  pinned: { documents: number; used: number; chars: number; max_chars: number; titles: string[]; left_out: string[] };
};
const KIND: Record<string, string> = { text: 'Nhập chữ', txt: 'Tệp .txt', md: 'Tệp .md', docx: 'Word', pdf: 'PDF' };

/** Kho kiến thức (186): tài liệu chung (mọi đơn vị) / riêng đơn vị; ghim = gửi kèm mọi câu hỏi, còn lại trợ lý tra bằng công cụ knowledge_search. */
export function KnowledgePanel() {
  const [rows, setRows] = useState<Doc[]>([]);
  const [companies, setCompanies] = useState<{ id: number; code: string; name: string }[]>([]);
  const [filter, setFilter] = useState('all');
  const [sel, setSel] = useState<Doc | null>(null);
  const [edit, setEdit] = useState<DocEdit | null>(null);
  const fileRef = useRef<HTMLInputElement>(null);
  const load = useCallback(() => {
    get<Doc[]>('/admin/ai/knowledge').then(setRows).catch((e) => toast(errorText(e), 'error'));
  }, []);
  useEffect(() => {
    load();
    get<ConfigData>('/admin/ai/assistant-config').then((d) => setCompanies(d.companies.map(({ id, code, name }) => ({ id, code, name })))).catch(() => undefined);
  }, [load]);
  const scopeOf = () => (filter === 'all' || filter === 'sys' ? null : Number(filter));
  async function openEdit(r: Doc) {
    try {
      const x = await get<DocEdit>(`/admin/ai/knowledge/${r.id}`);
      setEdit(x);
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  async function onFile(file: File | undefined) {
    if (!file) return;
    try {
      const x = await upload<{ title: string; content: string; source_kind: string; file_name: string; truncated: boolean }>('/admin/ai/knowledge/extract', file);
      setEdit({ id: null, company_id: scopeOf(), title: x.title, content: x.content, source_kind: x.source_kind, file_name: x.file_name, pinned: false, is_active: true, truncated: x.truncated });
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      if (fileRef.current) fileRef.current.value = '';
    }
  }
  async function remove() {
    if (!sel || !(await confirmDialog(<>Xoá tài liệu <b>{sel.title}</b>?</>, { danger: true, okText: 'Xoá' }))) return;
    try {
      await del(`/admin/ai/knowledge/${sel.id}`);
      setSel(null);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  const shown = rows.filter((r) => filter === 'all' || (filter === 'sys' ? r.company_id === null : r.company_id === Number(filter)));
  const cols = useMemo<Column<Doc>[]>(() => [
    { key: 'company_code', title: 'Phạm vi', width: 130, value: (r) => (r.company_code ? `${r.company_code}` : 'Chung hệ thống') },
    { key: 'title', title: 'Tài liệu', width: 300 },
    { key: 'source_kind', title: 'Nguồn', width: 200, value: (r) => KIND[r.source_kind] + (r.file_name ? ` — ${r.file_name}` : '') },
    { key: 'chars', title: 'Số ký tự', width: 100, align: 'right', value: (r) => fmtMoney(r.chars) },
    { key: 'pinned', title: 'Ghim', width: 70, value: (r) => (r.pinned ? 'Ghim' : '') },
    { key: 'is_active', title: 'Đang dùng', width: 90, value: (r) => (r.is_active ? 'Có' : 'Tắt'), cellClass: (r) => (r.is_active ? undefined : 'text-err') },
    { key: 'updated_at', title: 'Cập nhật', width: 140, value: (r) => fmtDateTime(r.updated_at) },
    { key: 'updated_by_name', title: 'Người cập nhật', width: 140 },
  ], []);
  return (
    <div className="split" data-testid="ai-knowledge">
      <div className="toolbar">
        <select className="inp" style={{ width: 240 }} value={filter} onChange={(e) => setFilter(e.target.value)} data-testid="kb-filter">
          <option value="all">Mọi tài liệu</option><option value="sys">Chung hệ thống</option>
          {companies.map((c) => <option key={c.id} value={c.id}>Riêng {c.code} — {c.name}</option>)}
        </select>
        <button className="btn btn-primary" onClick={() => setEdit({ id: null, company_id: scopeOf(), title: '', content: '', source_kind: 'text', file_name: null, pinned: false, is_active: true })}
          data-testid="kb-add"><FilePlus2 size={14} /> Nhập chữ</button>
        <button className="btn" onClick={() => fileRef.current?.click()} data-testid="kb-upload"><Upload size={14} /> Tải tệp (.txt, .md, .docx, .pdf)</button>
        <input ref={fileRef} type="file" accept=".txt,.md,.markdown,.docx,.pdf" style={{ display: 'none' }} onChange={(e) => onFile(e.target.files?.[0])} data-testid="kb-file" />
        <button className="btn" disabled={!sel} onClick={() => sel && openEdit(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!sel} onClick={remove}><Trash2 size={14} /> Xoá</button>
        <span className="grow" />
        <button className="icon-btn" onClick={load} title="Làm tươi"><RefreshCw size={16} /></button>
      </div>
      <div className="muted small" style={{ padding: '0 12px 6px' }}>
        Tài liệu chung dùng cho mọi đơn vị, tài liệu riêng chỉ cho đơn vị đó. <b>Ghim</b>: gửi kèm mọi câu hỏi (dùng cho tài liệu ngắn, quan trọng); không ghim: trợ lý tự tìm
        đoạn liên quan khi cần. Nội dung gửi đi được che như cài đặt Bảo vệ dữ liệu. PDF phải có lớp chữ (không đọc ảnh quét).
      </div>
      <div style={{ height: 300, display: 'flex', flexDirection: 'column' }}>
        <DataGrid rows={shown} columns={cols} rowKey={(r) => r.id} selectedKey={sel?.id} onSelect={setSel} onOpen={(r: Doc) => openEdit(r)}
          storageKey="ai-knowledge" exportName="Kho kien thuc AI" emptyText="Chưa có tài liệu" />
      </div>
      <KnowledgeSearch companies={companies} />
      {edit && <DocDialog doc={edit} companies={companies} onClose={() => setEdit(null)} onSaved={() => { setEdit(null); load(); }} />}
    </div>
  );
}

function DocDialog({ doc, companies, onClose, onSaved }: { doc: DocEdit; companies: { id: number; code: string; name: string }[]; onClose: () => void; onSaved: () => void }) {
  const [f, setF] = useState(doc);
  const [busy, setBusy] = useState(false);
  const set = (x: Partial<DocEdit>) => setF({ ...f, ...x });
  async function save() {
    setBusy(true);
    try {
      const body = { company_id: f.company_id, title: f.title, content: f.content, source_kind: f.source_kind, file_name: f.file_name, pinned: f.pinned, is_active: f.is_active };
      if (f.id) await put(`/admin/ai/knowledge/${f.id}`, body);
      else await post('/admin/ai/knowledge', body);
      toast('Đã lưu tài liệu.');
      onSaved();
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <Dialog title={f.id ? 'Sửa tài liệu' : 'Thêm tài liệu vào kho kiến thức'} onClose={onClose} width={900}
      footer={<><button className="btn" onClick={onClose}>Huỷ</button><button className="btn btn-primary" disabled={busy} onClick={save} data-testid="kb-save"><Save size={14} /> Lưu</button></>}>
      <div className="form-grid" data-testid="kb-form">
        {f.truncated && <div className="einv-bar warn" style={{ gridColumn: '1 / -1' }}>Tệp dài hơn 200.000 ký tự — chỉ lấy phần đầu. Nên tách thành nhiều tài liệu.</div>}
        <label className="fld"><span>Phạm vi</span>
          <select className="inp" value={f.company_id ?? ''} onChange={(e) => set({ company_id: e.target.value ? Number(e.target.value) : null })} data-testid="kb-scope">
            <option value="">Chung hệ thống (mọi đơn vị)</option>
            {companies.map((c) => <option key={c.id} value={c.id}>Riêng {c.code} — {c.name}</option>)}
          </select></label>
        <label className="fld"><span>Tên tài liệu (dùng để trích nguồn)</span>
          <input className="inp" maxLength={300} value={f.title} onChange={(e) => set({ title: e.target.value })} data-testid="kb-title" /></label>
        <label className="fld" style={{ gridColumn: '1 / -1' }}>
          <span>Nội dung ({f.content.length.toLocaleString('vi-VN')} / 200.000 ký tự){f.file_name ? ` — từ tệp ${f.file_name}` : ''}</span>
          <textarea className="inp" rows={16} value={f.content} onChange={(e) => set({ content: e.target.value })} data-testid="kb-content" style={{ fontFamily: 'inherit' }} />
          <span className="muted small">Xem lại chữ đọc từ tệp (bảng Word thành các ô ngăn bằng "|", PDF theo từng dòng) và sửa nếu cần trước khi lưu.</span>
        </label>
        <label className="fld-check"><input type="checkbox" checked={f.pinned} onChange={(e) => set({ pinned: e.target.checked })} data-testid="kb-pinned" /> Ghim — gửi kèm mọi câu hỏi</label>
        <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => set({ is_active: e.target.checked })} /> Đang dùng</label>
      </div>
    </Dialog>
  );
}

function KnowledgeSearch({ companies }: { companies: { id: number; code: string; name: string }[] }) {
  const [companyId, setCompanyId] = useState<number | null>(null);
  const [q, setQ] = useState('');
  const [r, setR] = useState<SearchResult | null>(null);
  useEffect(() => {
    if (companyId === null && companies.length) setCompanyId(companies[0].id);
  }, [companies, companyId]);
  async function run() {
    if (!companyId) return;
    try {
      setR(await post<SearchResult>('/admin/ai/knowledge/search', { company_id: companyId, query: q }));
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }
  return (
    <div className="page-pad" style={{ paddingTop: 8 }}>
      <div className="card" data-testid="kb-search">
        <div className="card-title">Thử tìm như trợ lý (đã che như khi gửi AI)</div>
        <div style={{ display: 'flex', gap: 8 }}>
          <select className="inp" style={{ width: 260 }} value={companyId ?? ''} onChange={(e) => setCompanyId(Number(e.target.value))}>
            {companies.map((c) => <option key={c.id} value={c.id}>{c.code} — {c.name}</option>)}
          </select>
          <input className="inp" style={{ flex: 1 }} value={q} onChange={(e) => setQ(e.target.value)} onKeyDown={(e) => { if (e.key === 'Enter') run(); }}
            placeholder="VD: định mức tiền phòng công tác" data-testid="kb-query" />
          <button className="btn" onClick={run} data-testid="kb-search-run"><Search size={14} /> Tìm</button>
        </div>
        {r && (
          <div style={{ marginTop: 8 }} data-testid="kb-search-result">
            <div className="muted small">Tài liệu ghim gửi kèm mọi câu hỏi: {r.pinned.used}/{r.pinned.documents} ({fmtMoney(r.pinned.chars)} / {fmtMoney(r.pinned.max_chars)} ký tự)
              {r.pinned.left_out.length > 0 && <span className="text-err"> — không đủ chỗ: {r.pinned.left_out.join(', ')}</span>}</div>
            {r.results.length === 0 ? <div className="muted" style={{ marginTop: 6 }}>Không có đoạn nào khớp ít nhất nửa số từ cần tìm.</div>
              : r.results.map((h, i) => (
                <div key={i} style={{ marginTop: 6, padding: 8, borderRadius: 6, background: 'var(--bg-soft, #f6f7f9)' }}>
                  <div className="small"><b>{h.title}</b> · đoạn {h.part} · điểm {h.score.toLocaleString('vi-VN')}</div>
                  <div style={{ whiteSpace: 'pre-wrap' }}>{h.text}</div>
                </div>
              ))}
          </div>
        )}
      </div>
    </div>
  );
}

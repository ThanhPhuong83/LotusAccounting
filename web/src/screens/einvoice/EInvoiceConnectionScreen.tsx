import { useEffect, useMemo, useState } from 'react';
import { CheckCircle2, Pencil, Plug, Plus, RefreshCw, Save, Star, Trash2 } from 'lucide-react';
import { DataGrid, type Column, type MenuItem } from '../../components/DataGrid';
import { Dialog, confirmDialog, toast } from '../../components/ui';
import { del, errorText, get, post, put } from '../../lib/api';
import { fmtDateTime } from '../../lib/format';
import { can } from '../../lib/session';

type Provider = { code: string; name: string; test_only: boolean; needs_provider_template?: boolean; needs_agreement?: boolean; api_url_hint?: string | null };
type Conn = {
  id: number; name: string; provider: string; provider_name: string; environment: string; api_url: string | null; username: string | null;
  secret_env: string | null; supplier_tax_code: string | null; timeout_seconds: number; is_default: boolean; is_active: boolean; note: string | null;
  series: number; issued: number; updated_at: string; secret_set: boolean;
};
type Form = {
  name: string; provider: string; environment: string; api_url: string; username: string; secret_env: string; supplier_tax_code: string;
  timeout_seconds: string; is_default: boolean; is_active: boolean; note: string;
};

const EMPTY: Form = {
  name: '', provider: 'sandbox', environment: 'test', api_url: '', username: '', secret_env: '', supplier_tax_code: '', timeout_seconds: '90',
  is_default: false, is_active: true, note: '',
};

/**
 * Kết nối nhà cung cấp hoá đơn điện tử (170): nhiều kết nối / đơn vị (nhiều nhà cung cấp, tài khoản chi nhánh, thử / chính thức), một kết nối mặc định;
 * ký hiệu hoá đơn chọn kết nối riêng ở danh mục Mẫu số, ký hiệu. Mật khẩu đặt trong biến môi trường trên máy chủ, ở đây chỉ ghi tên biến.
 */
export function EInvoiceConnectionScreen() {
  const [rows, setRows] = useState<Conn[]>([]);
  const [providers, setProviders] = useState<Provider[]>([]);
  const [sel, setSel] = useState<Conn | null>(null);
  const [edit, setEdit] = useState<{ id: number | null; form: Form } | null>(null);
  const [loading, setLoading] = useState(false);
  const admin = can('sys.admin');

  const load = async () => {
    setLoading(true);
    try {
      const r = await get<Conn[]>('/einvoice/connections');
      setRows(r);
      setSel((s) => (s ? r.find((x) => x.id === s.id) ?? null : null));
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setLoading(false);
    }
  };
  useEffect(() => {
    load();
    get<Provider[]>('/einvoice/providers').then(setProviders, () => undefined);
  }, []);

  const open = (c: Conn | null) => setEdit({
    id: c?.id ?? null,
    form: c ? {
      name: c.name, provider: c.provider, environment: c.environment, api_url: c.api_url ?? '', username: c.username ?? '', secret_env: c.secret_env ?? '',
      supplier_tax_code: c.supplier_tax_code ?? '', timeout_seconds: String(c.timeout_seconds), is_default: c.is_default, is_active: c.is_active, note: c.note ?? '',
    } : { ...EMPTY, is_default: rows.length === 0 },
  });

  async function test(c: Conn) {
    try {
      const r = await post<{ message: string }>(`/einvoice/connections/${c.id}/test`);
      toast(`${c.name}: ${r.message}`);
    } catch (e) {
      toast(`${c.name}: ${errorText(e)}`, 'error');
    }
  }

  async function makeDefault(c: Conn) {
    try {
      await put(`/einvoice/connections/${c.id}`, { ...c, is_default: true });
      toast(`Đã đặt "${c.name}" làm kết nối mặc định.`);
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  async function remove(c: Conn) {
    if (!(await confirmDialog(<>Xoá kết nối <b>{c.name}</b>?</>, { okText: 'Xoá', danger: true }))) return;
    try {
      await del(`/einvoice/connections/${c.id}`);
      toast('Đã xoá kết nối.');
      load();
    } catch (e) {
      toast(errorText(e), 'error');
    }
  }

  const columns = useMemo<Column<Conn>[]>(() => [
    { key: 'name', title: 'Tên kết nối', width: 180, render: (r) => <>{r.is_default && <Star size={12} className="text-warn" />} {r.name}</> },
    { key: 'provider_name', title: 'Nhà cung cấp', width: 260 },
    { key: 'environment', title: 'Môi trường', width: 96, value: (r) => (r.environment === 'production' ? 'Chính thức' : 'Thử nghiệm') },
    { key: 'supplier_tax_code', title: 'MST phát hành', width: 120, value: (r) => r.supplier_tax_code ?? '(MST đơn vị)' },
    { key: 'username', title: 'Tài khoản', width: 150 },
    { key: 'secret_env', title: 'Biến mật khẩu', width: 150, value: (r) => (r.secret_env ? `${r.secret_env}${r.secret_set ? '' : ' (chưa đặt)'}` : ''),
      cellClass: (r) => (r.secret_env && !r.secret_set ? 'text-err' : undefined) },
    { key: 'api_url', title: 'Địa chỉ API', width: 280 },
    { key: 'series', title: 'Ký hiệu dùng', type: 'number', width: 90 },
    { key: 'issued', title: 'HĐ đã cấp số', type: 'number', width: 96 },
    { key: 'is_active', title: 'Đang dùng', type: 'bool', width: 80 },
    { key: 'updated_at', title: 'Sửa lần cuối', width: 130, value: (r) => fmtDateTime(r.updated_at) },
  ], []);

  const menu = (r: Conn): MenuItem[] => [
    { label: 'Sửa…', icon: <Pencil size={14} />, onClick: () => open(r), disabled: !admin },
    { label: 'Thử kết nối', icon: <Plug size={14} />, onClick: () => test(r), disabled: !admin },
    { label: 'Đặt làm mặc định', icon: <Star size={14} />, onClick: () => makeDefault(r), disabled: !admin || r.is_default || !r.is_active },
    'sep',
    { label: 'Xoá', icon: <Trash2 size={14} />, onClick: () => remove(r), disabled: !admin || r.is_default, danger: true },
  ];

  return (
    <div className="split">
      <div className="toolbar">
        <button className="btn btn-primary" disabled={!admin} onClick={() => open(null)}><Plus size={14} /> Thêm kết nối</button>
        <button className="btn" disabled={!admin || !sel} onClick={() => sel && open(sel)}><Pencil size={14} /> Sửa</button>
        <button className="btn" disabled={!admin || !sel} onClick={() => sel && test(sel)}><Plug size={14} /> Thử kết nối</button>
        <button className="btn" disabled={!admin || !sel || sel.is_default || !sel.is_active} onClick={() => sel && makeDefault(sel)}><Star size={14} /> Đặt mặc định</button>
        <button className="btn" disabled={!admin || !sel || sel.is_default} onClick={() => sel && remove(sel)}><Trash2 size={14} /> Xoá</button>
        <span className="toolbar-sep" />
        <button className="btn" onClick={() => (window.location.hash = '#/sales/einvoice-series')}>Mẫu số, ký hiệu</button>
        <button className="btn" onClick={load}><RefreshCw size={14} /> Tải lại</button>
      </div>
      <div className="einv-bar">
        <span>Mỗi ký hiệu hoá đơn phát hành qua một kết nối (chọn ở <a className="link" href="#/sales/einvoice-series">Mẫu số, ký hiệu hoá đơn</a>; trống = kết nối mặc định).
          Nhà cung cấp ký số hoá đơn bằng chứng thư số đã đăng ký với họ (HSM) và truyền cơ quan thuế.</span>
      </div>
      <div className="split-fill">
        <DataGrid rows={rows} columns={columns} rowKey={(r) => r.id} loading={loading} selectedKey={sel?.id ?? null} onSelect={setSel}
          onOpen={(r) => admin && open(r)} rowMenu={menu} storageKey="einvoice-connections" exportName="Ket noi hoa don dien tu"
          emptyText="Chưa có kết nối — thêm kết nối nhà cung cấp hoá đơn điện tử" />
      </div>
      {edit && <ConnDialog id={edit.id} initial={edit.form} providers={providers} onClose={() => setEdit(null)}
        onDone={() => { setEdit(null); load(); }} />}
    </div>
  );
}

function ConnDialog({ id, initial, providers, onClose, onDone }: {
  id: number | null; initial: Form; providers: Provider[]; onClose: () => void; onDone: () => void;
}) {
  const [f, setF] = useState<Form>(initial);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const set = (p: Partial<Form>) => setF({ ...f, ...p });
  const prov = providers.find((p) => p.code === f.provider);
  const real = !!prov && !prov.test_only && prov.code !== 'none';

  async function save() {
    setErr('');
    setBusy(true);
    try {
      const body = {
        ...f, api_url: f.api_url.trim() || null, username: f.username.trim() || null, secret_env: f.secret_env.trim() || null,
        supplier_tax_code: f.supplier_tax_code.trim() || null, timeout_seconds: Number(f.timeout_seconds) || null, note: f.note.trim() || null,
      };
      if (id) await put(`/einvoice/connections/${id}`, body);
      else await post('/einvoice/connections', body);
      toast('Đã lưu kết nối.');
      onDone();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog title={id ? 'Sửa kết nối nhà cung cấp' : 'Thêm kết nối nhà cung cấp'} onClose={onClose} width={680}
      footer={<>
        {err ? <div className="form-error grow">{err}</div> : <span className="grow" />}
        <button className="btn" onClick={onClose}>Đóng</button>
        <button className="btn btn-primary" disabled={busy} onClick={save}><Save size={14} /> Lưu</button>
      </>}>
      <div className="form-grid two">
        <label className="fld"><span>Tên kết nối <i className="req">*</i></span>
          <input className="inp" maxLength={100} value={f.name} onChange={(e) => set({ name: e.target.value })} placeholder="VD: Viettel — trụ sở chính" autoFocus data-testid="conn-name" /></label>
        <label className="fld">Nhà cung cấp
          <select className="inp" value={f.provider} data-testid="conn-provider"
            onChange={(e) => set({ provider: e.target.value, environment: providers.find((p) => p.code === e.target.value)?.test_only ? 'test' : f.environment })}>
            {providers.map((p) => <option key={p.code} value={p.code}>{p.name}</option>)}
          </select></label>
        <label className="fld">Môi trường
          <select className="inp" value={f.environment} onChange={(e) => set({ environment: e.target.value })} disabled={prov?.test_only}>
            <option value="test">Thử nghiệm</option>
            <option value="production">Chính thức</option>
          </select></label>
        <label className="fld">MST đơn vị / chi nhánh phát hành
          <input className="inp mono" maxLength={14} value={f.supplier_tax_code} onChange={(e) => set({ supplier_tax_code: e.target.value })} placeholder="Trống = MST đơn vị" /></label>
        <label className="fld span2"><span>Địa chỉ API {real && <i className="req">*</i>}</span>
          <input className="inp" value={f.api_url} onChange={(e) => set({ api_url: e.target.value })} placeholder={prov?.api_url_hint ?? 'https://…'} disabled={!real}
            data-testid="conn-url" /></label>
        <label className="fld"><span>Tài khoản {real && <i className="req">*</i>}</span>
          <input className="inp" value={f.username} onChange={(e) => set({ username: e.target.value })} autoComplete="off" disabled={!real} data-testid="conn-user" /></label>
        <label className="fld"><span>Tên biến môi trường chứa mật khẩu {real && <i className="req">*</i>}</span>
          <input className="inp mono" value={f.secret_env} onChange={(e) => set({ secret_env: e.target.value })} placeholder="EINVOICE_VIETTEL_PASSWORD" disabled={!real}
            data-testid="conn-secret" /></label>
        <label className="fld">Thời gian chờ (giây)
          <input className="inp" type="number" min={10} max={600} value={f.timeout_seconds} onChange={(e) => set({ timeout_seconds: e.target.value })} /></label>
        <span />
        <label className="fld-check"><input type="checkbox" checked={f.is_default} onChange={(e) => set({ is_default: e.target.checked })} /> Kết nối mặc định</label>
        <label className="fld-check"><input type="checkbox" checked={f.is_active} onChange={(e) => set({ is_active: e.target.checked })} /> Đang dùng</label>
        <label className="fld span2">Ghi chú
          <input className="inp" maxLength={500} value={f.note} onChange={(e) => set({ note: e.target.value })} /></label>
      </div>
      <ul className="einv-help small muted">
        <li>Mật khẩu không lưu trong phần mềm: quản trị máy chủ đặt biến môi trường (VD <span className="mono">EINVOICE_VIETTEL_PASSWORD</span>) rồi khởi động lại dịch vụ.</li>
        {prov?.code === 'viettel' && <>
          <li>Viettel: địa chỉ API theo tài liệu tích hợp của Viettel{prov.api_url_hint ? <> (bản chính thức: <span className="mono">{prov.api_url_hint}</span>)</> : null};
            môi trường thử dùng địa chỉ / tài khoản thử Viettel cấp. Đăng nhập trang Viettel cho phép IP máy chủ gọi API.</li>
          <li>Khai trên trang Viettel: mẫu hoá đơn, ký hiệu, chứng thư số (HSM); bật "Cho phép ngày lập hoá đơn khác ngày hiện tại" nếu phát hành lùi ngày.
            Ở danh mục ký hiệu nhập <b>mã mẫu</b> đúng như trên trang Viettel.</li>
          <li>Thay thế / điều chỉnh / huỷ cần văn bản thoả thuận (tên, ngày) — nhập khi phát hành / huỷ.</li>
        </>}
        {prov?.test_only && <li>Giả lập: cấp số, mã tra cứu giả — không gửi cơ quan thuế, chỉ để thử quy trình.</li>}
        <li><CheckCircle2 size={12} /> Lưu xong bấm <b>Thử kết nối</b> để kiểm tra đăng nhập nhà cung cấp.</li>
      </ul>
    </Dialog>
  );
}

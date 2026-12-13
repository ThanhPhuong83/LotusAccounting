import { useEffect, useMemo, useState } from 'react';
import { CheckCircle2, Download, FileSpreadsheet, RefreshCw, ShieldCheck, Upload, XCircle } from 'lucide-react';
import { DataGrid, type Column } from '../../components/DataGrid';
import { toast } from '../../components/ui';
import { download, errorText, get, upload } from '../../lib/api';
import { invalidate } from '../../lib/catalog';
import { fmtDate, fmtMoney } from '../../lib/format';
import { can } from '../../lib/session';
import { ImportHistoryButton } from '../../components/ImportHistory';

type Kind = { code: string; title: string; description: string; can_replace: boolean; columns: { title: string; required: boolean; hint: string | null }[] };
type RowResult = { row: number; key: string; action: 'create' | 'update' | 'skip' | 'error'; message: string | null };
type Result = { kind: string; applied: boolean; replace: boolean; total: number; created: number; updated: number; errors: number; rows: RowResult[] };
type Check = {
  start_date: string; debit: number; credit: number; balanced: boolean; opening_rows: number;
  stock: { account: string; account_name: string | null; stock_value: number; gl_value: number; matched: boolean }[];
  assets: { account: string; account_name: string | null; assets: number; asset_value: number; gl_value: number; matched: boolean }[];
  wip: { account: string; objects: number; declared: number; balance: number; matched: boolean }[];
  partners: number; items: number; warehouses: number; bank_accounts: number; stock_rows: number;
};

const ACTION: Record<RowResult['action'], { label: string; cls: string }> = {
  create: { label: 'Thêm mới', cls: 'badge-ok' },
  update: { label: 'Cập nhật', cls: 'badge-info' },
  skip: { label: 'Bỏ qua', cls: '' },
  error: { label: 'Lỗi', cls: 'badge-err' },
};

/** Nhập dữ liệu ban đầu từ Excel: tải mẫu → chọn tệp → kiểm tra (xem trước từng dòng) → nhập (chỉ khi không có lỗi). */
export function ImportScreen({ initial = 'partners' }: { initial?: string }) {
  const [kinds, setKinds] = useState<Kind[]>([]);
  const [sel, setSel] = useState<string>(initial);
  const [file, setFile] = useState<File | null>(null);
  const [replace, setReplace] = useState(false);
  const [result, setResult] = useState<Result | null>(null);
  const [busy, setBusy] = useState(false);
  const [check, setCheck] = useState<Check | null>(null);
  const canEdit = can('cat.edit');

  const loadCheck = () => get<Check>('/import/opening-check').then(setCheck, (e) => toast(errorText(e), 'error'));
  useEffect(() => {
    get<Kind[]>('/import/kinds').then(setKinds, (e) => toast(errorText(e), 'error'));
    loadCheck();
  }, []);

  const kind = kinds.find((k) => k.code === sel);
  const pick = (code: string) => {
    setSel(code);
    setFile(null);
    setResult(null);
    setReplace(false);
  };

  async function run(apply: boolean) {
    if (!file) return;
    setBusy(true);
    try {
      const r = await upload<Result>(`/import/${sel}?apply=${apply}&replace=${replace}`, file);
      setResult(r);
      if (r.applied) {
        toast(`Đã nhập ${r.created} dòng mới, cập nhật ${r.updated} dòng.`);
        invalidate();
        loadCheck();
      } else if (apply && r.errors > 0) toast(`Có ${r.errors} dòng lỗi — chưa ghi dòng nào.`, 'error');
    } catch (e) {
      toast(errorText(e), 'error');
    } finally {
      setBusy(false);
    }
  }

  const checked = !!result && !result.applied && result.errors === 0;
  const columns = useMemo<Column<RowResult>[]>(() => [
    { key: 'row', title: 'Dòng Excel', width: 90, align: 'right', value: (r) => (r.row ? r.row : '') },
    { key: 'key', title: 'Mã / khoá', width: 220 },
    { key: 'action', title: 'Kết quả', width: 110, value: (r) => ACTION[r.action].label, render: (r) => <span className={'badge ' + ACTION[r.action].cls}>{ACTION[r.action].label}</span> },
    { key: 'message', title: 'Ghi chú', width: 560, cellClass: (r) => (r.action === 'error' ? 'text-err' : undefined) },
  ], []);

  return (
    <div className="split">
      <div className="import-layout">
        <div className="card import-kinds">
          <div className="card-title"><FileSpreadsheet size={16} /> Thứ tự nên nhập</div>
          <ol className="import-steps">
            {kinds.map((k) => (
              <li key={k.code} className={k.code === sel ? 'on' : ''} onClick={() => pick(k.code)}>
                <b>{k.title}</b>
                <span className="muted small">{k.description}</span>
              </li>
            ))}
          </ol>
        </div>
        <div className="import-main">
          {kind && (
            <div className="card">
              <div className="card-title">{kind.title}</div>
              <div className="muted small">{kind.description} Cột bắt buộc: {kind.columns.filter((c) => c.required).map((c) => c.title).join(', ')}.</div>
              <div className="row-inline import-actions">
                <button className="btn" onClick={() => download(`/import/${sel}/template`, `Mau_nhap_${sel}.xlsx`).catch((e) => toast(errorText(e), 'error'))}>
                  <Download size={14} /> Tải tệp mẫu
                </button>
                <ImportHistoryButton source="import:*" title="Lịch sử nhập danh mục / số dư của tôi" />
                <label className="btn">
                  <Upload size={14} /> {file ? file.name : 'Chọn tệp Excel…'}
                  <input type="file" accept=".xlsx" hidden onChange={(e) => { setFile(e.target.files?.[0] ?? null); setResult(null); e.target.value = ''; }} />
                </label>
                {kind.can_replace && (
                  <label className="tb-field fld-check" title="Xoá toàn bộ số đã nhập trước đó rồi nhập lại theo tệp">
                    <input type="checkbox" checked={replace} onChange={(e) => { setReplace(e.target.checked); setResult(null); }} /> Thay toàn bộ số đã có
                  </label>
                )}
                <span className="toolbar-sep" />
                <button className="btn" disabled={!file || busy || !canEdit} onClick={() => run(false)}><ShieldCheck size={14} /> Kiểm tra</button>
                <button className="btn btn-primary" disabled={!file || busy || !canEdit || !checked} onClick={() => run(true)}
                  title={checked ? '' : 'Bấm Kiểm tra trước; chỉ nhập khi không còn dòng lỗi'}>
                  <CheckCircle2 size={14} /> {busy ? 'Đang xử lý…' : 'Nhập vào phần mềm'}
                </button>
              </div>
              {result && (
                <div className={'check-strip ' + (result.errors ? 'err' : 'ok')}>
                  {result.errors ? <XCircle size={14} /> : <CheckCircle2 size={14} />}
                  {result.applied ? 'Đã nhập' : 'Kiểm tra'}: {result.total} dòng · {result.created} thêm mới · {result.updated} cập nhật
                  {result.errors > 0 ? ` · ${result.errors} lỗi — sửa tệp rồi kiểm tra lại (chưa ghi dòng nào)` : result.applied ? '' : ' · không có lỗi, bấm Nhập để ghi'}
                  {result.replace && ' · thay toàn bộ số đã có'}
                </div>
              )}
            </div>
          )}
          <div className="split-fill import-grid">
            <DataGrid rows={result?.rows ?? []} columns={columns} rowKey={(r) => `${r.row}-${r.key}-${r.action}`} storageKey="import-result"
              exportName="Ket qua nhap" emptyText="Chọn tệp rồi bấm Kiểm tra để xem trước từng dòng" />
          </div>
        </div>
        <div className="card import-check">
          <div className="card-title">Đối chiếu số dư đầu kỳ <button className="icon-btn" title="Tải lại" onClick={loadCheck}><RefreshCw size={13} /></button></div>
          {check && (
            <>
              <div className="muted small">Ngày bắt đầu dùng phần mềm: {fmtDate(check.start_date)}</div>
              <table className="plain-table">
                <tbody>
                  <tr><td>Tổng dư Nợ đầu kỳ</td><td className="r">{fmtMoney(check.debit)}</td></tr>
                  <tr><td>Tổng dư Có đầu kỳ</td><td className="r">{fmtMoney(check.credit)}</td></tr>
                  <tr className="b"><td>Chênh lệch</td><td className={'r ' + (check.balanced ? 'text-ok' : 'text-err')}>{fmtMoney(check.debit - check.credit)}</td></tr>
                </tbody>
              </table>
              <div className={'check-strip ' + (check.balanced ? 'ok' : 'err')}>
                {check.balanced ? <CheckCircle2 size={14} /> : <XCircle size={14} />}
                {check.balanced ? 'Tổng dư Nợ = tổng dư Có' : 'Tổng dư Nợ khác tổng dư Có — kiểm tra lại số dư đầu kỳ'}
              </div>
              <div className="section-title">Tồn kho ↔ số dư TK hàng tồn kho</div>
              <table className="plain-table">
                <thead><tr><th>TK</th><th className="r">Theo tồn kho</th><th className="r">Theo số dư</th></tr></thead>
                <tbody>
                  {check.stock.map((s) => (
                    <tr key={s.account} className={s.matched ? undefined : 'text-err'}>
                      <td title={s.account_name ?? ''}>{s.account}</td><td className="r">{fmtMoney(s.stock_value)}</td><td className="r">{fmtMoney(s.gl_value)}</td>
                    </tr>
                  ))}
                  {check.stock.length === 0 && <tr><td colSpan={3} className="muted c">Chưa có tồn kho / số dư TK hàng.</td></tr>}
                </tbody>
              </table>
              <div className="section-title">TSCĐ, CCDC ↔ số dư TK 211, 212, 213, 214, 242</div>
              <table className="plain-table">
                <thead><tr><th>TK</th><th className="r">Theo danh mục tài sản</th><th className="r">Theo số dư</th></tr></thead>
                <tbody>
                  {check.assets.map((s) => (
                    <tr key={s.account} className={s.matched ? undefined : 'text-err'}>
                      <td title={`${s.account_name ?? ''}${s.assets ? ` — ${s.assets} tài sản` : ''}`}>{s.account}</td>
                      <td className="r">{fmtMoney(s.asset_value)}</td><td className="r">{fmtMoney(s.gl_value)}</td>
                    </tr>
                  ))}
                  {check.assets.length === 0 && <tr><td colSpan={3} className="muted c">Chưa có tài sản đầu kỳ / số dư TK tài sản.</td></tr>}
                </tbody>
              </table>
              {check.wip.length > 0 && (
                <>
                  <div className="section-title">Dở dang đầu kỳ theo đối tượng ↔ số dư TK 154</div>
                  <table className="plain-table">
                    <thead><tr><th>TK</th><th className="r">Đã khai theo đối tượng</th><th className="r">Theo số dư</th></tr></thead>
                    <tbody>
                      {check.wip.map((w) => (
                        <tr key={w.account} className={w.matched ? undefined : 'text-err'}>
                          <td title={`${w.objects} dòng khai báo`}>{w.account}</td><td className="r">{fmtMoney(w.declared)}</td><td className="r">{fmtMoney(w.balance)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </>
              )}
              <div className="muted small">Tài sản bắt đầu trước ngày dùng phần mềm: TK nguyên giá dư Nợ = nguyên giá; TK hao mòn dư Có = hao mòn đầu kỳ
                (CCDC: 242 = giá trị − đã phân bổ). Số âm = dư Có.</div>
              <div className="muted small">
                Đã có: {check.partners} đối tượng · {check.items} mặt hàng · {check.warehouses} kho · {check.bank_accounts} TK ngân hàng ·
                {' '}{check.opening_rows} dòng số dư · {check.stock_rows} dòng tồn kho.
              </div>
            </>
          )}
        </div>
      </div>
    </div>
  );
}

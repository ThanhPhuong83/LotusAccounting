import { useEffect, useState } from 'react';
import { BookOpen, Mail, Phone, Save } from 'lucide-react';
import { toast } from '../../components/ui';
import { errorText, put } from '../../lib/api';
import { getSession } from '../../lib/session';
import { supportChanged, useSupport } from '../../lib/support';

type Form = { hotline: string; hotline_note: string; support_email: string; guide_url: string; guide_label: string };

/**
 * Thông tin hỗ trợ dùng chung mọi đơn vị: hotline (bấm để gọi) và trang hướng dẫn sử dụng — hiện ở thanh trạng thái cuối màn hình và trang đăng nhập.
 * Chỉ quản trị hệ thống sửa được.
 */
export function SupportSettingsScreen() {
  const info = useSupport();
  const [f, setF] = useState<Form>({ hotline: '', hotline_note: '', support_email: '', guide_url: '', guide_label: '' });
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const admin = !!getSession()?.user.is_admin;
  useEffect(() => {
    if (info) setF({ hotline: info.hotline ?? '', hotline_note: info.hotline_note ?? '', support_email: info.support_email ?? '', guide_url: info.guide_url ?? '', guide_label: info.guide_label ?? '' });
  }, [info]);
  const set = (p: Partial<Form>) => setF((x) => ({ ...x, ...p }));

  async function save() {
    setBusy(true);
    setErr('');
    try {
      await put('/support', { hotline: f.hotline || null, hotline_note: f.hotline_note || null, support_email: f.support_email.trim() || null,
        guide_url: f.guide_url || null, guide_label: f.guide_label || null });
      supportChanged();
      toast('Đã lưu thông tin hỗ trợ.');
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="page-pad">
      <div className="card" style={{ maxWidth: 760 }}>
        <div className="card-title">Thông tin hỗ trợ (hotline, email, hướng dẫn sử dụng)</div>
        <p className="muted small">Dùng chung cho mọi đơn vị; hiện ở thanh trạng thái cuối màn hình và trang đăng nhập (để người không đăng nhập được vẫn gọi hỗ trợ).
          Để trống thì không hiện.</p>
        <div className="form-grid two">
          <label className="fld"><span><Phone size={12} /> Hotline</span>
            <input className="inp" value={f.hotline} maxLength={30} disabled={!admin} placeholder="VD: 1900 1234 hoặc 024 3999 8888"
              onChange={(e) => set({ hotline: e.target.value })} data-testid="sup-hotline" /></label>
          <label className="fld"><span>Ghi chú giờ hỗ trợ</span>
            <input className="inp" value={f.hotline_note} maxLength={100} disabled={!admin} placeholder="VD: 8h–17h30, thứ 2 – thứ 6"
              onChange={(e) => set({ hotline_note: e.target.value })} /></label>
          <label className="fld span2"><span><Mail size={12} /> Email hỗ trợ</span>
            <input className="inp" type="email" value={f.support_email} maxLength={150} disabled={!admin} placeholder="VD: hotro@congty.vn"
              onChange={(e) => set({ support_email: e.target.value })} data-testid="sup-email" /></label>
          <label className="fld"><span><BookOpen size={12} /> Link hướng dẫn sử dụng</span>
            <input className="inp" value={f.guide_url} maxLength={500} disabled={!admin} placeholder="https://…"
              onChange={(e) => set({ guide_url: e.target.value })} data-testid="sup-guide" /></label>
          <label className="fld"><span>Tên hiển thị của link</span>
            <input className="inp" value={f.guide_label} maxLength={100} disabled={!admin} placeholder="Hướng dẫn sử dụng"
              onChange={(e) => set({ guide_label: e.target.value })} /></label>
        </div>
        {!admin && <p className="muted small">Chỉ tài khoản quản trị hệ thống sửa được mục này.</p>}
        {err && <div className="form-error">{err}</div>}
        <div style={{ marginTop: 10 }}>
          <button className="btn btn-primary" disabled={busy || !admin} onClick={save}><Save size={14} /> Lưu</button>
        </div>
      </div>
    </div>
  );
}

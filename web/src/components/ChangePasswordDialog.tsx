import { useState } from 'react';
import { errorText, post } from '../lib/api';
import { Dialog, toast } from './ui';

export function ChangePasswordDialog({ onClose }: { onClose: () => void }) {
  const [cur, setCur] = useState('');
  const [next, setNext] = useState('');
  const [again, setAgain] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);

  async function save() {
    if (next !== again) return setErr('Mật khẩu nhập lại không khớp.');
    setBusy(true);
    setErr('');
    try {
      await post('/auth/change-password', { current_password: cur, new_password: next });
      toast('Đã đổi mật khẩu.');
      onClose();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Dialog
      title="Đổi mật khẩu"
      onClose={onClose}
      width={400}
      footer={
        <>
          <button className="btn" onClick={onClose}>Huỷ</button>
          <button className="btn btn-primary" disabled={busy || !cur || !next} onClick={save}>Lưu</button>
        </>
      }
    >
      <div className="form-grid one">
        <label className="fld"><span>Mật khẩu hiện tại</span><input className="inp" type="password" autoFocus value={cur} onChange={(e) => setCur(e.target.value)} /></label>
        <label className="fld"><span>Mật khẩu mới</span><input className="inp" type="password" value={next} onChange={(e) => setNext(e.target.value)} /></label>
        <label className="fld"><span>Nhập lại mật khẩu mới</span><input className="inp" type="password" value={again} onChange={(e) => setAgain(e.target.value)} onKeyDown={(e) => e.key === 'Enter' && save()} /></label>
        <p className="muted small">Tối thiểu 8 ký tự, gồm cả chữ và số.</p>
        {err && <div className="form-error">{err}</div>}
      </div>
    </Dialog>
  );
}

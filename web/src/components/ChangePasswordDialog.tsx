import { useEffect, useState } from 'react';
import { errorText, get, post } from '../lib/api';
import type { MyPassword } from '../lib/password';
import { NewPasswordFields } from './NewPasswordFields';
import { Dialog, toast } from './ui';

export function ChangePasswordDialog({ onClose, onChanged }: { onClose: () => void; onChanged?: () => void }) {
  const [cur, setCur] = useState('');
  const [next, setNext] = useState('');
  const [again, setAgain] = useState('');
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [info, setInfo] = useState<MyPassword | null>(null);

  useEffect(() => {
    get<MyPassword>('/auth/me/password').then(setInfo).catch(() => undefined);
  }, []);

  async function save() {
    if (next !== again) return setErr('Mật khẩu nhập lại không khớp.');
    setBusy(true);
    setErr('');
    try {
      await post('/auth/change-password', { current_password: cur, new_password: next });
      toast('Đã đổi mật khẩu.');
      onChanged?.();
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
      width={440}
      footer={
        <>
          <button className="btn" onClick={onClose}>Huỷ</button>
          <button className="btn btn-primary" disabled={busy || !cur || !next} onClick={save} data-testid="pw-save">Lưu</button>
        </>
      }
    >
      <div className="form-grid one" data-testid="pw-dialog">
        {info?.message && <div className={'check-strip ' + (info.status === 'expiring' ? 'ok' : 'warn')}>{info.message}</div>}
        <label className="fld"><span>Mật khẩu hiện tại</span>
          <input className="inp" type="password" autoComplete="current-password" autoFocus value={cur} onChange={(e) => setCur(e.target.value)} data-testid="pw-current" /></label>
        <NewPasswordFields policy={info?.policy ?? null} rules={info?.rules ?? null} value={next} again={again} onChange={setNext} onAgain={setAgain} onEnter={save} />
        {err && <div className="form-error">{err}</div>}
      </div>
    </Dialog>
  );
}

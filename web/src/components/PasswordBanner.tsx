import { useEffect, useState } from 'react';
import { KeyRound, X } from 'lucide-react';
import { get } from '../lib/api';
import type { MyPassword } from '../lib/password';
import { ChangePasswordDialog } from './ChangePasswordDialog';

const HIDE_KEY = 'erp.pwBannerHidden';

/** Nhắc mật khẩu sắp hết hạn / đã hết hạn / không đạt chính sách (184 — chỉ nhắc, vẫn dùng được). "Để sau" ẩn tới khi đăng nhập lại. */
export function PasswordBanner() {
  const [info, setInfo] = useState<MyPassword | null>(null);
  const [open, setOpen] = useState(false);
  const [hidden, setHidden] = useState(() => sessionStorage.getItem(HIDE_KEY) === '1');
  const load = () => get<MyPassword>('/auth/me/password').then(setInfo).catch(() => undefined);
  useEffect(() => { void load(); }, []);
  if (!info || info.status === 'ok' || !info.message || (hidden && !open)) return null;
  return (
    <>
      {!hidden && (
        <div className={'check-strip pw-banner ' + (info.status === 'expiring' ? 'ok' : 'warn')} data-testid="pw-banner">
          <KeyRound size={15} /> <span className="grow">{info.message}</span>
          <button className="btn btn-sm btn-primary" onClick={() => setOpen(true)} data-testid="pw-banner-change">Đổi mật khẩu</button>
          <button className="icon-btn" title="Để sau" aria-label="Để sau" onClick={() => { sessionStorage.setItem(HIDE_KEY, '1'); setHidden(true); }}><X size={15} /></button>
        </div>
      )}
      {open && <ChangePasswordDialog onClose={() => setOpen(false)} onChanged={() => void load()} />}
    </>
  );
}

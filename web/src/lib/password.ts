/** Chính sách mật khẩu (184) — dạng máy chủ trả ở /auth/me/password, /admin/login-security/password-policy, bước đổi mật khẩu khi đăng nhập. */
export type PasswordPolicy = {
  min_length: number; require_letter: boolean; require_upper: boolean; require_lower: boolean; require_digit: boolean; require_special: boolean;
  expire_days: number; remind_days: number; history: number; block_common: boolean; force_change: boolean; max_length: number;
};

/** Tình trạng mật khẩu của tôi: ok | expiring | expired | weak | must_change. */
export type MyPassword = {
  status: string; status_label: string; message: string | null; changed_at: string; expires_at: string | null; days_left: number | null;
  rules: string; policy: PasswordPolicy;
};

/** Kiểm nhanh phía trình duyệt để hiện từng điều kiện (máy chủ vẫn kiểm đầy đủ, gồm mật khẩu phổ biến / dùng lại). */
export function passwordChecks(pw: string, p: PasswordPolicy): { label: string; ok: boolean }[] {
  const out = [{ label: `Tối thiểu ${p.min_length} ký tự`, ok: pw.length >= p.min_length }];
  if (p.require_upper) out.push({ label: 'Có chữ hoa', ok: /\p{Lu}/u.test(pw) });
  if (p.require_lower) out.push({ label: 'Có chữ thường', ok: /\p{Ll}/u.test(pw) });
  if (p.require_letter && !p.require_upper && !p.require_lower) out.push({ label: 'Có chữ cái', ok: /\p{L}/u.test(pw) });
  if (p.require_digit) out.push({ label: 'Có chữ số', ok: /\p{Nd}/u.test(pw) });
  if (p.require_special) out.push({ label: 'Có ký tự đặc biệt', ok: /[^\p{L}\p{Nd}]/u.test(pw) });
  return out;
}

/** Passkey (WebAuthn, 216): chuyển dữ liệu giữa máy chủ (base64url) và API trình duyệt (ArrayBuffer). */

export const passkeySupported = () => typeof window !== 'undefined' && !!window.PublicKeyCredential && !!navigator.credentials;

const b64 = (s: string) => {
  const t = s.replace(/-/g, '+').replace(/_/g, '/');
  const bin = atob(t + '==='.slice((t.length + 3) % 4));
  const out = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
  return out.buffer;
};
const enc = (b: ArrayBuffer | null | undefined) => {
  if (!b) return null;
  const u = new Uint8Array(b);
  let s = '';
  for (let i = 0; i < u.length; i++) s += String.fromCharCode(u[i]);
  return btoa(s).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
};

type Desc = { type: 'public-key'; id: string; transports?: string[] };
export type CreateOptions = {
  challenge: string; rp: { id: string; name: string }; user: { id: string; name: string; displayName: string };
  pubKeyCredParams: { type: 'public-key'; alg: number }[]; timeout: number; attestation: AttestationConveyancePreference;
  authenticatorSelection: AuthenticatorSelectionCriteria; excludeCredentials: Desc[];
};
export type GetOptions = { challenge: string; rpId: string; timeout: number; userVerification: UserVerificationRequirement; allowCredentials: Desc[] };

/** Lỗi của trình duyệt → câu tiếng Việt (người dùng huỷ / hết giờ / đã có passkey trên thiết bị…). */
export function passkeyError(e: unknown): string {
  const name = (e as { name?: string })?.name;
  if (name === 'NotAllowedError') return 'Đã huỷ hoặc hết thời gian chờ xác nhận passkey.';
  if (name === 'InvalidStateError') return 'Thiết bị này đã có passkey của tài khoản.';
  if (name === 'SecurityError') return 'Trang hiện tại không khớp tên miền cấu hình passkey (RP ID) — liên hệ quản trị.';
  if (name === 'NotSupportedError') return 'Thiết bị / trình duyệt không hỗ trợ loại passkey yêu cầu.';
  return (e as Error)?.message ?? String(e);
}

export async function createPasskey(o: CreateOptions) {
  const cred = (await navigator.credentials.create({
    publicKey: {
      ...o,
      challenge: b64(o.challenge),
      user: { ...o.user, id: b64(o.user.id) },
      excludeCredentials: o.excludeCredentials.map((c) => ({ ...c, id: b64(c.id) })) as PublicKeyCredentialDescriptor[],
    },
  })) as PublicKeyCredential | null;
  if (!cred) throw new Error('Không tạo được passkey.');
  const r = cred.response as AuthenticatorAttestationResponse;
  return {
    client_data_json: enc(r.clientDataJSON), attestation_object: enc(r.attestationObject),
    transports: typeof r.getTransports === 'function' ? r.getTransports() : [],
  };
}

export async function getPasskey(o: GetOptions) {
  const cred = (await navigator.credentials.get({
    publicKey: { ...o, challenge: b64(o.challenge), allowCredentials: o.allowCredentials.map((c) => ({ ...c, id: b64(c.id) })) as PublicKeyCredentialDescriptor[] },
  })) as PublicKeyCredential | null;
  if (!cred) throw new Error('Không đọc được passkey.');
  const r = cred.response as AuthenticatorAssertionResponse;
  return {
    id: enc(cred.rawId), client_data_json: enc(r.clientDataJSON), authenticator_data: enc(r.authenticatorData),
    signature: enc(r.signature), user_handle: enc(r.userHandle),
  };
}

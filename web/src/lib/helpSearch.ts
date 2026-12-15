/**
 * Tìm trong hướng dẫn màn hình cho hộp chat hướng dẫn (241) — chạy hẳn trong trình duyệt, không gửi gì đi.
 * Mỗi hướng dẫn tách thành đoạn theo tiêu đề "# "; chấm điểm theo từ khoá (bỏ dấu, bỏ từ chung), có trọng số tên màn / tiêu đề mục.
 * Từ người dùng GÕ CÓ DẤU chỉ khớp đúng từ có dấu đó (tránh "chấm" ≡ "chậm"); gõ không dấu thì khớp mọi dấu.
 */

export type HelpChunk = {
  id: string;
  /** Mã màn — "Mở màn hình" tới đây. */
  key: string;
  screen: string;
  /** Tiêu đề mục ("# ...") — rỗng là phần mở đầu của hướng dẫn. */
  section: string;
  /** Nội dung gốc (cú pháp hướng dẫn, còn [[liên kết]]) để hiển thị. */
  body: string;
  /** Nội dung chữ thuần (liên kết đổi thành chữ) để chấm điểm / gửi AI. */
  text: string;
  keywords: string;
};

export type HelpHit = { chunk: HelpChunk; score: number; coverage: number };
export type HelpResult = { hits: HelpHit[]; suggestions: string[] };

const STOP = new Set(
  'cach lam the nao toi minh ban cho hoi huong dan su dung giup voi va la cua co khong duoc de khi thi o tren trong mot nhung cac nay do muon can xin nhu bao nhieu sao gi vi'.split(' '),
);

export function normalize(s: string) {
  return s.toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '').replace(/đ/g, 'd')
    .replace(/[^\p{L}\p{N}]+/gu, ' ').trim();
}

const tokens = (s: string) => new Set(normalize(s).split(' ').filter((t) => t.length > 1 && !STOP.has(t)));
const TONES = /[\u0300\u0301\u0303\u0309\u0323]/g;
/** Dạng so dấu của một từ: chữ (giữ â ê ô ơ ư ă) + thanh điệu, không phụ thuộc chỗ đặt dấu — "hoá" ≡ "hóa", nhưng "chấm" ≠ "chậm". */
function accentKey(w: string) {
  const d = w.normalize('NFD');
  return d.replace(TONES, '').normalize('NFC') + ':' + (d.match(TONES)?.[0] ?? '');
}
const accentWords = (s: string) => s.toLowerCase().split(/[^\p{L}\p{N}]+/u).filter(Boolean).map(accentKey);
const plain = (s: string) => s.replace(/\[\[([a-z0-9/-]+)(?:\|([^\]]+))?\]\]/g, (_, k: string, l?: string) => l ?? k);

/** Tách hướng dẫn của một màn thành các đoạn theo tiêu đề "# ". */
export function chunkGuide(key: string, screen: string, body: string, keywords = ''): HelpChunk[] {
  const out: HelpChunk[] = [];
  let section = '';
  let lines: string[] = [];
  const flush = () => {
    const b = lines.join('\n').trim();
    if (b) out.push({ id: `${key}#${out.length}`, key, screen, section, body: b, text: plain(b), keywords: out.length === 0 ? keywords : '' });
    lines = [];
  };
  for (const raw of body.split(/\r?\n/)) {
    if (raw.startsWith('# ')) { flush(); section = raw.slice(2).trim(); continue; }
    lines.push(raw);
  }
  flush();
  return out;
}

type Indexed = {
  c: HelpChunk; title: Set<string>; sec: Set<string>; keys: Set<string>; text: Set<string>; words: Set<string>;
  screenNorm: string; secNorm: string; titleNorm: string; keysNorm: string;
};

export class HelpIndex {
  private readonly items: Indexed[];

  constructor(chunks: HelpChunk[]) {
    this.items = chunks.map((c) => {
      const titleRaw = `${c.screen} ${c.section}`;
      return {
        c, title: tokens(c.screen), sec: tokens(c.section), keys: tokens(c.keywords), text: tokens(c.text),
        words: new Set(accentWords(`${titleRaw} ${c.keywords} ${c.text}`)),
        screenNorm: normalize(c.screen), secNorm: normalize(c.section), titleNorm: normalize(titleRaw), keysNorm: normalize(c.keywords),
      };
    });
  }

  get size() { return this.items.length; }

  search(question: string, contextKey?: string, max = 4): HelpResult {
    const query = [...tokens(question)];
    const norm = normalize(question);
    // Từ gõ có dấu: dạng bỏ dấu → dạng có dấu.
    const typed = new Map<string, string>();
    for (const w of question.toLowerCase().split(/[^\p{L}\p{N}]+/u).filter(Boolean)) {
      const f = normalize(w);
      if (f !== w && !typed.has(f)) typed.set(f, accentKey(w));
    }
    const has = (x: Indexed, set: Set<string>, t: string) => set.has(t) && (!typed.has(t) || x.words.has(typed.get(t)!));
    const hit = (x: Indexed, t: string) => has(x, x.title, t) || has(x, x.sec, t) || has(x, x.keys, t) || has(x, x.text, t);
    // Cụm hai từ liền nhau của câu hỏi ("phieu chi", "han muc") — khớp nguyên cụm trong tên màn / tiêu đề mục được cộng thêm.
    const words = norm.split(' ').filter((w) => w.length > 1);
    const pairs = words.slice(1).map((w, i) => `${words[i]} ${w}`).filter((p) => p.split(' ').some((w) => !STOP.has(w)));
    const n = this.items.length;
    const idf = new Map(query.map((t) => [t, Math.log(1 + n / (1 + this.items.filter((x) => hit(x, t)).length))]));
    const ranked: HelpHit[] = [];
    for (const x of this.items) {
      const matched = query.filter((t) => hit(x, t));
      const coverage = matched.length / Math.max(1, query.length);
      let score = matched.reduce((s, t) => {
        const w = idf.get(t)!;
        // Tên màn nặng nhất; khớp thêm ở tiêu đề mục / nội dung cộng ít để phân đoạn nào của cùng một màn sát câu hỏi hơn.
        return s + w * (has(x, x.title, t) ? 3 : has(x, x.sec, t) || has(x, x.keys, t) ? 2 : 1)
          + (has(x, x.title, t) ? w * (0.6 * +has(x, x.sec, t) + 0.3 * +has(x, x.text, t)) : 0);
      }, 0);
      const titleMatch = x.screenNorm.length > 3 && norm.includes(x.screenNorm);
      if (titleMatch) score += 15;
      // Tên màn ngắn khớp gần hết ("Phiếu chi tiền mặt") hơn tên dài chỉ khớp một phần ("Tạo phiếu chi từ hoá đơn").
      if (x.title.size) score += 8 * (query.filter((t) => has(x, x.title, t)).length / x.title.size);
      if (x.secNorm.length > 12 && norm.includes(x.secNorm)) score += 5;
      if (matched.length) for (const p of pairs) score += (` ${x.screenNorm} `.includes(` ${p} `) ? 4 : 0) + (` ${x.secNorm} `.includes(` ${p} `) ? 2 : 0);
      if (query.length >= 2 && coverage === 1 && x.titleNorm.includes(norm)) score += 20;
      if (query.length >= 2 && x.keysNorm && x.keysNorm.includes(norm)) score += 20;
      // Màn đang mở chỉ để phân hơn kém khi ngang điểm — không làm câu không liên quan thành khớp.
      if (matched.length > 0 && contextKey && x.c.key === contextKey) score += 1;
      const valid = (coverage >= 0.5 && (matched.length >= 2 || (query.length === 1 && (has(x, x.title, query[0]) || has(x, x.sec, query[0]) || has(x, x.keys, query[0]))))) || titleMatch;
      if (valid) ranked.push({ chunk: x.c, score: score * coverage, coverage });
    }
    ranked.sort((a, b) => b.score - a.score || a.chunk.id.localeCompare(b.chunk.id));
    const hits = ranked.slice(0, max);
    const best = hits[0];
    const suggestions = best
      ? [...new Set(hits.filter((h) => h.score >= best.score * 0.4 && h !== best).map((h) => chunkTitle(h.chunk)))].filter((t) => t !== chunkTitle(best.chunk)).slice(0, 3)
      : [];
    return { hits, suggestions };
  }
}

export const chunkTitle = (c: HelpChunk) => (c.section && !/dùng để làm gì/i.test(c.section) ? `${c.screen} › ${c.section}` : c.screen);

export const NOT_FOUND =
  'Câu này mình chưa tìm được hướng dẫn nào khớp. Bạn nói rõ hơn giúp mình nhé — đang ở **màn hình nào**, bấm **nút nào**, hoặc phần mềm báo **lỗi gì**?';

/** Câu dẫn cho câu trả lời từ kho hướng dẫn (không có AI nên không diễn giải — chỉ thêm lời dẫn, giữ nguyên nội dung). */
export function replyOpener(c: HelpChunk) {
  if (!c.section || /dùng để làm gì/i.test(c.section)) return `Việc này bạn làm ở màn **${c.screen}** nhé.`;
  if (/lưu ý|chú ý/i.test(c.section)) return `Có lưu ý ở màn **${c.screen}**:`;
  if (/các bước/i.test(c.section)) return `Các bước ở màn **${c.screen}**:`;
  return `Về **${c.section}** ở màn **${c.screen}**:`;
}

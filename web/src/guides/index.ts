/**
 * Hướng dẫn chuẩn theo màn hình, đóng gói cùng phần mềm (mỗi phân hệ một tệp `<tiền tố mã màn>.ts`, chỉ tải khi cần).
 * Quản trị có thể soạn bản riêng (bảng screen_guides) — bản riêng thay bản chuẩn; xoá bản riêng thì quay lại bản chuẩn.
 *
 * Cú pháp chữ thuần (GuideText): "# " tiêu đề, "- " gạch đầu dòng, "1. " bước đánh số, "! " ô lưu ý, dòng trống tách đoạn,
 * "[[mã màn]]" hoặc "[[mã màn|chữ hiển thị]]" = liên kết mở màn đó.
 */
type GuideFile = { default: Record<string, string> };

const files = import.meta.glob<GuideFile>(['./*.ts', '!./index.ts']);
const loaded = new Map<string, Record<string, string>>();

async function moduleGuides(prefix: string): Promise<Record<string, string>> {
  const hit = loaded.get(prefix);
  if (hit) return hit;
  const load = files[`./${prefix}.ts`];
  const g = load ? (await load()).default : {};
  loaded.set(prefix, g);
  return g;
}

/** Hướng dẫn chuẩn của một màn (undefined nếu chưa có). */
export async function builtinGuide(screenKey: string): Promise<string | undefined> {
  return (await moduleGuides(screenKey.split('/')[0]))[screenKey];
}

/** Toàn bộ hướng dẫn chuẩn (hộp chat hướng dẫn tìm trong đây) — tải mọi tệp phân hệ một lần. */
export async function allBuiltinGuides(): Promise<Record<string, string>> {
  const all: Record<string, string> = {};
  await Promise.all(Object.keys(files).map(async (path) => Object.assign(all, await moduleGuides(path.slice(2, -3)))));
  return all;
}

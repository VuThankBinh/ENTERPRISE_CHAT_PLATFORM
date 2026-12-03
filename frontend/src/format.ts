export const emojiGroups: { name: string; items: string[] }[] = [
  { name: "Gần đây", items: [] },
  { name: "Mặt cười", items: ["😀","😁","😂","🤣","😃","😄","😅","😆","😉","😊","🙂","😍","😘","😗","😙","😚","😋","😛","😜","🤪","😝","🤗","🤭","🤫","🤔","😐","😑","😶","😏","😒","🙄","😬","😌","😔","😪","😴","😷","🤒","🤕","🤢","🥵","🥶","😵","😎","🤓","🧐","😮","😯","😲","😳","🥺","😢","😭","😱","😖","😣","😞","😓","😩","😫","🥱","😤","😡","😠","🤬"] },
  { name: "Cử chỉ", items: ["👍","👎","👌","✌️","🤞","🤟","🤘","👏","🙌","👐","🤲","🤝","🙏","💪","👀","❤️","🧡","💛","💚","💙","💜","🖤","🤍","💔","❣️","💕","💖","💯","✅","❌","🔥","⭐","🎉","✨"] },
  { name: "Công việc", items: ["💼","📁","📂","📅","📌","📎","📝","📊","📈","📉","💻","🖥️","📱","☎️","📧","🔒","🔑","🏢","👥","🧾","📦","🚚","💡","⚙️","🛠️"] }
];

const recentKey = "ic-recent-emoji";

export function recentEmojis() {
  try {
    return JSON.parse(localStorage.getItem(recentKey) || "[]") as string[];
  } catch {
    return [];
  }
}

export function rememberEmoji(emoji: string) {
  const next = [emoji, ...recentEmojis().filter((item) => item !== emoji)].slice(0, 24);
  localStorage.setItem(recentKey, JSON.stringify(next));
}

export function dayLabel(iso: string) {
  const date = new Date(iso);
  const start = (value: Date) => new Date(value.getFullYear(), value.getMonth(), value.getDate()).getTime();
  const diff = Math.round((start(new Date()) - start(date)) / 86400000);
  if (diff === 0) return "Hôm nay";
  if (diff === 1) return "Hôm qua";
  return date.toLocaleDateString("vi-VN", { weekday: "long", day: "2-digit", month: "2-digit", year: "numeric" });
}

export function clock(iso?: string | null) {
  if (!iso) return "";
  return new Date(iso).toLocaleTimeString("vi-VN", { hour: "2-digit", minute: "2-digit" });
}

export function listTime(iso?: string | null) {
  if (!iso) return "";
  const date = new Date(iso);
  const start = (value: Date) => new Date(value.getFullYear(), value.getMonth(), value.getDate()).getTime();
  const diff = Math.round((start(new Date()) - start(date)) / 86400000);
  if (diff === 0) return clock(iso);
  if (diff === 1) return "Hôm qua";
  if (diff < 7) return date.toLocaleDateString("vi-VN", { weekday: "short" });
  return date.toLocaleDateString("vi-VN", { day: "2-digit", month: "2-digit" });
}

export function presenceText(online: boolean, iso?: string | null) {
  if (online) return "Đang hoạt động";
  if (!iso) return "Ngoại tuyến";
  const minutes = Math.round((Date.now() - new Date(iso).getTime()) / 60000);
  if (minutes < 1) return "Vừa mới truy cập";
  if (minutes < 60) return `Hoạt động ${minutes} phút trước`;
  const hours = Math.round(minutes / 60);
  if (hours < 24) return `Hoạt động ${hours} giờ trước`;
  return `Hoạt động ${new Date(iso).toLocaleDateString("vi-VN")}`;
}

export function formatBytes(size: number) {
  if (size < 1024) return `${size} B`;
  if (size < 1048576) return `${(size / 1024).toFixed(1)} KB`;
  if (size < 1073741824) return `${(size / 1048576).toFixed(1)} MB`;
  return `${(size / 1073741824).toFixed(2)} GB`;
}

export const reactions = ["❤️", "😂", "😮", "😢", "😡", "👍"];

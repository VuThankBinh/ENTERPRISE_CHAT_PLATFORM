import { newId } from "./id";
import type { NotificationSettings } from "./types";

let audio: AudioContext | null = null;
let baseFavicon = "/favicon.svg";
let systemName = "Internal Connect";
let unread = 0;
const tabId = newId();

export function unlockAudio() {
  audio ??= new AudioContext();
  if (audio.state === "suspended") void audio.resume();
}

export function playSound(soundId: string, volume: number) {
  if (volume <= 0) return;
  unlockAudio();
  if (!audio) return;
  const now = audio.currentTime;
  const gain = audio.createGain();
  gain.connect(audio.destination);
  gain.gain.setValueAtTime(Math.min(volume, 1), now);
  gain.gain.exponentialRampToValueAtTime(0.001, now + 0.35);
  const tone = (frequency: number, start: number, duration: number, type: OscillatorType) => {
    const osc = audio!.createOscillator();
    osc.type = type;
    osc.frequency.setValueAtTime(frequency, start);
    osc.connect(gain);
    osc.start(start);
    osc.stop(start + duration);
  };
  if (soundId === "pop") tone(420, now, 0.12, "sine");
  else if (soundId === "chime") {
    tone(523, now, 0.16, "triangle");
    tone(659, now + 0.08, 0.2, "triangle");
  } else {
    tone(880, now, 0.12, "sine");
    tone(1175, now + 0.09, 0.16, "sine");
  }
}

function beat() {
  const current = readJson<{ id: string; ts: number }>("ic-leader");
  const now = Date.now();
  if (!current || current.id === tabId || now - current.ts > 4000)
    localStorage.setItem("ic-leader", JSON.stringify({ id: tabId, ts: now }));
  const views = readJson<Record<string, { conversationId: string | null; visible: boolean; ts: number }>>("ic-views") ?? {};
  views[tabId] = { conversationId: activeConversation, visible: document.visibilityState === "visible", ts: now };
  for (const [id, view] of Object.entries(views)) {
    if (now - view.ts > 10000) delete views[id];
  }
  localStorage.setItem("ic-views", JSON.stringify(views));
}

let activeConversation: string | null = null;
let timer = 0;

export function startNotificationEngine() {
  beat();
  timer = window.setInterval(beat, 2000);
  document.addEventListener("visibilitychange", beat);
  window.addEventListener("storage", () => paintChrome());
}

export function stopNotificationEngine() {
  window.clearInterval(timer);
}

export function setActiveConversation(id: string | null) {
  activeConversation = id;
  beat();
}

export function setSystemName(name: string) {
  systemName = name || "Internal Connect";
  paintChrome();
}

export function setBaseFavicon(url: string) {
  baseFavicon = url || "/favicon.svg";
  paintChrome();
}

export function setUnread(count: number) {
  unread = count;
  paintChrome();
}

function isLeader() {
  return readJson<{ id: string }>("ic-leader")?.id === tabId;
}

function someoneViewing(conversationId: string) {
  const views = readJson<Record<string, { conversationId: string | null; visible: boolean; ts: number }>>("ic-views") ?? {};
  const now = Date.now();
  return Object.values(views).some((view) => view.conversationId === conversationId && view.visible && now - view.ts < 5000);
}

function claim(messageId: string) {
  const map = readJson<Record<string, number>>("ic-notified") ?? {};
  if (map[messageId]) return false;
  const now = Date.now();
  map[messageId] = now;
  for (const [id, ts] of Object.entries(map)) {
    if (now - ts > 60_000) delete map[id];
  }
  localStorage.setItem("ic-notified", JSON.stringify(map));
  return true;
}

export function notifyIncoming(input: {
  messageId: string;
  conversationId: string;
  senderId: string;
  myId: string;
  senderName: string;
  preview: string;
  type: string;
  muted: boolean;
  mentioned: boolean;
  settings: NotificationSettings;
  onOpen: (conversationId: string) => void;
}) {
  paintChrome();
  if (input.senderId === input.myId || input.type === "System") return;
  const quiet = input.settings.doNotDisturb && (!input.settings.doNotDisturbUntil || new Date(input.settings.doNotDisturbUntil) > new Date());
  const silenced = !input.settings.systemEnabled || quiet || (input.muted && !input.mentioned);
  if (silenced || someoneViewing(input.conversationId)) return;
  if (!isLeader() || !claim(input.messageId)) return;
  if (input.settings.soundEnabled) playSound(input.settings.soundId, input.settings.volume);
  if (input.settings.desktopEnabled && "Notification" in window && Notification.permission === "granted") {
    const note = new Notification(input.senderName, {
      body: input.settings.previewEnabled ? input.preview : "Bạn có tin nhắn mới",
      tag: input.conversationId,
      icon: baseFavicon
    });
    note.onclick = () => {
      window.focus();
      input.onOpen(input.conversationId);
      note.close();
    };
  }
}

function paintChrome() {
  document.title = unread > 0 ? `(${unread}) ${systemName}` : systemName;
  const link = document.querySelector<HTMLLinkElement>("#favicon");
  if (!link) return;
  const image = new Image();
  image.onload = () => {
    const canvas = document.createElement("canvas");
    canvas.width = 64;
    canvas.height = 64;
    const ctx = canvas.getContext("2d");
    if (!ctx) return;
    ctx.drawImage(image, 0, 0, 64, 64);
    if (unread > 0) {
      ctx.fillStyle = "#e11d48";
      ctx.beginPath();
      ctx.arc(48, 16, 14, 0, Math.PI * 2);
      ctx.fill();
      ctx.fillStyle = "#ffffff";
      ctx.font = "bold 16px Segoe UI";
      ctx.textAlign = "center";
      ctx.textBaseline = "middle";
      ctx.fillText(unread > 9 ? "9+" : String(unread), 48, 17);
    }
    link.href = canvas.toDataURL("image/png");
  };
  image.src = baseFavicon;
}

function readJson<T>(key: string): T | null {
  try {
    const raw = localStorage.getItem(key);
    return raw ? (JSON.parse(raw) as T) : null;
  } catch {
    return null;
  }
}

export async function enableDesktopPush() {
  if (!("Notification" in window) || !("serviceWorker" in navigator)) return false;
  const permission = await Notification.requestPermission();
  if (permission !== "granted") return false;
  const registration = await navigator.serviceWorker.ready;
  const { api, apiJson } = await import("./api");
  const keys = await api<{ publicKey?: string }>("/api/push/public-key");
  if (!keys.publicKey) return true;
  const subscription = await registration.pushManager.subscribe({
    userVisibleOnly: true,
    applicationServerKey: decodeBase64Url(keys.publicKey)
  });
  await apiJson("/api/push/subscribe", "POST", {
    endpoint: subscription.endpoint,
    p256dh: encodeKey(subscription.getKey("p256dh")),
    auth: encodeKey(subscription.getKey("auth"))
  });
  return true;
}

function encodeKey(buffer: ArrayBuffer | null) {
  if (!buffer) return "";
  return btoa(String.fromCharCode(...new Uint8Array(buffer))).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

function decodeBase64Url(value: string) {
  const padded = value.replace(/-/g, "+").replace(/_/g, "/") + "===".slice((value.length + 3) % 4);
  const raw = atob(padded);
  const bytes = new Uint8Array(raw.length);
  for (let i = 0; i < raw.length; i++) bytes[i] = raw.charCodeAt(i);
  return bytes;
}

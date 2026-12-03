import { create } from "zustand";
import { api, apiJson, session } from "./api";
import { newId } from "./id";
import { notifyIncoming, setSystemName, setUnread } from "./notify";
import type {
  AuthResponse,
  Branding,
  Conversation,
  ConversationDetail,
  Me,
  Member,
  MenuItem,
  Message,
  PollOption
} from "./types";

let refreshTimer = 0;

interface AuthState {
  me: Me | null;
  ready: boolean;
  setAuth: (auth: AuthResponse) => void;
  login: (email: string, password: string) => Promise<void>;
  changePassword: (currentPassword: string, newPassword: string) => Promise<void>;
  logout: () => Promise<void>;
  patchMe: (me: Me) => void;
}

export const useAuth = create<AuthState>((set, get) => ({
  me: null,
  ready: false,
  setAuth: (auth) => {
    session.token = auth.accessToken;
    set({ me: auth.me, ready: true });
    window.clearTimeout(refreshTimer);
    const delay = Math.max(new Date(auth.accessExpiresAt).getTime() - Date.now() - 60_000, 5_000);
    refreshTimer = window.setTimeout(() => {
      void import("./api").then(({ refreshSession }) => refreshSession());
    }, delay);
  },
  login: async (email, password) => {
    const auth = await apiJson<AuthResponse>("/api/auth/login", "POST", { email, password });
    get().setAuth(auth);
  },
  changePassword: async (currentPassword, newPassword) => {
    const auth = await apiJson<AuthResponse>("/api/auth/change-password", "POST", { currentPassword, newPassword });
    get().setAuth(auth);
  },
  logout: async () => {
    await api("/api/auth/logout", { method: "POST" });
    session.token = "";
    set({ me: null });
  },
  patchMe: (me) => set({ me })
}));

session.onAuth = (auth) => useAuth.getState().setAuth(auth);

interface UiState {
  branding: Branding;
  menu: MenuItem[];
  toasts: { id: string; text: string }[];
  setBranding: (branding: Branding) => void;
  loadMenu: () => Promise<void>;
  toast: (text: string) => void;
}

const fallbackBranding: Branding = {
  systemName: "Internal Connect",
  primaryColor: "#0084FF",
  secondaryColor: "#E4E6EB",
  notificationIcon: "Bell",
  iconSet: "lucide"
};

export const useUi = create<UiState>((set) => ({
  branding: fallbackBranding,
  menu: [],
  toasts: [],
  setBranding: (branding) => {
    setSystemName(branding.systemName);
    set({ branding });
    applyAppearance(useAuth.getState().me, branding);
  },
  loadMenu: async () => {
    const menu = await api<MenuItem[]>("/api/system/menu");
    set({ menu });
  },
  toast: (text) => {
    const id = newId();
    set((state) => ({ toasts: [...state.toasts, { id, text }] }));
    window.setTimeout(() => set((state) => ({ toasts: state.toasts.filter((item) => item.id !== id) })), 3200);
  }
}));

export function applyAppearance(me: Me | null, branding = useUi.getState().branding) {
  const root = document.documentElement;
  root.classList.toggle("dark", me?.settings.theme === "dark");
  root.style.setProperty("--primary", me?.settings.primaryColor || branding.primaryColor || "#0084FF");
  root.style.setProperty("--secondary", branding.secondaryColor || "#E4E6EB");
  const favicon = branding.faviconUrl || "/favicon.svg";
  void import("./notify").then(({ setBaseFavicon }) => setBaseFavicon(favicon));
}

interface ChatState {
  conversations: Conversation[];
  activeId: string | null;
  messages: Record<string, Message[]>;
  hasMore: Record<string, boolean>;
  detail: ConversationDetail | null;
  nicknames: Record<string, string>;
  online: Record<string, boolean>;
  typing: Record<string, { userId: string; displayName: string; at: number }[]>;
  loadConversations: () => Promise<void>;
  loadNicknames: () => Promise<void>;
  open: (id: string) => Promise<void>;
  loadOlder: () => Promise<void>;
  send: (body: Record<string, unknown>) => Promise<void>;
  patchConversation: (patch: Partial<Conversation> & { id: string }) => void;
  applyMessage: (message: Message) => void;
  announce: (message: Message) => void;
  hideMessage: (messageId: string, conversationId: string) => void;
  applyReactions: (payload: { messageId: string; conversationId: string; reactions: { emoji: string; count: number; userIds: string[] }[] }) => void;
  applyRead: (payload: { conversationId: string; userId: string; readAt: string }) => void;
  applyPin: (payload: { messageId: string; conversationId: string; pinned: boolean }) => void;
  applyPoll: (payload: { messageId: string; conversationId: string; pollId: string; options: { id: string; text: string; userIds: string[] }[] }) => void;
  setTyping: (payload: { conversationId: string; userId: string; displayName: string; isTyping: boolean }) => void;
  setOnline: (ids: string[]) => void;
  setUserOnline: (userId: string, online: boolean, lastSeenAt?: string) => void;
  setBranding: (branding: Branding) => void;
  loadMenu: () => Promise<void>;
  refreshActive: () => Promise<void>;
}

export const useChat = create<ChatState>((set, get) => ({
  conversations: [],
  activeId: null,
  messages: {},
  hasMore: {},
  detail: null,
  nicknames: {},
  online: {},
  typing: {},
  loadConversations: async () => {
    const conversations = await api<Conversation[]>("/api/conversations");
    set({ conversations });
    setUnread(conversations.reduce((sum, item) => sum + item.unreadCount, 0));
  },
  loadNicknames: async () => {
    const rows = await api<{ userId: string; nickname: string }[]>("/api/nicknames");
    set({ nicknames: Object.fromEntries(rows.map((row) => [row.userId, row.nickname])) });
  },
  open: async (id) => {
    set({ activeId: id });
    const [detail, page] = await Promise.all([
      api<ConversationDetail>(`/api/conversations/${id}`),
      api<{ items: Message[]; hasMore: boolean }>(`/api/conversations/${id}/messages?limit=40`)
    ]);
    set((state) => {
      const previous = state.messages[id] ?? [];
      const merged = mergeMessages(previous, page.items);
      return {
        detail,
        messages: { ...state.messages, [id]: merged },
        hasMore: { ...state.hasMore, [id]: previous.length > page.items.length ? state.hasMore[id] : page.hasMore },
        conversations: upsertConversation(state.conversations, detail.conversation)
      };
    });
    const latest = page.items.at(-1);
    if (latest) await apiJson(`/api/conversations/${id}/read`, "POST", { messageId: latest.id });
  },
  loadOlder: async () => {
    const id = get().activeId;
    if (!id || !get().hasMore[id]) return;
    const current = get().messages[id] ?? [];
    const oldest = current[0];
    if (!oldest || oldest.pending) return;
    const page = await api<{ items: Message[]; hasMore: boolean }>(`/api/conversations/${id}/messages?before=${oldest.id}&limit=40`);
    set((state) => ({
      messages: { ...state.messages, [id]: mergeMessages(page.items, state.messages[id] ?? []) },
      hasMore: { ...state.hasMore, [id]: page.hasMore }
    }));
  },
  send: async (body) => {
    const id = get().activeId;
    if (!id) return;
    const me = useAuth.getState().me;
    const clientMessageId = newId();
    const optimistic: Message = {
      id: clientMessageId,
      conversationId: id,
      senderId: me?.user.id ?? "",
      senderName: me?.user.displayName ?? "",
      senderAvatarUrl: me?.user.avatarUrl,
      type: String(body.type ?? "Text"),
      content: (body.content as string) ?? "",
      createdAt: new Date().toISOString(),
      isEdited: false,
      isUnsent: false,
      isForwarded: false,
      clientMessageId,
      attachments: [],
      reactions: [],
      mentions: [],
      readCount: 0,
      isPinned: false,
      isFavorite: false,
      pending: true,
      gifUrl: (body.gifUrl as string) ?? null,
      gifPreviewUrl: (body.gifPreviewUrl as string) ?? null
    };
    set((state) => ({ messages: { ...state.messages, [id]: [...(state.messages[id] ?? []), optimistic] } }));
    try {
      const saved = await apiJson<Message>(`/api/conversations/${id}/messages`, "POST", { ...body, clientMessageId });
      get().applyMessage(saved);
    } catch (error) {
      set((state) => ({
        messages: {
          ...state.messages,
          [id]: (state.messages[id] ?? []).map((item) => item.clientMessageId === clientMessageId ? { ...item, pending: false, failed: true } : item)
        }
      }));
      throw error;
    }
  },
  patchConversation: (patch) => {
    set((state) => {
      const exists = state.conversations.some((item) => item.id === patch.id);
      const conversations = exists
        ? state.conversations.map((item) => item.id === patch.id ? { ...item, ...cleanPatch(patch) } : item)
        : state.conversations;
      const detail = state.detail && state.detail.conversation.id === patch.id
        ? { ...state.detail, conversation: { ...state.detail.conversation, ...cleanPatch(patch) } }
        : state.detail;
      setUnread(conversations.reduce((sum, item) => sum + (item.unreadCount || 0), 0));
      return { conversations: sortConversations(conversations), detail };
    });
    if (!get().conversations.some((item) => item.id === patch.id)) void get().loadConversations();
  },
  applyMessage: (message) => {
    set((state) => {
      if (!state.messages[message.conversationId] && state.activeId !== message.conversationId) return state;
      const list = state.messages[message.conversationId] ?? [];
      const index = list.findIndex((item) => item.id === message.id || (message.clientMessageId && item.clientMessageId === message.clientMessageId));
      const next = [...list];
      if (index >= 0) next[index] = { ...message, pending: false };
      else next.push(message);
      next.sort((a, b) => a.createdAt.localeCompare(b.createdAt));
      return { messages: { ...state.messages, [message.conversationId]: next } };
    });
    const active = get().activeId;
    const me = useAuth.getState().me;
    if (active === message.conversationId && message.senderId !== me?.user.id && document.visibilityState === "visible")
      void apiJson(`/api/conversations/${active}/read`, "POST", { messageId: message.id });
  },
  announce: (message) => {
    const me = useAuth.getState().me;
    if (!me) return;
    const conversation = get().conversations.find((item) => item.id === message.conversationId);
    const mentioned = message.mentions?.some((mention) => mention.isAll || mention.userId === me.user.id) ?? false;
    notifyIncoming({
      messageId: message.id,
      conversationId: message.conversationId,
      senderId: message.senderId,
      myId: me.user.id,
      senderName: get().nicknames[message.senderId] || message.senderGroupNickname || message.senderName,
      preview: previewOf(message),
      type: message.type,
      muted: conversation?.isMuted ?? false,
      mentioned,
      settings: me.notifications,
      onOpen: (conversationId) => void get().open(conversationId)
    });
  },
  hideMessage: (messageId, conversationId) => set((state) => ({
    messages: { ...state.messages, [conversationId]: (state.messages[conversationId] ?? []).filter((item) => item.id !== messageId) }
  })),
  applyReactions: (payload) => set((state) => ({
    messages: {
      ...state.messages,
      [payload.conversationId]: (state.messages[payload.conversationId] ?? []).map((item) => item.id === payload.messageId ? {
        ...item,
        reactions: payload.reactions.map((reaction) => ({
          emoji: reaction.emoji,
          count: reaction.count,
          userIds: reaction.userIds,
          reactedByMe: reaction.userIds.includes(useAuth.getState().me?.user.id ?? "")
        }))
      } : item)
    }
  })),
  applyRead: (payload) => set((state) => {
    if (!state.detail || state.detail.conversation.id !== payload.conversationId) return state;
    return {
      detail: {
        ...state.detail,
        members: state.detail.members.map((member) => member.userId === payload.userId ? { ...member, lastReadAt: payload.readAt } : member)
      }
    };
  }),
  applyPin: (payload) => set((state) => ({
    messages: {
      ...state.messages,
      [payload.conversationId]: (state.messages[payload.conversationId] ?? []).map((item) => item.id === payload.messageId ? { ...item, isPinned: payload.pinned } : item)
    }
  })),
  applyPoll: (payload) => set((state) => ({
    messages: {
      ...state.messages,
      [payload.conversationId]: (state.messages[payload.conversationId] ?? []).map((item) => {
        if (item.id !== payload.messageId || !item.poll) return item;
        const me = useAuth.getState().me?.user.id;
        const options: PollOption[] = payload.options.map((option) => ({
          id: option.id,
          text: option.text,
          votes: option.userIds.length,
          votedByMe: me ? option.userIds.includes(me) : false
        }));
        return { ...item, poll: { ...item.poll, options, totalVoters: new Set(payload.options.flatMap((option) => option.userIds)).size } };
      })
    }
  })),
  setTyping: (payload) => set((state) => {
    const current = (state.typing[payload.conversationId] ?? []).filter((item) => item.userId !== payload.userId && Date.now() - item.at < 4000);
    if (payload.isTyping) current.push({ userId: payload.userId, displayName: payload.displayName, at: Date.now() });
    return { typing: { ...state.typing, [payload.conversationId]: current } };
  }),
  setOnline: (ids) => {
    const online = Object.fromEntries(ids.map((id) => [id, true]));
    set((state) => ({
      online,
      conversations: state.conversations.map((item) => item.peerUserId ? { ...item, peerOnline: !!online[item.peerUserId] } : item),
      detail: state.detail ? { ...state.detail, members: state.detail.members.map((member) => ({ ...member, isOnline: !!online[member.userId] })) } : state.detail
    }));
  },
  setUserOnline: (userId, online, lastSeenAt) => set((state) => ({
    online: { ...state.online, [userId]: online },
    conversations: state.conversations.map((item) => item.peerUserId === userId ? { ...item, peerOnline: online } : item),
    detail: state.detail ? {
      ...state.detail,
      members: state.detail.members.map((member) => member.userId === userId ? { ...member, isOnline: online, lastSeenAt: lastSeenAt ?? member.lastSeenAt } : member)
    } : state.detail
  })),
  setBranding: (branding) => useUi.getState().setBranding(branding),
  loadMenu: () => useUi.getState().loadMenu(),
  refreshActive: async () => {
    const id = get().activeId;
    if (id) await get().open(id);
  }
}));

function mergeMessages(older: Message[], newer: Message[]) {
  const map = new Map<string, Message>();
  for (const item of [...older, ...newer]) {
    const key = item.id;
    map.set(key, item);
  }
  return [...map.values()].sort((a, b) => a.createdAt.localeCompare(b.createdAt));
}

function upsertConversation(list: Conversation[], conversation: Conversation) {
  const next = list.some((item) => item.id === conversation.id)
    ? list.map((item) => item.id === conversation.id ? conversation : item)
    : [conversation, ...list];
  return sortConversations(next);
}

function sortConversations(list: Conversation[]) {
  return [...list].sort((a, b) => Number(b.isPinned) - Number(a.isPinned) || (b.lastMessageAt ?? "").localeCompare(a.lastMessageAt ?? ""));
}

function cleanPatch(patch: Partial<Conversation>) {
  const entries = Object.entries(patch).filter(([, value]) => value !== undefined);
  return Object.fromEntries(entries) as Partial<Conversation>;
}

function previewOf(message: Message) {
  if (message.isUnsent) return "Tin nhắn đã được thu hồi";
  if (message.type === "Image") return "Đã gửi một ảnh";
  if (message.type === "Video") return "Đã gửi một video";
  if (message.type === "File") return "Đã gửi một tệp";
  if (message.type === "Sticker") return "Đã gửi một sticker";
  if (message.type === "Gif") return "Đã gửi một GIF";
  if (message.type === "Poll") return "Đã tạo một bình chọn";
  return (message.content || "Tin nhắn").replace(/@\[all\]/g, "@Tất cả").replace(/@\[[^\]]+\]/g, "@Thành viên").slice(0, 140);
}

export function displayName(member: Pick<Member, "userId" | "displayName" | "groupNickname" | "privateNickname"> | { userId: string; displayName: string; groupNickname?: string | null }, nicknames = useChat.getState().nicknames) {
  return nicknames[member.userId] || ("privateNickname" in member ? member.privateNickname : undefined) || member.groupNickname || member.displayName;
}

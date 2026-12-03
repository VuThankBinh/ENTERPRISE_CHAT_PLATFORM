import { useEffect } from "react";
import { BrowserRouter, Navigate, Route, Routes, useNavigate } from "react-router-dom";
import { api } from "./api";
import { enableDesktopPush, setUnread, startNotificationEngine, unlockAudio } from "./notify";
import { startRealtime } from "./realtime";
import { applyAppearance, useAuth, useChat, useUi } from "./store";
import type { Branding } from "./types";
import { Icon } from "./ui";
import { AdminPage } from "./features/admin/AdminPage";
import { LoginPage } from "./features/auth/LoginPage";
import { ChatPage } from "./features/chat/ChatPage";
import { SettingsPage } from "./features/settings/SettingsPage";

export function App() {
  return (
    <BrowserRouter>
      <Routes>
        <Route path="/login" element={<LoginPage />} />
        <Route element={<Shell />}>
          <Route path="/" element={<ChatPage />} />
          <Route path="/settings" element={<SettingsPage />} />
          <Route path="/admin" element={<AdminPage />} />
        </Route>
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </BrowserRouter>
  );
}

function Shell() {
  const me = useAuth((state) => state.me);
  const ready = useAuth((state) => state.ready);
  const menu = useUi((state) => state.menu);
  const branding = useUi((state) => state.branding);
  const toasts = useUi((state) => state.toasts);
  const navigate = useNavigate();

  useEffect(() => {
    startNotificationEngine();
    void (async () => {
      try {
        const publicBranding = await api<Branding>("/api/public/branding");
        useUi.getState().setBranding(publicBranding);
      } catch { /* giữ giao diện mặc định */ }
      const { refreshSession } = await import("./api");
      const auth = await refreshSession();
      if (!auth) useAuth.setState({ ready: true, me: null });
    })();
  }, []);

  useEffect(() => {
    if (!me || me.user.mustChangePassword) return;
    applyAppearance(me);
    void useChat.getState().loadConversations();
    void useChat.getState().loadNicknames();
    void useUi.getState().loadMenu();
    const stop = startRealtime();
    const unsubscribe = useChat.subscribe((state) => setUnread(state.conversations.reduce((sum, item) => sum + item.unreadCount, 0)));
    const onMessage = (event: MessageEvent) => {
      if (event.data?.type === "open-conversation" && event.data.conversationId) {
        navigate(`/?c=${event.data.conversationId}`);
        void useChat.getState().open(event.data.conversationId);
      }
    };
    navigator.serviceWorker?.addEventListener("message", onMessage);
    return () => {
      stop();
      unsubscribe();
      navigator.serviceWorker?.removeEventListener("message", onMessage);
    };
  }, [me?.user.id, me?.user.mustChangePassword, navigate]);

  if (!ready) return <FullScreen><p>Đang kết nối Internal Connect...</p></FullScreen>;
  if (!me) return <Navigate to="/login" replace />;
  if (me.user.mustChangePassword) return <LoginPage forcePassword />;

  return (
    <div className="flex h-full" onPointerDown={unlockAudio}>
      <nav className="flex w-[76px] flex-col items-center gap-2 border-r border-[var(--line)] bg-[var(--panel)] py-3">
        <button className="mb-2 h-11 w-11 overflow-hidden rounded-2xl" onClick={() => navigate("/")} title={branding.systemName}>
          {branding.appIconUrl || branding.logoUrl ? <img src={branding.appIconUrl || branding.logoUrl || ""} alt="" className="h-full w-full object-cover" /> : <span className="flex h-full w-full items-center justify-center bg-[var(--primary)] text-white"><Icon name="MessageCircle" /></span>}
        </button>
        {menu.map((item) => (
          <button key={item.id} title={item.label} onClick={() => navigate(item.route)} className="flex h-11 w-11 items-center justify-center rounded-2xl hover:bg-[var(--hover)]">
            <Icon name={item.iconName} />
          </button>
        ))}
        <button className="mt-auto" title="Tài khoản" onClick={() => navigate("/settings")}>
          <span className="flex h-11 w-11 items-center justify-center overflow-hidden rounded-full bg-[var(--soft)]">
            {me.user.avatarUrl ? <img src={me.user.avatarUrl} alt="" className="h-full w-full object-cover" /> : me.user.displayName.charAt(0)}
          </span>
        </button>
      </nav>
      <div className="min-w-0 flex-1">
        <Routes>
          <Route path="/" element={<ChatPage />} />
          <Route path="/settings" element={<SettingsPage />} />
          <Route path="/admin" element={me.user.role === "Admin" ? <AdminPage /> : <Navigate to="/" replace />} />
        </Routes>
      </div>
      <div className="pointer-events-none fixed bottom-4 right-4 z-50 flex flex-col gap-2">
        {toasts.map((toast) => <div key={toast.id} className="pointer-events-auto rounded-xl bg-slate-900 px-4 py-2 text-sm text-white shadow-lg">{toast.text}</div>)}
      </div>
      <button className="hidden" onClick={() => void enableDesktopPush()} />
    </div>
  );
}

function FullScreen({ children }: { children: React.ReactNode }) {
  return <div className="grid h-full place-items-center text-[var(--muted)]">{children}</div>;
}

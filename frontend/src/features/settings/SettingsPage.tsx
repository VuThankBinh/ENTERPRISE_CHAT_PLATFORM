import { FormEvent, useEffect, useState } from "react";
import { api, apiJson } from "../../api";
import { playSound } from "../../notify";
import { enableDesktopPush } from "../../notify";
import { applyAppearance, useAuth, useUi } from "../../store";
import type { Me, SessionInfo } from "../../types";
import { buttonClass, Field, inputClass, quietButton } from "../../ui";

export function SettingsPage() {
  const me = useAuth((state) => state.me)!;
  const toast = useUi((state) => state.toast);
  const [profile, setProfile] = useState(me.user);
  const [settings, setSettings] = useState(me.settings);
  const [notes, setNotes] = useState(me.notifications);
  const [sessions, setSessions] = useState<SessionInfo[]>([]);
  const [currentPassword, setCurrentPassword] = useState("");
  const [newPassword, setNewPassword] = useState("");

  useEffect(() => { void api<SessionInfo[]>("/api/auth/sessions").then(setSessions); }, []);

  async function saveProfile(event: FormEvent) {
    event.preventDefault();
    const next = await apiJson<Me>("/api/me", "PUT", { displayName: profile.displayName, phone: profile.phone, department: profile.department, jobTitle: profile.jobTitle, bio: profile.bio });
    useAuth.getState().patchMe(next);
    toast("Đã lưu hồ sơ");
  }

  async function saveAppearance(event: FormEvent) {
    event.preventDefault();
    const next = await apiJson<Me["settings"]>("/api/me/settings", "PUT", settings);
    const updated = { ...useAuth.getState().me!, settings: next };
    useAuth.getState().patchMe(updated);
    applyAppearance(updated);
    toast("Đã lưu giao diện cá nhân");
  }

  return (
    <div className="scroll h-full overflow-auto bg-[var(--bg)] p-6">
      <div className="mx-auto grid max-w-5xl gap-6 lg:grid-cols-2">
        <form onSubmit={saveProfile} className="rounded-3xl bg-[var(--panel)] p-5">
          <h2 className="mb-4 text-lg font-semibold">Hồ sơ</h2>
          <div className="mb-3 flex items-center gap-3">
            {me.user.avatarUrl && <img src={me.user.avatarUrl} alt="" className="h-16 w-16 rounded-full object-cover" />}
            <label className={quietButton}>Đổi ảnh<input hidden type="file" accept="image/*" onChange={async (event) => { const file = event.target.files?.[0]; if (!file) return; const body = new FormData(); body.append("file", file); const uploaded = await api<{ id: string }>("/api/files?purpose=avatar", { method: "POST", body }); const next = await apiJson<Me>("/api/me/avatar", "PUT", { fileId: uploaded.id }); useAuth.getState().patchMe(next); }} /></label>
          </div>
          <Field label="Tên hiển thị"><input className={inputClass} value={profile.displayName} onChange={(event) => setProfile({ ...profile, displayName: event.target.value })} /></Field>
          <Field label="Số điện thoại"><input className={inputClass} value={profile.phone || ""} onChange={(event) => setProfile({ ...profile, phone: event.target.value })} /></Field>
          <Field label="Phòng ban"><input className={inputClass} value={profile.department || ""} onChange={(event) => setProfile({ ...profile, department: event.target.value })} /></Field>
          <Field label="Chức danh"><input className={inputClass} value={profile.jobTitle || ""} onChange={(event) => setProfile({ ...profile, jobTitle: event.target.value })} /></Field>
          <Field label="Giới thiệu"><textarea className={inputClass} value={profile.bio || ""} onChange={(event) => setProfile({ ...profile, bio: event.target.value })} /></Field>
          <button className={buttonClass}>Lưu hồ sơ</button>
        </form>
        <form onSubmit={saveAppearance} className="rounded-3xl bg-[var(--panel)] p-5">
          <h2 className="mb-4 text-lg font-semibold">Giao diện của tôi</h2>
          <p className="mb-3 text-sm text-[var(--muted)]">Các màu này chỉ áp dụng cho tài khoản của bạn.</p>
          <Field label="Chế độ"><select className={inputClass} value={settings.theme} onChange={(event) => setSettings({ ...settings, theme: event.target.value })}><option value="light">Sáng</option><option value="dark">Tối</option></select></Field>
          <Field label="Màu chủ đạo"><input type="color" value={settings.primaryColor || "#0084FF"} onChange={(event) => setSettings({ ...settings, primaryColor: event.target.value })} /></Field>
          <Field label="Màu bong bóng đã gửi"><input type="color" value={settings.sentBubbleColor || "#0084FF"} onChange={(event) => setSettings({ ...settings, sentBubbleColor: event.target.value })} /></Field>
          <Field label="Màu bong bóng nhận"><input type="color" value={settings.receivedBubbleColor || "#F0F2F5"} onChange={(event) => setSettings({ ...settings, receivedBubbleColor: event.target.value })} /></Field>
          <div className="flex gap-2"><button className={buttonClass}>Lưu</button><button type="button" className={quietButton} onClick={async () => { const next = await api<Me["settings"]>("/api/me/settings/reset", { method: "POST" }); const updated = { ...useAuth.getState().me!, settings: next }; useAuth.getState().patchMe(updated); setSettings(next); applyAppearance(updated); }}>Khôi phục mặc định</button></div>
        </form>
        <form className="rounded-3xl bg-[var(--panel)] p-5" onSubmit={async (event) => { event.preventDefault(); const next = await apiJson<Me["notifications"]>("/api/me/notifications", "PUT", notes); useAuth.getState().patchMe({ ...useAuth.getState().me!, notifications: next }); toast("Đã lưu thông báo"); }}>
          <h2 className="mb-4 text-lg font-semibold">Thông báo</h2>
          <Toggle label="Bật thông báo âm thanh và desktop" checked={notes.systemEnabled} onChange={(value) => setNotes({ ...notes, systemEnabled: value })} />
          <Toggle label="Âm thanh" checked={notes.soundEnabled} onChange={(value) => setNotes({ ...notes, soundEnabled: value })} />
          <Field label="Kiểu âm thanh"><select className={inputClass} value={notes.soundId} onChange={(event) => setNotes({ ...notes, soundId: event.target.value })}><option value="ting">Ting</option><option value="pop">Pop</option><option value="chime">Chime</option></select></Field>
          <Field label="Âm lượng"><input type="range" min="0" max="1" step="0.05" value={notes.volume} onChange={(event) => setNotes({ ...notes, volume: Number(event.target.value) })} /></Field>
          <button type="button" className={`${quietButton} mb-3`} onClick={() => playSound(notes.soundId, notes.volume)}>Nghe thử</button>
          <Toggle label="Thông báo desktop" checked={notes.desktopEnabled} onChange={(value) => setNotes({ ...notes, desktopEnabled: value })} />
          <Toggle label="Xem trước nội dung" checked={notes.previewEnabled} onChange={(value) => setNotes({ ...notes, previewEnabled: value })} />
          <Field label="Không làm phiền"><select className={inputClass} value={notes.doNotDisturb ? notes.doNotDisturbUntil ? "timed" : "on" : "off"} onChange={(event) => {
            const mode = event.target.value;
            if (mode === "off") setNotes({ ...notes, doNotDisturb: false, doNotDisturbUntil: null });
            if (mode === "on") setNotes({ ...notes, doNotDisturb: true, doNotDisturbUntil: null });
            if (mode === "timed") setNotes({ ...notes, doNotDisturb: true, doNotDisturbUntil: new Date(Date.now() + 3600_000).toISOString() });
          }}><option value="off">Tắt</option><option value="timed">Trong 1 giờ</option><option value="on">Cho đến khi tắt</option></select></Field>
          <div className="flex gap-2"><button className={buttonClass}>Lưu thông báo</button><button type="button" className={quietButton} onClick={() => void enableDesktopPush().then((ok) => toast(ok ? "Đã bật thông báo trình duyệt" : "Trình duyệt chưa cấp quyền"))}>Cấp quyền desktop</button></div>
        </form>
        <form className="rounded-3xl bg-[var(--panel)] p-5" onSubmit={async (event) => { event.preventDefault(); await useAuth.getState().changePassword(currentPassword, newPassword); setCurrentPassword(""); setNewPassword(""); toast("Đã đổi mật khẩu"); }}>
          <h2 className="mb-4 text-lg font-semibold">Mật khẩu và phiên</h2>
          <Field label="Mật khẩu hiện tại"><input className={inputClass} type="password" value={currentPassword} onChange={(event) => setCurrentPassword(event.target.value)} required /></Field>
          <Field label="Mật khẩu mới"><input className={inputClass} type="password" value={newPassword} onChange={(event) => setNewPassword(event.target.value)} required /></Field>
          <button className={buttonClass}>Đổi mật khẩu</button>
          <div className="mt-4 space-y-2">{sessions.map((session) => <div key={session.id} className="flex items-center gap-2 text-sm"><span className="min-w-0 flex-1 truncate">{session.userAgent || "Thiết bị"} · {session.ipAddress}{session.isCurrent ? " · phiên này" : ""}</span>{!session.isRevoked && !session.isCurrent && <button type="button" onClick={() => void api(`/api/auth/sessions/${session.id}`, { method: "DELETE" }).then(() => api<SessionInfo[]>("/api/auth/sessions").then(setSessions))}>Thu hồi</button>}</div>)}</div>
          <button type="button" className={`${quietButton} mt-4`} onClick={() => void useAuth.getState().logout()}>Đăng xuất</button>
        </form>
      </div>
    </div>
  );
}

function Toggle({ label, checked, onChange }: { label: string; checked: boolean; onChange: (value: boolean) => void }) {
  return <label className="mb-3 flex items-center justify-between text-sm"><span>{label}</span><input type="checkbox" checked={checked} onChange={(event) => onChange(event.target.checked)} /></label>;
}

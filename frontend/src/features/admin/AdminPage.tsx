import { FormEvent, useEffect, useState } from "react";
import { api, apiJson } from "../../api";
import { formatBytes } from "../../format";
import { useUi } from "../../store";
import type { Branding, MenuItem, Page } from "../../types";
import { buttonClass, Field, Icon, inputClass, quietButton } from "../../ui";

interface Stats { totalUsers: number; onlineUsers: number; totalMessages: number; totalGroups: number; storageBytes: number; messagesLast7Days: { day: string; count: number }[]; }
interface AdminUser { id: string; email: string; displayName: string; role: string; isLocked: boolean; department?: string; jobTitle?: string; isOnline: boolean; }
interface AdminGroup { id: string; name?: string; memberCount: number; messageCount: number; lastMessageAt?: string; }
interface AdminFile { id: string; name: string; contentType: string; size: number; purpose: string; uploadedBy: string; createdAt: string; }
interface Audit { id: string; actor?: string; action: string; details?: string; createdAt: string; }
interface Storage { totalBytes: number; fileCount: number; maxUploadMb: number; byPurpose: { purpose: string; count: number; bytes: number }[]; }

export function AdminPage() {
  const [tab, setTab] = useState("overview");
  const tabs = [["overview", "Tổng quan"], ["users", "Tài khoản"], ["groups", "Nhóm"], ["files", "Tệp"], ["audit", "Nhật ký"], ["appearance", "Giao diện"]];
  return (
    <div className="scroll h-full overflow-auto p-6">
      <h1 className="mb-4 text-2xl font-semibold">Quản trị hệ thống</h1>
      <div className="mb-4 flex flex-wrap gap-2">{tabs.map(([id, label]) => <button key={id} className={`${quietButton} ${tab === id ? "bg-[var(--soft)]" : ""}`} onClick={() => setTab(id)}>{label}</button>)}</div>
      {tab === "overview" && <Overview />}
      {tab === "users" && <Users />}
      {tab === "groups" && <Groups />}
      {tab === "files" && <Files />}
      {tab === "audit" && <Audits />}
      {tab === "appearance" && <Appearance />}
    </div>
  );
}

function Overview() {
  const [stats, setStats] = useState<Stats | null>(null);
  const [storage, setStorage] = useState<Storage | null>(null);
  useEffect(() => { void api<Stats>("/api/admin/stats").then(setStats); void api<Storage>("/api/admin/storage").then(setStorage); }, []);
  if (!stats || !storage) return <p>Đang tải số liệu...</p>;
  const max = Math.max(...stats.messagesLast7Days.map((item) => item.count), 1);
  return (
    <div>
      <div className="grid gap-3 md:grid-cols-4">
        <Card label="Người dùng" value={stats.totalUsers} />
        <Card label="Đang online" value={stats.onlineUsers} />
        <Card label="Tin nhắn" value={stats.totalMessages} />
        <Card label="Nhóm" value={stats.totalGroups} />
      </div>
      <div className="mt-4 rounded-3xl bg-[var(--panel)] p-4">
        <h2 className="mb-3 font-semibold">Tin nhắn 7 ngày</h2>
        <div className="flex h-36 items-end gap-2">{stats.messagesLast7Days.map((item) => <div key={item.day} className="flex flex-1 flex-col items-center gap-1"><div className="w-full rounded-t-lg bg-[var(--primary)]" style={{ height: `${Math.max(8, item.count / max * 100)}%` }} /><span className="text-[10px] text-[var(--muted)]">{new Date(item.day).toLocaleDateString("vi-VN", { day: "2-digit", month: "2-digit" })}</span></div>)}</div>
      </div>
      <div className="mt-4 rounded-3xl bg-[var(--panel)] p-4">
        <h2 className="font-semibold">Dung lượng {formatBytes(storage.totalBytes)} / {storage.fileCount} tệp</h2>
        <p className="text-sm text-[var(--muted)]">Giới hạn tải lên hiện tại: {storage.maxUploadMb} MB</p>
        <form className="mt-3 flex gap-2" onSubmit={async (event) => { event.preventDefault(); const data = new FormData(event.currentTarget); setStorage(await apiJson("/api/admin/storage", "PUT", { maxMb: Number(data.get("maxMb")) })); }}>
          <input className={inputClass} name="maxMb" type="number" min={1} max={200} defaultValue={storage.maxUploadMb} />
          <button className={buttonClass}>Cập nhật</button>
        </form>
      </div>
    </div>
  );
}

function Card({ label, value }: { label: string; value: number }) {
  return <div className="rounded-3xl bg-[var(--panel)] p-4"><div className="text-sm text-[var(--muted)]">{label}</div><div className="text-2xl font-semibold">{value}</div></div>;
}

function Users() {
  const [page, setPage] = useState<Page<AdminUser> | null>(null);
  const [query, setQuery] = useState("");
  const [form, setForm] = useState({ email: "", displayName: "", password: "", role: "User", department: "", jobTitle: "" });
  async function load(q = query) { setPage(await api(`/api/admin/users?q=${encodeURIComponent(q)}&page=1&pageSize=30`)); }
  useEffect(() => { void load(); }, []);
  return (
    <div className="grid gap-4 lg:grid-cols-[1fr_320px]">
      <div className="rounded-3xl bg-[var(--panel)] p-4">
        <input className={`${inputClass} mb-3`} placeholder="Tìm tài khoản" value={query} onChange={(event) => { setQuery(event.target.value); void load(event.target.value); }} />
        {page?.items.map((user) => (
          <div key={user.id} className="flex items-center gap-2 border-t border-[var(--line)] py-2 text-sm">
            <div className="min-w-0 flex-1"><b>{user.displayName}</b><div className="truncate text-[var(--muted)]">{user.email} · {user.role}{user.isOnline ? " · online" : ""}</div></div>
            <button onClick={() => void api(`/api/admin/users/${user.id}/lock`, { method: "PUT", body: JSON.stringify({ locked: !user.isLocked }), headers: { "Content-Type": "application/json" } }).then(() => load())}>{user.isLocked ? "Mở khóa" : "Khóa"}</button>
            <button onClick={() => void apiJson(`/api/admin/users/${user.id}/role`, "PUT", { role: user.role === "Admin" ? "User" : "Admin" }).then(() => load())}>Đổi quyền</button>
            <button onClick={() => void api(`/api/admin/users/${user.id}`, { method: "DELETE" }).then(() => load())}>Xóa</button>
          </div>
        ))}
      </div>
      <form className="rounded-3xl bg-[var(--panel)] p-4" onSubmit={async (event) => { event.preventDefault(); await apiJson("/api/admin/users", "POST", form); setForm({ email: "", displayName: "", password: "", role: "User", department: "", jobTitle: "" }); await load(); }}>
        <h2 className="mb-3 font-semibold">Tạo tài khoản</h2>
        <Field label="Email"><input className={inputClass} value={form.email} onChange={(event) => setForm({ ...form, email: event.target.value })} required /></Field>
        <Field label="Tên"><input className={inputClass} value={form.displayName} onChange={(event) => setForm({ ...form, displayName: event.target.value })} required /></Field>
        <Field label="Mật khẩu tạm"><input className={inputClass} value={form.password} onChange={(event) => setForm({ ...form, password: event.target.value })} required /></Field>
        <Field label="Vai trò"><select className={inputClass} value={form.role} onChange={(event) => setForm({ ...form, role: event.target.value })}><option>User</option><option>Admin</option></select></Field>
        <button className={buttonClass}>Tạo</button>
      </form>
    </div>
  );
}

function Groups() {
  const [page, setPage] = useState<Page<AdminGroup> | null>(null);
  useEffect(() => { void api<Page<AdminGroup>>("/api/admin/groups").then(setPage); }, []);
  return <div className="rounded-3xl bg-[var(--panel)] p-4">{page?.items.map((group) => <div key={group.id} className="border-t border-[var(--line)] py-2 text-sm"><b>{group.name || "Nhóm"}</b><div className="text-[var(--muted)]">{group.memberCount} thành viên · {group.messageCount} tin nhắn</div></div>)}</div>;
}

function Files() {
  const [page, setPage] = useState<Page<AdminFile> | null>(null);
  useEffect(() => { void api<Page<AdminFile>>("/api/admin/files").then(setPage); }, []);
  return <div className="rounded-3xl bg-[var(--panel)] p-4">{page?.items.map((file) => <div key={file.id} className="flex gap-2 border-t border-[var(--line)] py-2 text-sm"><span className="min-w-0 flex-1 truncate">{file.name}</span><span>{formatBytes(file.size)}</span><span className="text-[var(--muted)]">{file.purpose}</span><span>{file.uploadedBy}</span></div>)}</div>;
}

function Audits() {
  const [page, setPage] = useState<Page<Audit> | null>(null);
  useEffect(() => { void api<Page<Audit>>("/api/admin/audit").then(setPage); }, []);
  return <div className="rounded-3xl bg-[var(--panel)] p-4">{page?.items.map((row) => <div key={row.id} className="border-t border-[var(--line)] py-2 text-sm"><b>{row.action}</b> · {row.actor || "Hệ thống"}<div className="text-[var(--muted)]">{new Date(row.createdAt).toLocaleString("vi-VN")} {row.details || ""}</div></div>)}</div>;
}

function Appearance() {
  const branding = useUi((state) => state.branding);
  const [draft, setDraft] = useState<Branding>(branding);
  const [menu, setMenu] = useState<MenuItem[]>([]);
  const [icons, setIcons] = useState<string[]>([]);
  const [selectedMenu, setSelectedMenu] = useState<string>("");
  useEffect(() => {
    void api<Branding>("/api/admin/appearance").then(setDraft);
    void api<MenuItem[]>("/api/admin/menu").then((items) => { setMenu(items); setSelectedMenu(items[0]?.id ?? ""); });
    void api<string[]>("/api/admin/icons").then(setIcons);
  }, []);
  async function upload(kind: string, file?: File) {
    if (!file) return;
    const body = new FormData();
    body.append("file", file);
    const uploaded = await api<{ id: string }>("/api/files?purpose=branding", { method: "POST", body });
    const next = await apiJson<Branding>("/api/admin/appearance/asset", "POST", { kind, fileId: uploaded.id });
    setDraft(next);
    useUi.getState().setBranding(next);
  }
  async function save(event: FormEvent) {
    event.preventDefault();
    const next = await apiJson<Branding>("/api/admin/appearance", "PUT", { systemName: draft.systemName, primaryColor: draft.primaryColor, secondaryColor: draft.secondaryColor, notificationIcon: draft.notificationIcon, iconSet: "lucide" });
    setDraft(next);
    useUi.getState().setBranding(next);
    if (menu.length) await apiJson("/api/admin/menu", "PUT", { items: menu.map((item) => ({ id: item.id, label: item.label, iconName: item.iconName, sortOrder: item.sortOrder, isVisible: item.isVisible })) });
    await useUi.getState().loadMenu();
  }
  const current = menu.find((item) => item.id === selectedMenu);
  return (
    <form onSubmit={save} className="grid gap-4 lg:grid-cols-[1fr_320px]">
      <div className="rounded-3xl bg-[var(--panel)] p-4">
        <Field label="Tên hệ thống"><input className={inputClass} value={draft.systemName} onChange={(event) => setDraft({ ...draft, systemName: event.target.value })} /></Field>
        <div className="grid grid-cols-2 gap-3">
          <Field label="Màu chủ đạo"><input type="color" value={draft.primaryColor} onChange={(event) => setDraft({ ...draft, primaryColor: event.target.value })} /></Field>
          <Field label="Màu phụ"><input type="color" value={draft.secondaryColor} onChange={(event) => setDraft({ ...draft, secondaryColor: event.target.value })} /></Field>
        </div>
        {[["logo", "Logo"], ["favicon", "Favicon"], ["appIcon", "Icon ứng dụng"], ["loginLogo", "Logo đăng nhập"]].map(([kind, label]) => <label key={kind} className={`${quietButton} mr-2 inline-flex`}>{label}<input hidden type="file" accept="image/*" onChange={(event) => void upload(kind, event.target.files?.[0])} /></label>)}
        <Field label="Icon thông báo"><select className={inputClass} value={draft.notificationIcon} onChange={(event) => setDraft({ ...draft, notificationIcon: event.target.value })}>{icons.map((icon) => <option key={icon}>{icon}</option>)}</select></Field>
        <h3 className="mb-2 mt-4 font-semibold">Menu</h3>
        {menu.map((item) => <button type="button" key={item.id} className={`${quietButton} mr-2 ${item.id === selectedMenu ? "bg-[var(--soft)]" : ""}`} onClick={() => setSelectedMenu(item.id)}><Icon name={item.iconName} /> {item.label}</button>)}
        {current && <div className="mt-3"><Field label="Nhãn"><input className={inputClass} value={current.label} onChange={(event) => setMenu(menu.map((item) => item.id === current.id ? { ...item, label: event.target.value } : item))} /></Field><div className="grid max-h-48 grid-cols-6 gap-1 overflow-auto">{icons.map((icon) => <button type="button" key={icon} title={icon} className={`rounded-lg p-2 ${current.iconName === icon ? "bg-[var(--soft)]" : "hover:bg-[var(--hover)]"}`} onClick={() => setMenu(menu.map((item) => item.id === current.id ? { ...item, iconName: icon } : item))}><Icon name={icon} /></button>)}</div></div>}
        <div className="mt-4 flex gap-2"><button className={buttonClass}>Áp dụng</button><button type="button" className={quietButton} onClick={async () => { const next = await api<Branding>("/api/admin/appearance/reset", { method: "POST" }); setDraft(next); useUi.getState().setBranding(next); setMenu(await api("/api/admin/menu")); await useUi.getState().loadMenu(); }}>Khôi phục mặc định</button></div>
      </div>
      <div className="rounded-3xl p-4" style={{ background: "var(--panel)", borderTop: `6px solid ${draft.primaryColor}` }}>
        <div className="mb-3 flex items-center gap-2">{draft.logoUrl ? <img src={draft.logoUrl} alt="" className="h-10 w-10 rounded-xl object-cover" /> : <span className="grid h-10 w-10 place-items-center rounded-xl text-white" style={{ background: draft.primaryColor }}><Icon name={draft.notificationIcon} /></span>}<b>{draft.systemName}</b></div>
        <div className="rounded-2xl p-3" style={{ background: draft.secondaryColor }}>
          <div className="ml-auto w-fit rounded-2xl px-3 py-2 text-white" style={{ background: draft.primaryColor }}>Bản xem trước</div>
          <div className="mt-2 w-fit rounded-2xl bg-white/80 px-3 py-2 text-slate-800">Tin nhắn nhận</div>
        </div>
        <p className="mt-3 text-xs text-[var(--muted)]">Xem trước trước khi áp dụng cho toàn bộ người dùng.</p>
      </div>
    </form>
  );
}

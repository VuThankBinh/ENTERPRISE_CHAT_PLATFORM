import * as icons from "lucide-react";

export function Icon({ name, size = 20 }: { name?: string | null; size?: number }) {
  const library = icons as unknown as Record<string, React.ComponentType<{ size?: number }>>;
  const Component = (name && library[name]) || icons.Circle;
  return <Component size={size} />;
}

export function Avatar({ name, url, online, size = 40 }: { name: string; url?: string | null; online?: boolean; size?: number }) {
  const letter = (name || "?").trim().charAt(0).toUpperCase();
  return (
    <span className="relative inline-flex shrink-0" style={{ width: size, height: size }}>
      {url ? (
        <img src={url} alt="" className="h-full w-full rounded-full object-cover" />
      ) : (
        <span className="flex h-full w-full items-center justify-center rounded-full bg-[var(--soft)] font-semibold text-[var(--primary)]" style={{ fontSize: size * 0.38 }}>
          {letter}
        </span>
      )}
      {online && <span className="absolute bottom-0 right-0 h-3 w-3 rounded-full border-2 border-[var(--panel)] bg-emerald-500" />}
    </span>
  );
}

export function Modal({ title, children, onClose }: { title: string; children: React.ReactNode; onClose: () => void }) {
  return (
    <div className="fixed inset-0 z-50 flex items-center justify-center bg-black/40 p-4" onMouseDown={onClose}>
      <div className="max-h-[86vh] w-full max-w-lg overflow-auto rounded-2xl bg-[var(--panel)] p-5 shadow-[var(--shadow)]" onMouseDown={(event) => event.stopPropagation()}>
        <div className="mb-4 flex items-center justify-between">
          <h2 className="text-lg font-semibold">{title}</h2>
          <button onClick={onClose} className="rounded-full p-1 hover:bg-[var(--hover)]" aria-label="Đóng"><Icon name="X" /></button>
        </div>
        {children}
      </div>
    </div>
  );
}

export function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className="mb-3 block text-sm">
      <span className="mb-1 block text-[var(--muted)]">{label}</span>
      {children}
    </label>
  );
}

export const inputClass = "w-full rounded-xl border border-[var(--line)] bg-transparent px-3 py-2 outline-none focus:border-[var(--primary)]";
export const buttonClass = "rounded-xl bg-[var(--primary)] px-4 py-2 font-medium text-white disabled:opacity-50";
export const quietButton = "rounded-xl px-3 py-2 hover:bg-[var(--hover)]";

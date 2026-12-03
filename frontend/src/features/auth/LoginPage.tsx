import { FormEvent, useEffect, useState } from "react";
import { useNavigate } from "react-router-dom";
import { api } from "../../api";
import { useAuth, useUi } from "../../store";
import type { Branding } from "../../types";
import { buttonClass, inputClass } from "../../ui";

export function LoginPage({ forcePassword = false }: { forcePassword?: boolean }) {
  const branding = useUi((state) => state.branding);
  const login = useAuth((state) => state.login);
  const changePassword = useAuth((state) => state.changePassword);
  const navigate = useNavigate();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [nextPassword, setNextPassword] = useState("");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    void api<Branding>("/api/public/branding").then((value) => useUi.getState().setBranding(value)).catch(() => undefined);
  }, []);

  async function onSubmit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError("");
    try {
      if (forcePassword) {
        await changePassword(password, nextPassword);
        navigate("/");
      } else {
        await login(email.trim(), password);
        navigate("/");
      }
    } catch (err) {
      setError(err instanceof Error ? err.message : "Không đăng nhập được.");
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="grid min-h-full place-items-center px-4">
      <form onSubmit={onSubmit} className="w-full max-w-md rounded-3xl bg-[var(--panel)] p-8 shadow-[var(--shadow)]">
        <div className="mb-6 flex flex-col items-center text-center">
          {branding.loginLogoUrl || branding.logoUrl ? (
            <img src={branding.loginLogoUrl || branding.logoUrl || ""} alt="" className="mb-3 h-16 w-16 rounded-2xl object-cover" />
          ) : (
            <div className="mb-3 grid h-16 w-16 place-items-center rounded-2xl bg-[var(--primary)] text-2xl font-semibold text-white">IC</div>
          )}
          <h1 className="text-2xl font-semibold">{branding.systemName}</h1>
          <p className="mt-1 text-sm text-[var(--muted)]">{forcePassword ? "Hãy đổi mật khẩu trước khi tiếp tục." : "Đăng nhập để nhắn tin nội bộ."}</p>
        </div>
        {!forcePassword && <input className={`${inputClass} mb-3`} placeholder="Email" type="email" value={email} onChange={(event) => setEmail(event.target.value)} required />}
        <input className={`${inputClass} mb-3`} placeholder={forcePassword ? "Mật khẩu hiện tại" : "Mật khẩu"} type="password" value={password} onChange={(event) => setPassword(event.target.value)} required />
        {forcePassword && <input className={`${inputClass} mb-3`} placeholder="Mật khẩu mới" type="password" value={nextPassword} onChange={(event) => setNextPassword(event.target.value)} required />}
        {error && <p className="mb-3 text-sm text-[var(--danger)]">{error}</p>}
        <button className={`${buttonClass} w-full`} disabled={busy}>{busy ? "Đang xử lý..." : forcePassword ? "Đổi mật khẩu" : "Đăng nhập"}</button>
      </form>
    </div>
  );
}

import type { AuthResponse } from "./types";

export const session = {
  token: "",
  onAuth: null as ((auth: AuthResponse) => void) | null
};

export class ApiError extends Error {
  code?: string;
  status: number;
  constructor(message: string, status: number, code?: string) {
    super(message);
    this.status = status;
    this.code = code;
  }
}

let refreshTask: Promise<AuthResponse | null> | null = null;

export async function refreshSession(): Promise<AuthResponse | null> {
  if (!refreshTask) {
    refreshTask = (async () => {
      const response = await fetch("/api/auth/refresh", {
        method: "POST",
        credentials: "include",
        headers: { "X-Internal-Connect": "1" }
      });
      if (!response.ok) return null;
      const data = (await response.json()) as AuthResponse;
      session.token = data.accessToken;
      session.onAuth?.(data);
      return data;
    })().finally(() => {
      refreshTask = null;
    });
  }
  return refreshTask;
}

export async function api<T>(path: string, options: RequestInit = {}, retry = true): Promise<T> {
  const headers = new Headers(options.headers);
  headers.set("X-Internal-Connect", "1");
  if (session.token) headers.set("Authorization", `Bearer ${session.token}`);
  if (options.body && !(options.body instanceof FormData) && !headers.has("Content-Type"))
    headers.set("Content-Type", "application/json");
  const response = await fetch(path, { ...options, headers, credentials: "include" });
  if (response.status === 401 && retry && !path.includes("/api/auth/login") && !path.includes("/api/auth/refresh")) {
    const renewed = await refreshSession();
    if (renewed) return api<T>(path, options, false);
  }
  if (response.status === 204) return undefined as T;
  const text = await response.text();
  const data = text ? JSON.parse(text) : {};
  if (!response.ok) throw new ApiError(data.message || "Yêu cầu thất bại", response.status, data.code);
  return data as T;
}

export function apiJson<T>(path: string, method: string, body?: unknown) {
  return api<T>(path, { method, body: body === undefined ? undefined : JSON.stringify(body) });
}

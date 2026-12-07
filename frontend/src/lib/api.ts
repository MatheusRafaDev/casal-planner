/**
 * Cliente HTTP central que fala com a API .NET do CasalPlanner.
 * Usa somente cookies HttpOnly, normaliza erros e devolve JSON tipado.
 */

export const API_BASE_URL = import.meta.env.VITE_API_BASE_URL as string | undefined;

export class ApiError extends Error {
  status: number;
  data: unknown;
  constructor(message: string, status: number, data: unknown) {
    super(message);
    this.status = status;
    this.data = data;
  }
}

/** Base resolvida: string vazia (relativo) quando a env não está definida. */
function resolveBaseUrl(): string {
  // Local Vite requests go through its /api proxy to the local .NET API.
  if (import.meta.env.DEV && typeof window !== "undefined") return "";

  // Em produção, a Vercel encaminha /api para o backend no mesmo domínio,
  // evitando que navegadores móveis bloqueiem os cookies de sessão cross-site.
  if (import.meta.env.PROD && typeof window !== "undefined") return "";
  return API_BASE_URL && API_BASE_URL !== "undefined" ? API_BASE_URL : "";
}

/** Origin seguro em SSR, onde `window` não existe. */
function currentOrigin(): string {
  return typeof window !== "undefined" ? window.location.origin : "http://localhost";
}

function isMobileClient(): boolean {
  if (typeof window === "undefined") return false;
  return (
    window.innerWidth <= 768 ||
    /Android|iPhone|iPad|iPod|webOS|BlackBerry|IEMobile|Opera Mini/i.test(navigator.userAgent) ||
    window.matchMedia("(display-mode: standalone)").matches
  );
}

let refreshInFlight: Promise<"ok" | "expired" | "network-error"> | null = null;
let sessionExpired = false;

export function resetSessionExpired(): void {
  sessionExpired = false;
}

function notifySessionExpired(): void {
  sessionExpired = true;
  if (typeof window !== "undefined") {
    try {
      localStorage.removeItem("cp_cached_user");
      document.cookie = "cp_has_session=; path=/; expires=Thu, 01 Jan 1970 00:00:00 GMT; max-age=0";
    } catch {
      // ignorar possíveis erros de storage
    }
    window.dispatchEvent(new CustomEvent("casal:session-expired"));
  }
}

async function refreshSession(): Promise<"ok" | "expired" | "network-error"> {
  if (sessionExpired) return "expired";

  if (!refreshInFlight) {
    const refreshUrl = new URL(`${resolveBaseUrl()}/api/auth/refresh`, currentOrigin()).toString();
    refreshInFlight = fetch(refreshUrl, {
      method: "POST",
      credentials: "include",
      headers: {
        Accept: "application/json",
        ...(isMobileClient() ? { "X-Client-Type": "mobile" } : {}),
      },
    })
      .then((response) => {
        if (!response.ok) {
          notifySessionExpired();
          return "expired" as const;
        }
        sessionExpired = false;
        return "ok" as const;
      })
      .catch(() => "network-error" as const)
      .finally(() => {
        refreshInFlight = null;
      });
  }

  return refreshInFlight;
}

export interface ApiOptions extends Omit<RequestInit, "body" | "headers"> {
  body?: unknown;
  headers?: Record<string, string>;
  query?: Record<string, string | number | boolean | undefined>;
}

export async function api<T = unknown>(path: string, opts: ApiOptions = {}): Promise<T> {
  const { body, headers = {}, query, ...rest } = opts;

  const baseURL = resolveBaseUrl();
  const url = new URL(path.startsWith("http") ? path : `${baseURL}${path}`, currentOrigin());
  if (query) {
    for (const [k, v] of Object.entries(query)) {
      if (v !== undefined && v !== null) url.searchParams.set(k, String(v));
    }
  }

  const finalHeaders: Record<string, string> = {
    Accept: "application/json",
    ...(isMobileClient() ? { "X-Client-Type": "mobile" } : {}),
    ...headers,
  };
  if (body !== undefined && !(body instanceof FormData)) {
    finalHeaders["Content-Type"] = finalHeaders["Content-Type"] ?? "application/json";
  }

  if (
    path.includes("/auth/login") ||
    path.includes("/usuario/registrar")
  ) {
    resetSessionExpired();
  }

  let response: Response;
  try {
    response = await fetch(url.toString(), {
      ...rest,
      credentials: "include",
      headers: finalHeaders,
      body: body === undefined ? undefined : body instanceof FormData ? body : JSON.stringify(body),
    });
  } catch (error) {
    if (error instanceof Error && error.name === "AbortError") {
      throw error;
    }
    if (error instanceof TypeError) {
      throw new ApiError(
        "Sem conexão com o servidor. Verifique sua internet e tente novamente.",
        0,
        null,
      );
    }
    throw error;
  }

  if (
    response.status === 401 &&
    !url.pathname.includes("/auth/refresh") &&
    !url.pathname.includes("/auth/login")
  ) {
    if (!sessionExpired) {
      const refreshStatus = await refreshSession();
      if (refreshStatus === "ok") {
        response = await fetch(url.toString(), {
          ...rest,
          credentials: "include",
          headers: finalHeaders,
          body:
            body === undefined ? undefined : body instanceof FormData ? body : JSON.stringify(body),
        });
      } else if (refreshStatus === "network-error") {
        throw new ApiError(
          "Sem conexão com o servidor. Verifique sua internet e tente novamente.",
          0,
          null,
        );
      }
    }

    if (response.status === 401) {
      notifySessionExpired();
      throw new ApiError("Sessão expirada. Faça login novamente.", 401, null);
    }
  }

  const contentType = response.headers.get("content-type") ?? "";
  const isJson = contentType.includes("application/json");
  const data = isJson ? await response.json().catch(() => null) : await response.text();

  if (!response.ok) {
    let parsedMessage: string | null = null;
    if (isJson && data && typeof data === "object") {
      const rec = data as Record<string, unknown>;
      if (typeof rec.message === "string" && rec.message) {
        parsedMessage = rec.message;
      } else if (typeof rec.error === "string" && rec.error) {
        parsedMessage = rec.error;
      } else if (rec.errors && typeof rec.errors === "object") {
        const firstErr = Object.values(rec.errors as Record<string, unknown>)
          .flat()
          .find((v) => typeof v === "string" && v.length > 0);
        if (typeof firstErr === "string") parsedMessage = firstErr;
      } else if (typeof rec.title === "string" && rec.title) {
        parsedMessage = rec.title;
      }
    }
    const message =
      parsedMessage ?? (typeof data === "string" && data ? data : `Erro ${response.status}`);
    throw new ApiError(message, response.status, data);
  }

  return data as T;
}

import type {
  ChangeItem,
  CompareResult,
  CompareResultEnvelope,
  EngineInfo,
  Warning,
} from "./types";

/**
 * The API serializes enums with `JsonStringEnumConverter(JsonNamingPolicy.CamelCase)`,
 * so wire values arrive lower-cased ("low", "alter", "storedProcedure"). The
 * cockpit's TS types, CSS class hooks (`.risk-stripe--Low`), filter chip
 * comparisons and badge maps all assume PascalCase. Re-capitalise at the wire
 * boundary so the rest of the app can stay PascalCase-pure.
 */
function pascal<T extends string>(value: T): T {
  if (!value) return value;
  // storedProcedure -> StoredProcedure; low -> Low.
  return (value.charAt(0).toUpperCase() + value.slice(1)) as T;
}

function normalizeWarning(w: Warning): Warning {
  return { ...w, severity: pascal(w.severity) };
}

function normalizeChange(c: ChangeItem): ChangeItem {
  return {
    ...c,
    action: pascal(c.action),
    risk: pascal(c.risk),
    objectType: pascal(c.objectType),
    warnings: c.warnings?.map(normalizeWarning),
  };
}

function normalizeEnvelope(env: CompareResultEnvelope): CompareResultEnvelope {
  return {
    ...env,
    result: {
      ...env.result,
      changes: env.result.changes.map(normalizeChange),
      warnings: env.result.warnings.map(normalizeWarning),
    },
  };
}

/**
 * Persistent connection settings for the cockpit. Stored in sessionStorage
 * so credentials never outlive the browser tab (SEC mindset — the bearer
 * token printed by the API is per-process).
 */
export interface ConnectionSettings {
  baseUrl: string;
  token: string;
}

const STORAGE_KEY = "schemalens.connection";

export function loadConnection(): ConnectionSettings | null {
  try {
    const raw = sessionStorage.getItem(STORAGE_KEY);
    if (!raw) return null;
    const parsed = JSON.parse(raw) as Partial<ConnectionSettings>;
    if (!parsed.baseUrl || !parsed.token) return null;
    return { baseUrl: parsed.baseUrl, token: parsed.token };
  } catch {
    return null;
  }
}

export function saveConnection(settings: ConnectionSettings): void {
  sessionStorage.setItem(STORAGE_KEY, JSON.stringify(settings));
}

export function clearConnection(): void {
  sessionStorage.removeItem(STORAGE_KEY);
}

export function normalizeBaseUrl(input: string): string {
  return input.trim().replace(/\/+$/, "");
}

function buildHeaders(
  conn: ConnectionSettings,
  extra?: HeadersInit,
): HeadersInit {
  return {
    Authorization: "Bearer " + conn.token,
    ...extra,
  };
}

async function readError(response: Response): Promise<string> {
  const text = await response.text().catch(() => "");
  if (text) {
    try {
      const json = JSON.parse(text) as {
        title?: string;
        detail?: string;
        error?: string;
      };
      return json.detail || json.title || json.error || text;
    } catch {
      return text;
    }
  }
  return response.status + " " + response.statusText;
}

export class ApiError extends Error {
  public readonly status: number;

  constructor(status: number, message: string) {
    super(message);
    this.status = status;
    this.name = "ApiError";
  }
}

export async function getEngineInfo(
  conn: ConnectionSettings,
  signal?: AbortSignal,
): Promise<EngineInfo> {
  const response = await fetch(conn.baseUrl + "/api/engine", {
    method: "GET",
    headers: buildHeaders(conn),
    signal,
  });
  if (!response.ok) {
    throw new ApiError(response.status, await readError(response));
  }
  return (await response.json()) as EngineInfo;
}

export async function compareUpload(
  conn: ConnectionSettings,
  sourceFile: File,
  targetFile: File,
  signal?: AbortSignal,
): Promise<CompareResultEnvelope> {
  const form = new FormData();
  form.append("source", sourceFile, sourceFile.name);
  form.append("target", targetFile, targetFile.name);

  const response = await fetch(conn.baseUrl + "/api/compare/upload", {
    method: "POST",
    headers: buildHeaders(conn),
    body: form,
    signal,
  });
  if (!response.ok) {
    throw new ApiError(response.status, await readError(response));
  }
  return normalizeEnvelope((await response.json()) as CompareResultEnvelope);
}

async function downloadBlob(
  conn: ConnectionSettings,
  path: string,
): Promise<Blob> {
  const response = await fetch(conn.baseUrl + path, {
    method: "POST",
    headers: buildHeaders(conn),
  });
  if (!response.ok) {
    throw new ApiError(response.status, await readError(response));
  }
  return await response.blob();
}

export function downloadReport(
  conn: ConnectionSettings,
  sessionId: string,
): Promise<Blob> {
  return downloadBlob(conn, `/api/sessions/${sessionId}/report`);
}

export function downloadScript(
  conn: ConnectionSettings,
  sessionId: string,
): Promise<Blob> {
  return downloadBlob(conn, `/api/sessions/${sessionId}/script`);
}

export function downloadJson(
  conn: ConnectionSettings,
  sessionId: string,
): Promise<Blob> {
  return downloadBlob(conn, `/api/sessions/${sessionId}/json`);
}

export function downloadDiagnostics(
  conn: ConnectionSettings,
  sessionId: string,
): Promise<Blob> {
  return downloadBlob(conn, `/api/sessions/${sessionId}/diagnostics`);
}

export function triggerBrowserDownload(blob: Blob, filename: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url;
  link.download = filename;
  document.body.appendChild(link);
  link.click();
  document.body.removeChild(link);
  // Defer revoke so Safari has a chance to start the download.
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

// Backwards-compat alias: existing callers that did `const r = await compareUpload(...)`
// still get the bare CompareResult shape if they ignore the envelope wrapper.
export function unwrapEnvelope(envelope: CompareResultEnvelope): CompareResult {
  return envelope.result;
}

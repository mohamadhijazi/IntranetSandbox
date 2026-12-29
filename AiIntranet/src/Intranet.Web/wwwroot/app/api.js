const etags = new Map();
let csrfToken = null;
const newId = () => crypto.randomUUID?.() ?? `${Date.now()}-${Math.random().toString(16).slice(2)}`;

export async function getCsrfToken() {
  if (csrfToken) return csrfToken;
  const response = await fetch("/api/v1/auth/csrf", { credentials: "same-origin", headers: { Accept: "application/json", "X-Correlation-Id": newId() } });
  if (!response.ok) throw new Error("Unable to initialize request protection");
  csrfToken = (await response.json()).requestToken;
  return csrfToken;
}

function withLocale(path) {
  if (!path.startsWith("/api/") || !window.intranetLocale) return path;
  const url = new URL(path, location.origin);
  if (!url.searchParams.has("locale")) url.searchParams.set("locale", window.intranetLocale);
  return `${url.pathname}${url.search}${url.hash}`;
}

export async function api(path, { method = "GET", body, headers = {}, etag = false } = {}) {
  const url = withLocale(path);
  const cacheKey = `${method}:${url}`;
  const csrf = ["GET", "HEAD", "OPTIONS"].includes(method.toUpperCase()) ? null : await getCsrfToken();
  const requestHeaders = {
    Accept: "application/json",
    "X-Correlation-Id": newId(),
    "X-Client-Locale": window.intranetLocale ?? "en-US",
    ...(body !== undefined && !(body instanceof FormData) ? { "Content-Type": "application/json" } : {}),
    ...(etag && method === "GET" && etags.has(cacheKey) ? { "If-None-Match": etags.get(cacheKey) } : {}),
    ...(csrf ? { "X-CSRF-Token": csrf } : {}),
    ...headers
  };
  const response = await fetch(url, {
    method, credentials: "same-origin", headers: requestHeaders,
    body: body === undefined ? undefined : body instanceof FormData || typeof body === "string" ? body : JSON.stringify(body)
  });
  if (response.status === 304) return api(path, { method, headers, etag: false });
  if (!response.ok) {
    const problem = await response.json().catch(() => ({ title: response.statusText }));
    const error = new Error(problem.Detail || problem.detail || problem.Title || problem.message || problem.title || `Request failed (${response.status})`);
    error.status = response.status;
    error.code = problem.code ?? problem.Code;
    throw error;
  }
  if (method === "GET" && response.headers.has("ETag")) etags.set(cacheKey, response.headers.get("ETag"));
  return response.status === 204 || response.headers.get("Content-Length") === "0" ? null : response.json();
}

export async function uploadFile(url, file, progress = () => {}, metadata = {}, method = "POST", folderPath = "/") {
  return sendUpload(url, method, file, progress, {
    "X-File-Name": encodeURIComponent(file.name),
    "X-Folder-Path": encodeURIComponent(folderPath || "/"),
    "X-File-Metadata": encodeURIComponent(JSON.stringify(metadata)),
    "Content-Type": "application/octet-stream"
  });
}

export function uploadFiles(url, entries, folderPath, progress) {
  const form = new FormData();
  form.append("folderPath", folderPath);
  form.append("metadata", JSON.stringify(entries.map(entry => entry.metadata)));
  for (const entry of entries) form.append("files", entry.file, entry.file.name);
  return sendUpload(url, "POST", form, progress);
}

function sendUpload(url, method, body, progress, headers = {}) {
  return new Promise((resolve, reject) => {
    const request = new XMLHttpRequest();
    request.open(method, withLocale(url));
    request.withCredentials = true;
    request.setRequestHeader("X-Correlation-Id", newId());
    for (const [name,value] of Object.entries(headers)) request.setRequestHeader(name,value);
    request.upload.onprogress = event => { if (event.lengthComputable) progress(Math.round(event.loaded * 100 / event.total)); };
    request.onabort = request.onerror = () => reject(new Error("Upload failed"));
    request.onload = () => {
      if (request.status < 200 || request.status >= 300) {
        let problem;
        try { problem = JSON.parse(request.responseText); } catch {}
        return reject(new Error(problem?.detail || problem?.Detail || problem?.title || "Upload failed (" + request.status + ")"));
      }
      try { resolve(request.responseText ? JSON.parse(request.responseText) : null); } catch { reject(new Error("Invalid upload response")); }
    };
    getCsrfToken().then(token => { request.setRequestHeader("X-CSRF-Token", token); request.send(body); }).catch(reject);
  });
}

export const navigation = () => api("/api/v1/me/navigation");
export const siteTree = id => api(`/api/v1/sites/${encodeURIComponent(id)}/tree`);
export const search = q => api(`/api/v1/search?q=${encodeURIComponent(q)}`);

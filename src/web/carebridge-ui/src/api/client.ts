import type {
  PaginatedResponse, TaskResponse, CreateTaskRequest,
  DashboardSummaryResponse, AuditListResponse, AuditRecordDetail, AuditQueryParams,
} from './types';

// Security: All API calls route through the BFF, which handles authentication and authorization. Behind the v2 BFF
// (#49, ADR-018) the calls are same-origin (VITE_API_URL=""), carry the session cookie and send the X-CSRF header;
// a 401 means there is no session (or it has ended), so the page goes to the BFF's sign-in. The frontend never calls
// backend microservices directly.
// PHI: API responses may contain patient-identifiable data — components rendering this
// data should only be mounted inside role-gated routes.
const BASE_URL = import.meta.env.VITE_API_URL ?? 'http://localhost:5000';
const BEHIND_BFF = BASE_URL === '';

function signIn(): never {
  const returnUrl = `${window.location.pathname}${window.location.search}`;
  window.location.assign(`/bff/login?returnUrl=${encodeURIComponent(returnUrl)}`);
  throw new Error('HTTP 401');
}

async function send<T>(path: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers);
  headers.set('X-CSRF', '1');
  const res = await fetch(`${BASE_URL}${path}`, { ...init, headers, credentials: 'same-origin' });
  if (res.status === 401 && BEHIND_BFF) signIn();
  if (!res.ok) throw new Error(`HTTP ${res.status}`);
  return res.json() as Promise<T>;
}

function get<T>(path: string): Promise<T> {
  return send<T>(path);
}

function post<T>(path: string, body: unknown): Promise<T> {
  return send<T>(path, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  });
}

function patch<T>(path: string, body?: unknown): Promise<T> {
  return send<T>(path, {
    method: 'PATCH',
    headers: { 'Content-Type': 'application/json' },
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
}

// Cases and care plans moved to the v2 care-management context (#68), and the per-case calls (tasks, appointments,
// timeline, audit) went with the legacy case page that made them. The BFF still routes those per-case paths to the
// legacy gateway until their contexts are cut over. Observations and alerts moved to the v2 monitoring context (#76):
// the alert calls went with the legacy alerts page, and the BFF no longer routes /api/alerts or a case's observations
// and alerts to the legacy gateway.
export const api = {
  // Tasks
  getTasks: (params?: { status?: string; priority?: string; caseId?: string; limit?: number; cursor?: string }) => {
    const qs = new URLSearchParams();
    if (params?.status) qs.set('status', params.status);
    if (params?.priority) qs.set('priority', params.priority);
    if (params?.caseId) qs.set('caseId', params.caseId);
    if (params?.limit) qs.set('limit', String(params.limit));
    if (params?.cursor) qs.set('cursor', params.cursor);
    const query = qs.toString() ? `?${qs}` : '';
    return get<PaginatedResponse<TaskResponse>>(`/api/tasks${query}`);
  },
  createTask: (data: CreateTaskRequest) =>
    post<TaskResponse>('/api/tasks', data),
  updateTask: (taskId: string, body: { status?: string; assignedTo?: string; priority?: string; completedBy?: string }) =>
    patch<TaskResponse>(`/api/tasks/${taskId}`, body),

  // Audit
  getAuditRecords: (params?: AuditQueryParams) => {
    const qs = new URLSearchParams();
    if (params?.caseId) qs.set('caseId', params.caseId);
    if (params?.actorId) qs.set('actorId', params.actorId);
    if (params?.entityType) qs.set('entityType', params.entityType);
    if (params?.entityId) qs.set('entityId', params.entityId);
    if (params?.eventType) qs.set('eventType', params.eventType);
    if (params?.from) qs.set('from', params.from);
    if (params?.to) qs.set('to', params.to);
    if (params?.limit) qs.set('limit', String(params.limit));
    if (params?.cursor) qs.set('cursor', params.cursor);
    const query = qs.toString() ? `?${qs}` : '';
    return get<AuditListResponse>(`/api/audit${query}`);
  },
  getAuditRecord: (recordId: string) => get<AuditRecordDetail>(`/api/audit/${recordId}`),

  // Dashboard
  getDashboardSummary: () => get<DashboardSummaryResponse>('/api/dashboard/summary'),
};

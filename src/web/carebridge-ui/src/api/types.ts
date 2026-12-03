// PHI: These types define the shape of patient data displayed in the frontend.
// The case, care plan, observation, appointment and timeline types went with the legacy case pages (#68).
// Authorization: All data is fetched through the BFF which enforces role-based access.

export type AlertStatus = 'Open' | 'Acknowledged' | 'Resolved';
export type AlertSeverity = 'Informational' | 'Medium' | 'High' | 'Critical';
export type AlertType = 'AbnormalReading' | 'MissedMilestone';

export interface PaginatedResponse<T> {
  items: T[];
  nextCursor: string | null;
  hasMore: boolean;
}

export interface AlertResponse {
  id: string;
  caseId: string;
  type: AlertType;
  severity: AlertSeverity;
  title: string;
  description: string;
  sourceEventId: string | null;
  status: AlertStatus;
  createdAt: string;
  acknowledgedAt: string | null;
  acknowledgedBy: string | null;
  resolvedAt: string | null;
  resolvedBy: string | null;
  age: string;
}

// Task types
export type TaskStatus = 'Open' | 'InProgress' | 'Completed' | 'Deferred';
export type TaskPriority = 'Low' | 'Medium' | 'High' | 'Urgent';

export interface TaskResponse {
  id: string;
  caseId: string;
  alertId: string | null;
  title: string;
  description: string;
  assignedTo: string | null;
  status: TaskStatus;
  priority: TaskPriority;
  createdAt: string;
  updatedAt: string;
  completedAt: string | null;
  completedBy: string | null;
  age: string;
}

export interface CreateTaskRequest {
  caseId: string;
  title: string;
  description: string;
  priority?: TaskPriority;
  assignedTo?: string;
}

// Dashboard types
export interface DashboardSummaryResponse {
  activeCaseCount: number;
  alerts: {
    open: number;
    acknowledged: number;
    bySeverity: {
      critical: number;
      high: number;
      medium: number;
      informational: number;
    };
  };
  tasks: {
    open: number;
    overdue: number;
  };
  appointments: {
    pending: number;
  };
  recentCases: {
    id: string;
    patientName: string;
    status: string;
    dischargeDate: string;
    createdAt: string;
  }[];
  topAlerts: {
    id: string;
    caseId: string;
    title: string;
    severity: AlertSeverity;
    age: string;
    createdAt: string;
  }[];
  lastUpdatedAt: string;
}

// Audit types
export interface AuditRecordSummary {
  id: string;
  timestamp: string;
  correlationId: string;
  eventType: string;
  action: string;
  actorId: string;
  actorRole: string;
  entityType: string;
  entityId: string;
  caseId: string;
  serviceSource: string;
}

export interface AuditRecordDetail extends AuditRecordSummary {
  payload: Record<string, unknown>;
}

export interface AuditListResponse {
  items: AuditRecordSummary[];
  nextCursor: string | null;
  hasMore: boolean;
  totalCount: number;
}

export interface AuditQueryParams {
  caseId?: string;
  actorId?: string;
  entityType?: string;
  entityId?: string;
  eventType?: string;
  from?: string;
  to?: string;
  limit?: number;
  cursor?: string;
}

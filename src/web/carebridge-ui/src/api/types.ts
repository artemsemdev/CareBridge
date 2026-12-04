// PHI: These types define the shape of patient data displayed in the frontend.
// The case, care plan, observation, appointment and timeline types went with the legacy case pages (#68), the task
// types with the legacy tasks page (#83).
// Authorization: All data is fetched through the BFF which enforces role-based access.

// The alert types went with the legacy alerts page (#76); the severity stays for the dashboard summary's shape.
export type AlertSeverity = 'Informational' | 'Medium' | 'High' | 'Critical';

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

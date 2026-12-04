// Cases and care plans moved to the v2 SPA at the care-management cutover (#68, ADR-013 strangler fig): the legacy case
// and care plan services and the legacy case pages are deleted. Observations and alerts followed at the monitoring
// cutover (#76): the legacy observation service, care-gap engine and alerts page are deleted, and the v2 SPA shows
// them in the alert queue and on the case page's observations tab. Tasks, appointments and notifications followed at the
// coordination cutover (#83): the legacy task, appointment and notification services and the legacy tasks page are
// deleted, and the v2 SPA shows tasks in the work queue and appointments on the case page. The BFF serves the v2 SPA at
// the site root and this SPA under /legacy/, so these are plain links that leave the legacy router (a router <Link>
// would stay under /legacy/). Case IDs from the legacy data (audit records) are not v2 cases: the v2 page reports them
// as not found.
export const v2CasesUrl = '/cases';

export const v2AlertsUrl = '/alerts';

export const v2WorkUrl = '/tasks';

export function v2CaseUrl(caseId: string): string {
  return `${v2CasesUrl}/${encodeURIComponent(caseId)}`;
}

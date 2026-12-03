// Cases and care plans moved to the v2 SPA at the care-management cutover (#68, ADR-013 strangler fig): the legacy case
// and care plan services and the legacy case pages are deleted. The BFF serves the v2 SPA at the site root and this SPA
// under /legacy/, so these are plain links that leave the legacy router (a router <Link> would stay under /legacy/).
// Case IDs from the legacy data (alerts, tasks, audit records) are not v2 cases: the v2 page reports them as not found.
export const v2CasesUrl = '/cases';

export function v2CaseUrl(caseId: string): string {
  return `${v2CasesUrl}/${encodeURIComponent(caseId)}`;
}

import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { v2AlertsUrl, v2CasesUrl, v2WorkUrl } from '../v2Links';

// HIPAA Minimum Necessary: Dashboard displays aggregate metrics and summary data.
// The active case count and the Recent Cases widget are gone: the reporting read model got them from the legacy case
// service's events, and that service was deleted at the care-management cutover (#68). Cases live in the v2 SPA.
// The critical alert count and the Alert Queue widget are gone too: the read model got them from the legacy care-gap
// engine's events, and the engine was deleted at the monitoring cutover (#76). Alerts live in the v2 SPA.
// The overdue task and pending appointment counts are gone as well: the read model got them from the legacy task and
// appointment services' events, and both were deleted at the coordination cutover (#83). Tasks live in the v2 SPA's work
// queue, appointments on its case page.
// No clinical values, contact info, or detailed diagnosis data is shown on this page.
// Authorization: In production, all authenticated roles can view the dashboard.

function formatLastUpdated(iso: string) {
  return new Date(iso).toLocaleString('en-US', {
    month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit', second: '2-digit',
  });
}

export function DashboardPage() {
  const queryClient = useQueryClient();
  const { data, isLoading, isError, dataUpdatedAt } = useQuery({
    queryKey: ['dashboard-summary'],
    queryFn: () => api.getDashboardSummary(),
    staleTime: 30_000,
    refetchOnWindowFocus: true,
  });

  if (isError) {
    return (
      <div className="flex items-center justify-center h-64">
        <div className="text-center">
          <p className="text-gray-500 mb-2">Unable to load dashboard data.</p>
          <button
            onClick={() => queryClient.invalidateQueries({ queryKey: ['dashboard-summary'] })}
            className="text-sm text-blue-600 hover:underline"
          >
            Retry
          </button>
        </div>
      </div>
    );
  }

  return (
    <div className="max-w-6xl">
      {/* Header with refresh */}
      <div className="flex items-center justify-between mb-6">
        <h1 className="text-xl font-bold text-gray-900">Operational Dashboard</h1>
        <div className="flex items-center gap-3">
          {dataUpdatedAt > 0 && (
            <span className="text-xs text-gray-400">
              Updated {formatLastUpdated(new Date(dataUpdatedAt).toISOString())}
            </span>
          )}
          <button
            onClick={() => queryClient.invalidateQueries({ queryKey: ['dashboard-summary'] })}
            className="inline-flex items-center gap-1.5 px-3 py-1.5 text-xs font-medium text-gray-600 bg-white border border-gray-300 rounded-md hover:bg-gray-50"
          >
            <svg className="w-3.5 h-3.5" fill="none" viewBox="0 0 24 24" stroke="currentColor" strokeWidth={2}>
              <path strokeLinecap="round" strokeLinejoin="round" d="M4 4v5h.582m15.356 2A8.001 8.001 0 004.582 9m0 0H9m11 11v-5h-.581m0 0a8.003 8.003 0 01-15.357-2m15.357 2H15" />
            </svg>
            Refresh
          </button>
        </div>
      </div>

      {isLoading ? (
        <div className="space-y-6">
          <div className="grid grid-cols-4 gap-4">
            {[1, 2, 3, 4].map(i => (
              <div key={i} className="animate-pulse bg-white border border-gray-200 rounded-lg p-5 h-24" />
            ))}
          </div>
        </div>
      ) : data && (
        <>
          {/* Summary cards */}
          <div className="grid grid-cols-4 gap-4 mb-6">
            <a href={v2CasesUrl} className="bg-white border border-gray-200 rounded-lg p-5 hover:shadow-md transition-shadow group">
              <p className="text-sm font-medium text-gray-500 group-hover:text-blue-600">Cases</p>
              <p className="text-sm text-blue-600 mt-2">Open the case list in the new app</p>
            </a>

            <a href={v2AlertsUrl} className="bg-white border border-gray-200 rounded-lg p-5 hover:shadow-md transition-shadow group">
              <p className="text-sm font-medium text-gray-500 group-hover:text-red-600">Alerts</p>
              <p className="text-sm text-blue-600 mt-2">Open the alert queue in the new app</p>
            </a>

            <a href={v2WorkUrl} className="bg-white border border-gray-200 rounded-lg p-5 hover:shadow-md transition-shadow group">
              <p className="text-sm font-medium text-gray-500 group-hover:text-amber-600">Tasks</p>
              <p className="text-sm text-blue-600 mt-2">Open the work queue in the new app</p>
            </a>

            <a href={v2CasesUrl} className="bg-white border border-gray-200 rounded-lg p-5 hover:shadow-md transition-shadow group">
              <p className="text-sm font-medium text-gray-500 group-hover:text-blue-600">Appointments</p>
              <p className="text-sm text-blue-600 mt-2">Open a case in the new app to see its appointments</p>
            </a>
          </div>
        </>
      )}
    </div>
  );
}

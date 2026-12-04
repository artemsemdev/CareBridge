import { NavLink, Outlet } from 'react-router-dom';
import { v2AlertsUrl, v2CasesUrl, v2WorkUrl } from '../v2Links';

export function Layout() {
  return (
    <div className="flex h-screen bg-gray-50">
      {/* Sidebar */}
      <aside className="w-56 bg-white border-r border-gray-200 flex flex-col">
        <div className="px-6 py-5 border-b border-gray-200">
          <span className="text-lg font-bold text-blue-700 tracking-tight">CareBridge</span>
        </div>
        <nav className="flex-1 px-3 py-4 space-y-1">
          <NavLink
            to="/"
            end
            className={({ isActive }) =>
              `block px-3 py-2 rounded-md text-sm font-medium transition-colors ${
                isActive ? 'bg-blue-50 text-blue-700' : 'text-gray-600 hover:bg-gray-100 hover:text-gray-900'
              }`
            }
          >
            Dashboard
          </NavLink>
          {/* Cases moved to the v2 SPA (#68). */}
          <a
            href={v2CasesUrl}
            className="block px-3 py-2 rounded-md text-sm font-medium transition-colors text-gray-600 hover:bg-gray-100 hover:text-gray-900"
          >
            Cases
          </a>
          {/* Alerts moved to the v2 SPA (#76); its sidebar counts the open alerts. */}
          <a
            href={v2AlertsUrl}
            className="block px-3 py-2 rounded-md text-sm font-medium transition-colors text-gray-600 hover:bg-gray-100 hover:text-gray-900"
          >
            Alerts
          </a>
          {/* Tasks moved to the v2 SPA's work queue (#83); appointments are on its case page. */}
          <a
            href={v2WorkUrl}
            className="block px-3 py-2 rounded-md text-sm font-medium transition-colors text-gray-600 hover:bg-gray-100 hover:text-gray-900"
          >
            Tasks
          </a>
          <NavLink
            to="/audit"
            className={({ isActive }) =>
              `block px-3 py-2 rounded-md text-sm font-medium transition-colors ${
                isActive ? 'bg-blue-50 text-blue-700' : 'text-gray-600 hover:bg-gray-100 hover:text-gray-900'
              }`
            }
          >
            Audit
          </NavLink>
        </nav>
      </aside>

      {/* Main content */}
      <div className="flex-1 flex flex-col overflow-hidden">
        {/* Header */}
        <header className="bg-white border-b border-gray-200 px-8 py-4 flex items-center justify-between">
          <span className="text-gray-500 text-sm">Care Coordination Platform</span>
          <div className="flex items-center gap-3">
            <div className="h-8 w-8 rounded-full bg-blue-600 flex items-center justify-center text-white text-sm font-semibold">
              DC
            </div>
            <span className="text-sm text-gray-700 font-medium">Dev Coordinator</span>
          </div>
        </header>

        {/* Page content */}
        <main className="flex-1 overflow-auto p-8">
          <Outlet />
        </main>
      </div>
    </div>
  );
}

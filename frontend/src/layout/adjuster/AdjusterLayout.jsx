import { Outlet } from 'react-router-dom'
import AdjusterHeader from './AdjusterHeader'
import AdjusterSidebar from './AdjusterSidebar'
import './AdjusterLayout.css'

// The admin uses the same frame with its own sidebar items and no profile link.
export default function AdjusterLayout({ navItems, profilePath }) {
  return (
    <div className="adjuster-layout">
      <AdjusterHeader profilePath={profilePath} />
      <div className="adjuster-layout-body">
        <AdjusterSidebar items={navItems} />
        <main className="adjuster-layout-content">
          <Outlet />
        </main>
      </div>
    </div>
  )
}

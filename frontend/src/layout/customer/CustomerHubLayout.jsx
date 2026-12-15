import { Outlet } from 'react-router-dom'
import CustomerHeader from './CustomerHeader'
import CustomerSidebar from './CustomerSidebar'
import './CustomerHubLayout.css'

export default function CustomerHubLayout() {
  return (
    <div className="customer-hub-layout">
      <CustomerHeader />
      <div className="customer-hub-body">
        <CustomerSidebar />
        <main className="customer-hub-content">
          <Outlet />
        </main>
      </div>
    </div>
  )
}

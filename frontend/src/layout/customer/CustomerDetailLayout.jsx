import { Outlet } from 'react-router-dom'
import CustomerHeader from './CustomerHeader'
import './CustomerDetailLayout.css'

export default function CustomerDetailLayout() {
  return (
    <div className="customer-detail-layout">
      <CustomerHeader />
      <main className="customer-detail-content">
        <Outlet />
      </main>
    </div>
  )
}

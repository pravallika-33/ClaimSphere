import { Routes, Route, Navigate, useLocation } from 'react-router-dom'
import { AuthProvider, useAuth } from './context/AuthContext'
import { ROLE_HOME } from './routes/roleHome'
import ProtectedRoute from './routes/ProtectedRoute'
import AdjusterLayout from './layout/adjuster/AdjusterLayout'
import CustomerHubLayout from './layout/customer/CustomerHubLayout'
import CustomerDetailLayout from './layout/customer/CustomerDetailLayout'
import LandingPage from './pages/LandingPage'
import ForgotPasswordPage from './pages/ForgotPasswordPage'
import ResetPasswordPage from './pages/ResetPasswordPage'
import NotFoundPage from './components/states/NotFoundPage'
import SessionTimeout from './components/SessionTimeout'
import { Titled } from './utils/usePageTitle'

import CustomerDashboard from './pages/customer/CustomerDashboard'
import PolicyDetail from './pages/customer/PolicyDetail'
import ClaimDetail from './pages/customer/ClaimDetail'
import Profile from './pages/customer/Profile'

import AdjusterDashboard from './pages/adjuster/AdjusterDashboard'
import AssignedClaims from './pages/adjuster/AssignedClaims'
import ClaimReview from './pages/adjuster/ClaimReview'
import AdjusterProfile from './pages/adjuster/AdjusterProfile'

import AdminDashboard from './pages/admin/AdminDashboard'
import Employees from './pages/admin/Employees'
import Policies from './pages/admin/Policies'
import Messages from './pages/customer/Messages'
import NewPolicy from './pages/admin/NewPolicy'
import AdminPolicyDetail from './pages/admin/AdminPolicyDetail'
import AdminClaimRecord from './pages/admin/AdminClaimRecord'
import LossRuns from './pages/admin/LossRuns'
import AdminLayout from './layout/admin/AdminLayout'

// The Landing Page itself lives at "/"; authenticated users are bounced to their
// dashboard instead of seeing it.
function RootRoute() {
  const { user, isLoading } = useAuth()
  const location = useLocation()

  if (isLoading) {
    return null
  }

  if (user) {
    // Carries the state along, e.g. { welcome: true } right after creating an account.
    return <Navigate to={ROLE_HOME[user.role] ?? '/'} replace state={location.state} />
  }

  return <LandingPage />
}

// "/login" is kept as a redirect (not a page) so existing internal links/redirects
// to it keep working — it lands on the Landing Page with the login modal pre-opened.
function LoginRedirect() {
  return <Navigate to="/" replace state={{ openLogin: true }} />
}

export default function App() {
  return (
    <AuthProvider>
      <SessionTimeout />
      <Routes>
        <Route path="/login" element={<LoginRedirect />} />
        <Route path="/" element={<Titled><RootRoute /></Titled>} />
        <Route path="/forgot-password" element={<Titled title="Forgot password"><ForgotPasswordPage /></Titled>} />
        <Route path="/reset-password" element={<Titled title="Reset password"><ResetPasswordPage /></Titled>} />

        {/* Pages with a fixed tab title get it here; detail pages set their own (claim or policy number). */}
        <Route element={<ProtectedRoute allowedRoles={['Customer']} />}>
          <Route element={<CustomerHubLayout />}>
            <Route path="/customer" element={<Titled title="Dashboard"><CustomerDashboard /></Titled>} />
            {/* My Coverage & Claims became part of the Dashboard; old links land there. */}
            <Route path="/customer/coverage" element={<Navigate to="/customer" replace />} />
            <Route path="/customer/profile" element={<Titled title="Profile"><Profile /></Titled>} />
            <Route path="/customer/messages" element={<Titled title="Messages"><Messages /></Titled>} />
          </Route>
          <Route element={<CustomerDetailLayout />}>
            <Route path="/customer/policies/:id" element={<PolicyDetail />} />
            <Route path="/customer/claims/:id" element={<ClaimDetail />} />
          </Route>
        </Route>

        <Route element={<ProtectedRoute allowedRoles={['Adjuster']} />}>
          <Route element={<AdjusterLayout />}>
            <Route path="/adjuster" element={<Titled title="Dashboard"><AdjusterDashboard /></Titled>} />
            <Route path="/adjuster/claims" element={<Titled title="Claims"><AssignedClaims /></Titled>} />
            <Route path="/adjuster/review/:id" element={<ClaimReview />} />
            <Route path="/adjuster/profile" element={<Titled title="Profile"><AdjusterProfile /></Titled>} />
          </Route>
        </Route>

        <Route element={<ProtectedRoute allowedRoles={['Admin']} />}>
          <Route element={<AdminLayout />}>
            <Route path="/admin" element={<Titled title="Dashboard"><AdminDashboard /></Titled>} />
            <Route path="/admin/employees" element={<Titled title="Employees"><Employees /></Titled>} />
            <Route path="/admin/policies" element={<Titled title="Policies"><Policies /></Titled>} />
            <Route path="/admin/policies/new" element={<Titled title="New policy"><NewPolicy /></Titled>} />
            <Route path="/admin/policies/:id" element={<AdminPolicyDetail />} />
            <Route path="/admin/claims/:id" element={<AdminClaimRecord />} />
            <Route path="/admin/loss-runs" element={<Titled title="Loss runs"><LossRuns /></Titled>} />
          </Route>
        </Route>

        <Route path="*" element={<Titled title="Page not found"><NotFoundPage /></Titled>} />
      </Routes>
    </AuthProvider>
  )
}

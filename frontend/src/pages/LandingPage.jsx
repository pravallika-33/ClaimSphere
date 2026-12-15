import { useState } from 'react'
import { useLocation } from 'react-router-dom'
import { useAuth } from '../context/AuthContext'
import { ClaimSphereLogoIcon, ArrowRightIcon, InfoCircleIcon, ContactCircleIcon } from '../components/icons'
import LoginModal from '../components/LoginModal'
import RegisterModal from '../components/RegisterModal'
import InfoModal from '../components/InfoModal'
import './LandingPage.css'

const ABOUT_US_TEXT =
  "ClaimSphere is a claims management platform built to make reporting and tracking insurance claims simple, transparent, and fast. From reporting an incident to reaching a decision, ClaimSphere keeps customers and adjusters connected throughout the claims process."

const CONTACT_US_TEXT =
  'Need help with your policy or a claim? Reach us at support@claimsphere.example or call (555) 010-2025, Monday-Friday, 8am-6pm.'

export default function LandingPage() {
  const location = useLocation()
  const { signedOut } = useAuth()
  // After an inactivity or expired-session sign-out, reopen the login window the user came from.
  const [loginPortal, setLoginPortal] = useState(signedOut?.portal ?? (location.state?.openLogin ? 'Customer' : null))
  const [infoModal, setInfoModal] = useState(null)
  // The policy email's "Create your account" link lands here with ?signup=1.
  const [registering, setRegistering] = useState(new URLSearchParams(location.search).get('signup') === '1')

  return (
    <div className="landing-page">
      <header className="landing-header">
        <ClaimSphereLogoIcon className="landing-logo" />
        <span className="landing-title">ClaimSphere</span>
      </header>

      <main className="landing-main">
        <h1 className="text-h1">Welcome!</h1>
        <p className="landing-tagline">Smarter Claims. Smoother Journeys.</p>

        <button type="button" className="landing-cta" onClick={() => setLoginPortal('Customer')}>
          Sign In
          <ArrowRightIcon />
        </button>
        <p className="landing-new">
          New to ClaimSphere?{' '}
          <button type="button" className="landing-new-link" onClick={() => setRegistering(true)}>
            Create an account
          </button>
        </p>
      </main>

      <footer className="landing-footer">
        <button type="button" className="landing-footer-link" onClick={() => setInfoModal('about')}>
          <InfoCircleIcon /> About Us
        </button>
        <button type="button" className="landing-footer-link" onClick={() => setInfoModal('contact')}>
          <ContactCircleIcon /> Contact Us
        </button>
        <button type="button" className="landing-footer-link" onClick={() => setLoginPortal('Employee')}>
          Employee Access
        </button>
      </footer>

      {loginPortal && <LoginModal portal={loginPortal} onClose={() => setLoginPortal(null)} />}
      {registering && (
        <RegisterModal
          onClose={() => setRegistering(false)}
          onSignIn={() => {
            setRegistering(false)
            setLoginPortal('Customer')
          }}
        />
      )}

      {infoModal === 'about' && (
        <InfoModal title="About Us" onClose={() => setInfoModal(null)}>
          {ABOUT_US_TEXT}
        </InfoModal>
      )}
      {infoModal === 'contact' && (
        <InfoModal title="Contact Us" onClose={() => setInfoModal(null)}>
          {CONTACT_US_TEXT}
        </InfoModal>
      )}
    </div>
  )
}

# ClaimSphere — Code Flow

Every feature follows the same path:

```
Screen (React page)  →  apiClient  →  Controller (API endpoint)  →  Service (rules)  →  EF Core  →  SQL Server
```

- **Screen**: what the user clicks (`frontend/src/pages/...`).
- **apiClient** (`frontend/src/api/apiClient.js`): sends the request with the login cookie and
  the `X-Requested-With: ClaimSphere` safety header; turns errors into readable messages.
- **Controller** (`backend/ClaimSphere.Api/Controllers/...`): checks *who* is calling and *whether
  they may* (role, own claim, assigned adjuster), then calls a service.
- **Service** (`backend/ClaimSphere.Api/Services/...`): applies the business rules and saves.
- Important actions also write an **activity log** entry (`ActivityLogger`) — the claim history.

The flows below follow a claim from sign-up to payment, then the parts around it (fraud
checks, messages, assignment).

---

## 1. Login

```mermaid
sequenceDiagram
    participant U as User
    participant F as LoginModal + AuthContext
    participant A as AuthController
    participant I as ASP.NET Identity
    U->>F: email, password, (Remember me), portal
    F->>A: POST /api/auth/login
    A->>I: check password
    A->>A: inactive employee? wrong portal?
    A->>I: sign in → sets HttpOnly cookie
    A-->>F: { role, displayName }
    F->>A: GET /api/auth/me (who am I)
    F-->>U: go to the role's home (/customer, /adjuster, /admin)
```

- Files: `components/LoginModal.jsx`, `context/AuthContext.jsx`, `routes/ProtectedRoute.jsx`,
  `Controllers/AuthController.cs`.
- After login, every page is wrapped in `ProtectedRoute`: not logged in → login; wrong role → your own home.
- `components/SessionTimeout.jsx` signs you out after 60 idle minutes (warning 2 minutes before).

## 1b. Sign-up, policies and cars

```mermaid
flowchart LR
    T[Admin: Policies → New policy<br/>NewPolicy.jsx] -->|POST /api/admin/policies| PI[PolicyIssueService<br/>holder waits for sign-up]
    PI --> N1[CustomerNotifier:<br/>'policy ready' email,<br/>and Messages if an account has that email]
    S[Create an account<br/>RegisterModal] -->|POST /api/auth/register| AC[AuthController<br/>account, signed in]
    AC --> N2[Welcome + any waiting policy<br/>notice in Messages]
    C[Add a policy<br/>PolicyModals] -->|POST /api/customer/policies/link| L[PolicyAccountService<br/>number + date of birth +<br/>last name must match]
    V[Add a vehicle] -->|POST /api/customer/vehicles| VR[VIN decoded NHTSA,<br/>checks → added, or a<br/>senior adjuster decides]
```

- Files: `pages/admin/Policies.jsx`, `NewPolicy.jsx`, `components/RegisterModal.jsx`,
  `pages/customer/PolicyModals.jsx`, `Controllers/AdminPoliciesController.cs`,
  `PolicyAccountController.cs`, `Services/PolicyIssueService.cs`, `PolicyAccountService.cs`,
  `VinDecoder.cs`.
- Anyone can create an account; a claim needs an active policy with a car. A policy is linked
  with its number and the holder's date of birth, and the account's last name must match. A
  policy already on another account is refused with the same message for every mismatch.
- A car request checks: valid VIN (check digit and decoded), not on another active policy,
  cover start today to 30 days ahead, value range. All pass → added with `CoveredFrom`;
  otherwise a senior adjuster approves or declines (`VehicleRequestsPanel`). Removing a car sets
  `CoveredUntil`. A claim needs the car covered on the incident date.
- In development, **Use a sample VIN** (`GET /api/sample-vin`, 404 elsewhere) fills a valid VIN of
  a real model that no car in ClaimSphere has yet (`SampleVins`).

## 2. Customer reports a claim

```mermaid
flowchart LR
    W[Wizard steps<br/>ReportClaimModal] -->|POST/PUT /api/claimdrafts| D[(Draft)]
    W -->|eligibility checks| E[ClaimEligibilityController]
    W -->|Submit: POST /api/claimdrafts/id/finalize| C[ClaimCreationService]
    C --> R{Rules: active policy,<br/>vehicle on policy,<br/>date in period, coverage}
    R --> N[Claim CLM-1xxx<br/>severity from amount]
    N --> RL[Risk level] --> AA[AutoApprovalService<br/>small, clean, low risk?]
    AA -->|approved| PAY[Adjuster assigned<br/>to pay it]
    AA -->|not approved| AS[AssignmentService<br/>least busy by points]
```

- Files: `pages/customer/reportClaim/*` (one file per step), `ClaimDraftsController`,
  `ClaimCreationService`, `RiskLevelService`, `AutoApprovalService`, `AssignmentService`.
- After either kind of submit (`ClaimDraftsController.AfterSubmitAsync`): the risk level is worked
  out, then automatic approval is tried, then the claim gets an adjuster. None of these can fail the submit.
- The wizard keeps a **draft** as you go, so "Save and finish later" and resuming work.
- Address fields are checked as you type; the address search uses `AddressController` (Photon).
- Severity: under $3,000 Low, under $10,000 Medium, else High. High goes to **senior** adjusters only.
  With no estimate yet (smart intake), the customer's rough range decides; with "No idea",
  High only for an injury to someone else or the theft of a car worth $10,000+, otherwise Medium.
- A document the customer will send later (police report "Pending", estimate or photos later)
  becomes a **promised document** with a 14-day due date (`ClaimPendingDocument`). Approval
  waits until it arrives or the adjuster waives it.
- **Automatic approval** (`AutoApprovalService`): six checks are the only gate: Low severity
  (under $3,000), Low risk and not under investigation, evidence consistent, documents (an estimate
  read, nothing promised or requested), coverage (only the customer's own car, with Collision or Comprehensive included), and
  every repair line within the benchmarks. It acts as the "ClaimSphere (automatic)" system user;
  the Decision tab shows which check stopped it.
- **Assignment** (`AssignmentService`): work counts in points (Low 1, Medium 2, High 3, half while
  waiting on the customer, half to pay an automatically approved claim). The least busy active
  adjuster under capacity wins; High severity ($10,000+) or High risk goes to seniors only. If
  everyone is full, the claim waits and is retried when someone frees up. Setting an adjuster
  inactive moves their open claims (`EmployeesController` → `ReassignFromAsync`).

## 2b. Customer reports a claim from documents (smart intake)

```mermaid
flowchart LR
    U[Upload documents<br/>SmartIntake.jsx] -->|POST /api/claimdrafts/id/documents| D[(Draft + files)]
    U -->|POST .../documents/docId/read| R[DraftDocumentReader]
    R -->|known layout| L[LayoutReading<br/>plain rules, no AI]
    R -->|anything else| AI[(AI: Groq)]
    R -->|photo| M[PhotoMetadataReader<br/>date, time, GPS] --> G[Photon: nearest address]
    U -->|GET/PUT /api/claimdrafts/id/intake| B[IntakeDraftBuilder<br/>Verified / Missing /<br/>Conflict / PleaseCheck]
    U -->|POST .../intake/submit + confirmed| C[ClaimCreationService<br/>same rules as the form]
```

- Files: `pages/customer/reportClaim/SmartIntake.jsx` (3 steps: upload → check the details →
  confirm), `Services/Intake/*` (`IntakeDraftBuilder` rules, `IntakeDraftService`),
  `Services/Ai/DraftDocumentReader.cs`, `LayoutReading.cs`, `PoliceReportReading.cs`,
  `PhotoReading.cs`, `PhotoMetadata.cs`.
- **Report a Claim** first asks "Upload my documents" or "Fill in the form myself".
- Each detail comes back with its value, source ("Police report and Estimate agree") and status.
  The customer answers only open questions; photo date, time and place are offered as
  suggestions, never filled in. Changing a verified value keeps the document's value for the adjuster.
- The server holds all the rules and returns plain data, so another screen format (live page,
  guided chat) would only need a new view.
- A document that can't be read stays attached; its questions are simply asked.
- The review step shows the same **early eligibility checks** as the form (policy yours and
  active, date in the policy period, car covered on that date) and blocks Continue until they pass
  (`IntakeDraftService` → `ClaimEligibilityService`).

## 3. Adjuster reviews the claim (documents and verification)

- Adjuster dashboard → claims list → **Start review** (`POST /api/claims/{id}/start-review`).
- `pages/adjuster/ClaimReview.jsx` holds five tabs (`claimReview/`): **Overview**, **Risk**,
  **Verification**, **Evaluation**, **Decision**.
- Verification: each document is marked Reviewed or Needs attention
  (`ClaimDocumentsController` → `ClaimVerificationService`). Missing papers →
  **Request information** (`POST /api/claims/{id}/request-more-info`): status becomes *More info
  required* and the customer sees what to upload. Their upload closes the request.
- Each document is read twice, by layout rules and by the AI (`DocumentReviewService`); when both
  agree and nothing points at the document, it's reviewed automatically (`DocumentAutoReview`).
- **Complete verification** unlocks Evaluation.

## 3b. Risk tab: evidence check, risk signals and fraud algorithms

```mermaid
flowchart LR
    RT[RiskTab.jsx] -->|GET /api/claims/id/evidence-check| EC[EvidenceCheckService<br/>story vs documents vs weather]
    RT -->|GET /api/claims/id/risk-signals| RS[RiskSignalService]
    RS --> RU[RiskSignals: 16 rules]
    RS --> PH[PhotoHash pHash]
    RS --> PDF[PDF saves + fonts]
    RS --> G[ClaimGraph rings]
    RS --> IF[AnomalyCheck<br/>Isolation Forest]
    RS --> FM[FraudModel<br/>ML.NET]
    EC --> RL[RiskLevelService<br/>Low / Medium / High]
    RU --> RL
```

- Files: `claimReview/RiskTab.jsx`, `RiskLevel.jsx`, `EvidenceCheckPanel.jsx`,
  `RiskSignalsPanel.jsx`; `Services/EvidenceCheck*.cs`, `RiskSignals.cs`, `RiskSignalService.cs`,
  `RiskLevelService.cs`, `Services/Fraud/*`.
- Every check returns a **signal**: strength (High, Medium, Low), a plain reason, related claims
  (as claim numbers), the algorithm that found it and its evidence ("Show the evidence").
- Risk level: High signal +3, Medium +2, Low +1 (at most +2), open evidence finding +2 (+3 with
  money at stake); 0–2 Low, 3–5 Medium, 6+ High. A High-risk New claim goes to a senior.
- **Refer for investigation** blocks approval until it's closed as Cleared or Fraud confirmed.
  Each closed investigation is a training example; `FraudModel.TrainAsync` retrains on close.
- Photo fingerprints are computed once per photo and stored (`ClaimDocument.PerceptualHash`).

## 4. AI reads the repair estimate (assistant, never the decider)

```mermaid
flowchart LR
    U[Adjuster clicks Analyze] --> C[DocumentAnalysisController]
    C --> S[DocumentAnalysisService]
    S -->|known layout| LR[LayoutReading<br/>plain rules, no AI]
    S -->|PDF text via PdfPig<br/>or photo| AI[(AI: Groq,<br/>Hugging Face backup)]
    LR --> V
    AI -->|JSON: shop, VIN, lines, total| S
    S --> V[Validate + compare with claim:<br/>customer, VIN, vehicle, claim no., policy]
    V --> P[Panel: Confirm / Flag / Reject]
    P -->|confirmed lines| EV[Evaluation as 'Needs review']
```

- Files: `claimReview/EstimateAnalysisPanel.jsx`, `Services/Ai/DocumentAnalysisService.cs`,
  `Services/Ai/EstimateReading.cs`, `Services/Ai/AiTextService.cs`.
- Our known estimate layouts are read by **plain rules first** (`LayoutReading`): no AI call, cost or
  limit. The AI reads everything else, or when the adjuster picks one in the "AI ▾" dropdown.
- Only the backend talks to the AI; the token never reaches the browser. A per-minute limit
  ("try again in 16s") is waited out once before giving up.
- Results are cached per file + model, and limited per document (cost control).
- The **AI summary** on the Overview tab (`ClaimSummaryService`) works the same way: summarises
  facts ClaimSphere already holds, never recommends a decision.

## 5. Evaluation → payable → decision

- Evaluation tab: repair lines (typed in or taken from the confirmed AI reading). For each line
  ClaimSphere shows the **company benchmark** for that repair type and vehicle class
  (`RepairBenchmarkService`) and suggests `min(estimate, benchmark)`. The adjuster supports,
  reduces (with a reason) or marks a line unsupported.
- **Finalize** (`POST /api/claims/{id}/evaluation/finalize`) → `ClaimEvaluationService` computes on the server:
  ```
  payable = min( max(supported loss − deductible, 0), coverage limit )      (PayableCalculator)
  ```
  If the supported loss is 75% or more of the vehicle's value → **potential total loss**, finalize blocked.
- Decision tab: **Approve** (full or partial, with the calculated amount) or **Deny** with a reason
  (`/approve`, `/deny`). The amount cannot be typed in — it comes from the evaluation.
- Approval is refused while a **promised document** is outstanding; the assigned adjuster can
  waive it with a reason (`POST /api/claims/{id}/pending-documents/{pendingId}/waive`), which is logged.

## 6. Settlement, closing, and what the customer sees

- Approved → **Start settlement** → **Record settlement** (amount, method, reference; less than
  approved needs an internal note) → **Close claim** (`ClaimSettlementService`). Denied claims can be closed directly.
- The customer's claim page (`pages/customer/ClaimDetail.jsx`, timeline in `ClaimProgress.jsx`)
  reads `GET /api/claims/{id}`, which for customers returns the **customer-safe view**
  (`CustomerClaimDto`): status, timeline, decision reason, settlement amount/date/reference.
  Never internal notes, hidden documents, review notes or AI output.

## 7. Messages and emails

```mermaid
flowchart LR
    E[An event: policy issued, sign-up,<br/>car decided, documents requested,<br/>approved, denied, closed] --> CN[CustomerNotifier]
    CN -->|signed-in customer| DB[(CustomerMessages)]
    CN --> Q[EmailQueue] --> BG[EmailBackgroundSender<br/>MailKit SMTP] --> MP[Mailpit :1025]
    DB --> UI[Messages page + bell<br/>GET /api/customer/messages]
```

- Files: `Services/Messages/*`, `Controllers/MessagesController.cs`,
  `pages/customer/Messages.jsx`, `api/messages.js`, `layout/customer/CustomerHeader.jsx`.
- One `MessageContent` (heading, highlight, facts, button) is drawn as the in-app message and as
  the email (HTML and plain text, every value escaped). Customer-facing text only.
- Emails go through a queue and a background sender, so a missing mail server never slows or
  breaks an action; a failed send is logged.

---

## Where the safety checks live (one line each)

| Check | Where |
|---|---|
| Logged in at all | `[Authorize]` on controllers; `ProtectedRoute` in the frontend |
| Right role | `[Authorize(Roles = "Adjuster")]` etc.; `ProtectedRoute allowedRoles` |
| Only your own claims (customer) | Controllers filter by the customer id in the login cookie |
| Only the assigned adjuster may act | "is this claim assigned to me" checks in the claim, document and analysis controllers |
| Forged requests from other sites | `X-Requested-With` header check in `Program.cs` + SameSite=Strict cookie |
| Safe uploads | `DocumentFileValidator` (type by file signature, 5 MB) |
| Money never from the browser | `ClaimEvaluationService` + `PayableCalculator` |
| Only your own draft is read or submitted | `ClaimDraftsController` checks the draft's customer on every intake endpoint |
| "Verified from documents" can't be faked | The form's `POST /api/claims` strips the server-only intake fields |
| AI cost on customer uploads | `Ai:MaxDocumentReadsPerCustomerPerDay` (20), counted in `AiUsageRecords` |
| Nobody takes over someone else's policy | `PolicyAccountService.LinkPolicyAsync`: number + date of birth + last name, one message for every mismatch |
| Only senior adjusters decide car requests | `PolicyAccountService.DecideAsync`; the list is empty for others |
| Approval blocked under investigation | `RiskLevelService` + the approve endpoint and `AutoApprovalService` |
| Customers never see risk or fraud details | Customer DTOs and messages carry only customer-facing text |
| Sample VINs only in development | `SampleVinController` returns 404 outside Development |

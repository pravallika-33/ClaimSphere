# E2E tests (Playwright)

Browser-driven tests of whole user journeys: a real Chrome clicks through the running app
(frontend, API and database together). They run against the separate **ClaimSphere_Verify**
database, so your everyday and demo data are never touched.

## Run

From the repo root, with Docker running. Your own backend (:5019) and frontend (:5173) can keep running:

```bash
scripts/e2e.sh                          # all tests
scripts/e2e.sh tests/risk-level.spec.ts # one file
```

It resets **ClaimSphere_Verify**, starts its backend on **:5029** and a frontend on **:5183**
(Vite forwards `/api` to :5029), runs Playwright, then stops both. Server logs go to
`local-storage/e2e-logs/`. First run only: `cd e2e && npm install && npx playwright install chromium`.

## What's covered

| File | Journey |
|---|---|
| `login.spec.ts` | Customer, adjuster and admin each land on their own dashboard; wrong password stays on the landing page; a server that is down is reported as such |
| `submit-claim.spec.ts` | Customer completes the Report a claim wizard; an injury without Bodily Injury coverage is recorded, not blocked |
| `late-documents.spec.ts` | CL16's promised estimate uploaded by Priya: read by layout rules, compared with the claim, cost filled in and severity Medium → Low; its ClaimSphere review opens under the row and closes (not additive) |
| `evidence-check.spec.ts` | CL07 (reported as hail) gets a front-collision estimate: the evidence check flags "what happened"; Dana resolves it as Not resolved (note required), undoes it, then corrects the incident type to Collision and the finding closes as "Claim corrected" (not additive; the weather lookup needs internet but the test doesn't depend on its result) |
| `risk-level.spec.ts` | CL13: the risk pill opens the Risk tab with its reasons; Alex refers it for investigation (reason required), the Claims list tags it, approval is blocked, then closing it as Cleared lifts the block (not additive) |
| `risk-signals.spec.ts` | CL14's hail photo uploaded to CL01: on the Risk tab, a High "photo already used on another claim" signal with a next step and a pre-filled request; 21 checks listed (not additive) |
| `fraud-ml.spec.ts` | A cropped, shrunk, recompressed copy of CL11's photo uploaded to CL09: the Risk tab shows "looks like a resized or cropped copy" (perceptual hashing) with both fingerprints; the admin's Fraud detection panel shows the learned model still learning (not additive) |
| `sign-up.spec.ts` | Create an account as Alicia Moreno, add PA06 (wrong date of birth refused), add a car that passes every check, add one on another policy → Alex declines with a reason → Alicia sees it under the policy and in Messages |
| `admin-policies.spec.ts` | Taylor issues a policy (a car already on PA01 refused; "Use a sample VIN"), reviews it, "We emailed the policy number"; the holder signs up and adds it |
| `homeowners-policies.spec.ts` | Taylor issues a Homeowners policy: the home (a rented-out home refused), Dwelling suggests Other Structures, belongings at actual cash value, review, PH number and address in the list; Jordan sees PH01's home and six coverages |
| `home-claims.spec.ts` | Jordan reports a kitchen fire on PH01's home with the form (cause fixed to fire or smoke, no address to type, what was damaged → Dwelling / Loss of Use, fire report to send later); Sam (Senior, Property) gets it: Homeowners in the Product column, product pills, the home on the claim page, Risk and Evaluation say what isn't available for homes yet. Taylor sees who handles which kind of claim |
| `home-evaluation.spec.ts` | CL17 end to end: Jordan sends the fire report; Sam verifies, values cabinets (60% wear), cleaning (no wear), curtains (80% maximum) and the hotel; pay now $7,960 and up to $4,880 after the repair; Full approval; first payment; Jordan uploads the final invoice; second payment from the invoice and receipts; closed (not additive) |
| `light-lob.spec.ts` | Stage 5: Taylor opens GL01 (3 terms, premium $13,350, coverages with aggregate) and its claim CL18 (claimant, lawsuit, Loss and ALAE pots, 9 money rows, 5 status changes), then WC01's CL19 (Medical and Indemnity); Daniel sees his business policy and the claim facts without reserves; Alex sees CL18 read-only |
| `promised-documents.spec.ts` | CL15's promised police report: the customer's reminder, the adjuster's due date and approval block, a waiver with a reason, then "No longer needed" for the customer (not additive: needs a fresh Verify DB) |
| `smart-intake.spec.ts` | "Upload my documents" with none to upload points the customer to the form, and leaves no unfinished claim (needs no AI) |
| `draft-resume.spec.ts` | Save and finish later survives logout and can be submitted; Discard deletes the draft |
| `address-validation.spec.ts` | Address fields show what's wrong (street, city, 2-letter state, 5-digit ZIP) and clear once fixed |
| `customer-dashboard.spec.ts` | Glance bars filter My claims; policies and the claim tracker expand |
| `flagged-document.spec.ts` | Flagging a document offers a pre-filled request; the customer sees what to send, never the internal note |
| `adjuster-dashboard.spec.ts` | Stage counts add up and match the Claims page; a stage opens its claims |
| `evaluation.spec.ts` | Adjuster evaluates CL03 line by line and approves the calculated payable |
| `settlement.spec.ts` | Settlement with a lower amount and note, closing, denied → closed, stepper, withdrawing a request |
| `session-timeout.spec.ts` | Warning at 58 idle minutes, sign-out at 60 (clock is faked); an expired session shows a clear message |
| `ai-estimate.spec.ts` | CL10's estimate gets its ClaimSphere review (layout rules, no AI), is confirmed, and its lines become a finalized evaluation |

Shared login helper: `tests/utils.ts`.

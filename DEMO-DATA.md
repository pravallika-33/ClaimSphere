# ClaimSphere demo data

What the demo database contains right after `scripts/demo-db.sh reset` (seed data as of 17 Oct 2026).
Claims, policies or accounts you create while testing are not listed here.

**New numbers (16 Oct 2026).** Policies are now **PA01, PA02…** (Auto) and claims **CL01, CL02…**.
The data is the same as before; only the numbers changed: POL-1005 is now PA05, CLM-1009 is now
CL09, and so on (drop the "10" and the dash). New claims continue from CL17, new policies from PA08.

## Presenting

### Reset or just start?

| Command | What it does | When to use it |
|---|---|---|
| `scripts/demo-db.sh reset` | Deletes the demo database and its uploaded files, empties the Mailpit inbox, and rebuilds everything listed below | **Once before the presentation**, after you have rehearsed. Every scenario then starts from the beginning (a claim you approved while rehearsing would otherwise stay approved) |
| `scripts/demo-db.sh start` | Runs the backend on the demo data as it is now | Every other time: to continue where you left off, or after a restart |

So: rehearse → stop the backend (Ctrl+C) → `scripts/demo-db.sh reset` → `scripts/demo-db.sh start` →
`cd frontend && npm run dev` → present. Reset deletes accounts, policies and claims you created while
testing. Sign in to the windows you will use no more than 30 minutes before you present: idle
sessions sign out after 60 minutes.

### Scenario 1 — a claim with proper documents: CL09 (about 5 minutes)

Daniel Kim's 2024 Hyundai Ioniq 5 was hit at a four-way stop. The estimate, police report and two
photos are already on the claim, and they all agree with it. Needs no AI. Stays **Low** risk.

| Step | Sign in as | What to do | What the audience sees |
|---|---|---|---|
| 1 | dana@ | Claims list → **CL09** → Overview | The claim, the customer's story, Low risk |
| 2 | dana@ | **Verification**: run **ClaimSphere review** on each document | The estimate and police report are **✓ Reviewed automatically**: claim CL09, policy PA05, VIN and car all match. The two photos say **Needs your review** (no AI has looked at them) |
| 3 | dana@ | Open each photo → look at it → **Confirm** | All 4 documents reviewed |
| 4 | dana@ | **Complete verification** | Policy active on the incident date, car on the policy |
| 5 | dana@ | **Evaluation** → **Add 4 lines** from the estimate → **Accept suggested amounts** → **Finalize** | The ADAS calibration ($4,600) is capped at the $4,000 EV benchmark. Supported **$10,400**, less the $1,000 deductible: payable **$9,400**, Full |
| 6 | dana@ | **Decision** → **Full approval** with an explanation | Approved, $9,400 |
| 7 | dana@ | **Start settlement** → amount $9,400, method Bank transfer, reference e.g. BT-9001 → **Record settlement** → **Close claim** | Approved → Settlement → Closed |
| 8 | daniel@ | His claim page and **Messages** (and http://localhost:8025) | "Closed", the settled amount, and two messages: approved, closed |

### Scenario 2 — a claim with errors: CL12 (about 8 minutes)

Priya Nair's 2023 Nissan Altima was backed into in a parking lot, but the repair estimate she sent
is for a **BMW X5**. Needs no AI. Shows how ClaimSphere catches the problem, how the customer is
asked to fix it, and how the risk goes down again once she does.

| Step | Sign in as | What to do | What the audience sees |
|---|---|---|---|
| 1 | sam@ | **CL12** → **Verification** → run **ClaimSphere review** on each document | The estimate's **VIN and car differ from the claim**. The claim jumps to **High risk** (header pill): the estimate is for a different car, the police report adds the town (Edison, NJ), and Priya has 5 claims in 12 months |
| 2 | sam@ | **Risk** tab | The two findings and the risk signals, each in plain words |
| 3 | sam@ | Estimate → **Flag** with a note ("Estimate is for a BMW X5, not the Altima") | Nothing reaches Priya yet: **a flag is internal** |
| 4 | sam@ | **Request a corrected estimate** (pre-filled) → **Send** | The claim moves to **More information required**; Priya gets a message and an email |
| 5 | priya@ | Dashboard → **Needs your action** → upload `sample-documents/CL12/to-upload/altima-repair-estimate-corrected.pdf` | She sees what to send, never the internal flag note |
| 6 | sam@ | **Resume review**. Change the old estimate's type to **Other** and mark it reviewed | The new estimate is **✓ Reviewed automatically**; the "different car" finding closes itself (**Fixed by a new document**); risk drops to Medium |
| 7 | sam@ | **Risk** tab → the police-report town finding → **Honest mistake**, note "Same parking lot; the claim left out the town" | Risk drops again |
| 8 | sam@ | Review the police report and the photo (**Confirm**) → **Complete verification** | |
| 9 | sam@ | **Evaluation** → **Add 3 lines** from the corrected estimate → **Accept suggested amounts** → **Finalize** → **Decision**: **Full approval** | Supported $3,130, less the $1,000 deductible: payable **$2,130** |

### Scenario 3 — fraud checks (about 3 minutes)

| Step | Sign in as | What to do | What the audience sees |
|---|---|---|---|
| 1 | alex@ | **CL01** (Jordan) → **Risk** tab | Low risk, no signals, "What ClaimSphere checks (21)" |
| 2 | alex@ | **Verification** → **Upload** → type Damage Photo → `sample-documents/CL14/attached/ioniq5-hail.jpg` (Daniel's photo from his own claim) | "Risk signals: 1 needs a look" |
| 3 | alex@ | **Risk** tab | **A photo was already used on another claim** (High), naming CL14 · another customer, with a next step and a pre-filled **Request information** |
| 4 | alex@ | **Refer for investigation** with a reason | "Under investigation" tag; approval is blocked until it is closed as Cleared or Fraud confirmed |
| 5 | taylor@ | Admin dashboard → **Fraud detection** | The five advanced checks and what each one needs. Rings, outliers and the learned model need more data than the demo has, so they show "Learning" |

Variation: crop and re-save `sample-documents/CL11/attached/model-y-rear.jpg` in Preview (File →
Export, lower quality), upload it to CL09 as dana@: the Risk tab says it **looks like a resized or
cropped copy of a photo on CL11** (photo fingerprints).

**Optional add-on — a story that doesn't fit: CL07.** As dana@, open CL07 (Jordan reported **hail**),
Start review, and upload `sample-documents/intake/7-jordan-hail-claim-collision-estimate/camry-front-estimate.pdf`
as a repair estimate. The **Risk** tab's evidence check says the estimate points to a **collision**.
**Correct the incident type** to Collision: the coverage moves and the finding closes as "Claim
corrected".

More scenarios (partial approval CL10, total loss CL13, nothing covered CL14, supplements CL03,
settlement CL05, promised documents CL15, smart intake) are in `sample-documents/README.md`.

## At a glance

| | Count |
|---|---|
| Claims | **19**: 16 car claims, 1 home claim (CL17), 1 General Liability (CL18) and 1 Workers' Comp (CL19) |
| Policies | **7**: 5 on customer accounts, 2 waiting for the holder to sign up |
| Customers with an account | 5 (Jordan, Priya, Marcus, Elena, Daniel) |
| Policyholders without an account | 2 (Alicia Moreno, Noah Patel) |
| Staff | 3 adjusters (Alex, Sam senior; Dana junior) and 1 admin (Taylor). Alex handles car claims, Sam home claims, Dana both |

**Claims by status**

| Status | Claims | Which |
|---|---|---|
| New (not reviewed yet) | 6 | CL02, CL07, CL08, CL11, CL16, CL17 |
| Under review | 8 | CL01, CL03, CL09, CL10, CL12, CL13, CL14, CL15 |
| More information required | 1 | CL04 |
| Approved | 1 | CL05 |
| Denied | 1 | CL06 |

## Logins

Every login uses the password `Test@123`.

| Who | Email | Role |
|---|---|---|
| Jordan Rivera | jordan@test.com | Customer |
| Priya Nair | priya@test.com | Customer |
| Marcus Bell | marcus@test.com | Customer |
| Elena Garcia | elena@test.com | Customer |
| Daniel Kim | daniel@test.com | Customer |
| Alex Chen | alex@test.com | Adjuster, senior |
| Sam Whitfield | sam@test.com | Adjuster, senior |
| Dana Osei | dana@test.com | Adjuster, junior |
| Taylor Brooks | taylor@test.com | Admin |

Alicia Moreno (born Apr 12, 1990, PA06) and Noah Patel (born Nov 2, 1988, PA07) have no
login: create an account with their last name and date of birth, then add the policy.

## Generated history (stage 8)

The data generator (`tools/ClaimSphere.DataGen`) adds five years of made-up history (Nov 2021 to the run's date):
5,000 customers (about 4,000 people, 1,000 businesses) with ~6,900 policies across all 13 products, ~2,500 claims
(about 110 still open), and adjusters hired from the workload. It is in the Azure database (`ClaimSphere-Fabrics`,
run 1 on 28 Oct 2026) and in the local practice copy `ClaimSphere_Rehearsal`; not in the demo database. Most
generated customers have no login ("Waiting for sign-up"), like an insurer's customers who never went online.

| Command (with `DATAGEN_CONNECTION` set to the database) | What it does |
|---|---|
| `dotnet run --project tools/ClaimSphere.DataGen -- runs` | Lists the generation runs and what each made |
| `dotnet run --project tools/ClaimSphere.DataGen -- generate --customers 5000 --seed 42` | Writes a run (add `--azure` for Azure SQL, after a backup) |
| `dotnet run --project tools/ClaimSphere.DataGen -- remove --run 1` | Deletes one run's rows and nothing else |

Generated logins (password `Test@123`; the same seed gives the same people):

| Who | Email | Role |
|---|---|---|
| Luis Shah, Caleb Fischer, Grace Lopez, Sofia Yamada, Luis Castillo, Dmitri Ortiz, Hector Yamada | luis.shah@test.com, caleb.fischer@test.com, grace.lopez@test.com, sofia.yamada@test.com, luis.castillo@test.com, dmitri.ortiz@test.com, hector.yamada@test.com | Adjusters, car claims |
| Marcus Cohen, Lucy Okafor | marcus.cohen@test.com, lucy.okafor@test.com | Adjusters, property claims |
| Nora Johnson | nora.johnson@test.com | Adjuster, liability claims |
| Daniel O'Brien, Daniel Russo, Andre Hughes | daniel.obrien@test.com, daniel.russo@test.com, andre.hughes@test.com | Adjusters, workers' comp claims |
| Luis Chen | luis.chen.100003@example.com | Customer: car only |
| Ryan Silva | ryan.silva.100026@example.com | Customer: home |
| Nadia Mehta | nadia.mehta.100015@example.com | Customer: car and home |
| James Fischer | james.fischer.100029@example.com | Business: General Liability |
| Andre Ibrahim | andre.ibrahim.100036@example.com | Business: Workers' Comp |

Generated adjusters take new app claims too (automatic assignment), as well as Alex, Sam and Dana.

## Adjusters and their claims

Workload is in points: a Low claim is 1, Medium 2, High 3, half while it waits on the customer.
Approved and denied claims don't count.

A new claim goes only to an adjuster who handles its kind (LOB Phase 4b, set on the admin's Employees
page): **Auto** for car claims, **Property** for home claims. Claims they already have stay with them.

| Adjuster | Level | Handles | Capacity | Claims assigned | Open | Workload |
|---|---|---|---|---|---|---|
| Alex Chen | Senior | Auto | 15 | CL01, CL04, CL08, CL13, CL14 | 5 | 8 / 15 |
| Dana Osei | Junior | Auto, Property | 15 | CL02, CL05, CL07, CL09, CL10, CL11, CL15, CL16 | 7 | 13 / 15 |
| Sam Whitfield | Senior | Property | 15 | CL03, CL06, CL12, CL17 | 3 | 7 / 15 |

Sam keeps his car claims (CL03, CL06, CL12); new car claims go to Alex or Dana, new home claims to Sam
or Dana (High-severity ones to Sam, the senior).

## Claims

| Claim | Customer | Policy | Car or home | What happened | Status | Severity | Reported loss | Adjuster |
|---|---|---|---|---|---|---|---|---|
| CL01 | Jordan Rivera | PA01 | 2024 Toyota Camry | Collision | Under review | Medium | $4,200 | Alex |
| CL02 | Elena Garcia | PA04 | 2023 Honda Civic | Windshield damage | New | Low | $850 | Dana |
| CL03 | Priya Nair | PA02 | 2025 BMW X5 | Multi-vehicle collision | Under review | High | $18,500 | Sam |
| CL04 | Priya Nair | PA02 | 2023 Nissan Altima | Hit-and-run collision | More information required | Medium | $3,600 | Alex |
| CL05 | Marcus Bell | PA03 | 2024 Tesla Model Y | Vandalism | Approved ($850 payable) | Low | $1,850 | Dana |
| CL06 | Marcus Bell | PA03 | 2024 Tesla Model Y | Storm-related rollover | Denied | High | $21,000 | Sam |
| CL07 | Jordan Rivera | PA01 | 2024 Toyota Camry | Hail damage | New | Medium | $4,800 | Dana |
| CL08 | Priya Nair | PA02 | 2023 Nissan Altima | Fender bender | New | Low | $650 | Alex |
| CL09 | Daniel Kim | PA05 | 2024 Hyundai Ioniq 5 | Front-end collision | Under review | Medium | $11,000 | Dana |
| CL10 | Elena Garcia | PA04 | 2025 Mercedes-Benz GLE | Vandalism, keyed doors | Under review | Medium | $6,000 | Dana |
| CL11 | Marcus Bell | PA03 | 2024 Tesla Model Y | Rear-end collision | New | Medium | $4,400 | Dana |
| CL12 | Priya Nair | PA02 | 2023 Nissan Altima | Parking lot collision | Under review | Low | $3,200 | Sam |
| CL13 | Elena Garcia | PA04 | 2023 Honda Civic | Highway collision | Under review | High | $24,000 | Alex |
| CL14 | Daniel Kim | PA05 | 2024 Hyundai Ioniq 5 | Hail damage | Under review | Low | $3,800 | Alex |
| CL15 | Marcus Bell | PA03 | 2024 Tesla Model Y | Collision | Under review | Medium | $3,220 | Dana |
| CL16 | Priya Nair | PA02 | 2023 Nissan Altima | Collision | New | Medium | Estimate to come | Dana |
| CL17 | Jordan Rivera | PH01 | ⌂ 48 Maple Avenue, Edison | Kitchen fire (fire or smoke) | New | High | $18,500 | Sam |
| CL18 | Daniel Kim | GL01 | Harbor Point Bistro LLC · claimant Maria Lopez | Guest slipped in the dining room (lawsuit) | Closed | High | Total cost $38,600 | Alex |
| CL19 | Elena Garcia | WC01 | Garcia Landscaping LLC · injured Luis Ortiz | Back strain lifting pavers | Closed | Medium | Total cost $9,980 | Alex |

**CL18 and CL19 (stage 5):** examples of what the data generator will make: closed claims with exact money
records (Loss + ALAE for liability; Medical + Indemnity for workers' comp) and status histories. They are
read-only: Taylor → Policies → GL01 or WC01 → the claim; Alex sees them read-only too.

**CL17 (home claim, LOB Phase 4b):** a pan caught fire on Oct 18, 2026 at 7:40 PM. Damaged: the house
(Dwelling) and belongings (Personal Property); the family is staying elsewhere since Oct 18 (Loss of Use)
and the home isn't safe to live in. The fire department came (report EFD-2026-1184); Jordan promised to
send the report later (due 14 days after the database was built). Two photos are attached; the report
and a contractor's estimate are in `sample-documents/home/1-jordan-kitchen-fire/later/` for uploading.
The Risk tab says what isn't available for homes yet.

**Evaluating and paying CL17 (LOB Phase 4c):** each item has a replacement cost, a kind of item (its
typical lifespan) and an age; wear = age ÷ lifespan, at most 80%. With the contractor's estimate
($17,500), belongings ($1,000) and the hotel ($3,340), Jordan gets **$12,657 now** (worth today less the
one $1,000 deductible) and **up to $8,183 after the repair**, paid once he uploads the final invoice
(`later/raritan-final-invoice.pdf`, and `later/replacement-receipts.pdf` for belongings) within 180 days.

## Policies

| Policy | Holder | Account | Period | Cars | Claims |
|---|---|---|---|---|---|
| PA01 | Jordan Rivera | Linked | Jan 1 – Dec 31, 2026 | 1 (2024 Toyota Camry) | 2 |
| PA02 | Priya Nair | Linked | Jan 1 – Dec 31, 2026 | 2 (2023 Nissan Altima, 2025 BMW X5) | 5 |
| PA03 | Marcus Bell | Linked | Mar 1, 2026 – Feb 28, 2027 | 1 (2024 Tesla Model Y) | 4 |
| PA04 | Elena Garcia | Linked | Jan 1 – Dec 31, 2026 | 2 (2023 Honda Civic, 2025 Mercedes-Benz GLE) | 3 |
| PA05 | Daniel Kim | Linked | Apr 1, 2026 – Mar 31, 2027 | 1 (2024 Hyundai Ioniq 5) | 2 |
| PA06 | Alicia Moreno | Waiting for sign-up | Oct 1, 2026 – Sep 30, 2027 | 1 (2021 Honda Accord) | 0 |
| PA07 | Noah Patel | Waiting for sign-up | Oct 1, 2026 – Sep 30, 2027 | 1 (2022 Ford Escape) | 0 |
| GL01 | Daniel Kim | Linked | Jan 1, 2024 – Dec 31, 2026 (3 terms, premium $4,200 / $4,450 / $4,700) | Business: Harbor Point Bistro LLC (restaurant, 22 employees) | 1 |
| WC01 | Elena Garcia | Linked | Apr 1, 2025 – Mar 31, 2027 (2 terms, premium $18,200 / $18,900) | Business: Garcia Landscaping LLC (18 employees, payroll $720,000) | 1 |
| PH01 | Jordan Rivera | Linked | Jan 1 – Dec 31, 2026 | Home: 48 Maple Avenue, Edison, NJ 08817 (1998, frame, rebuild $385,000; roof asphalt 2015; Garden State Home Loans) | 1 |

**PH01 (Homeowners, LOB Phase 4a):**
- **Coverages:** Dwelling $385,000 (deductible $1,000, extended replacement +25%), Other Structures $38,500, Personal Property $192,500 (replacement cost), Loss of Use $77,000 (24 months), Personal Liability $300,000 per occurrence, Medical Payments $5,000 per person.
- **Where it exists:** PH01 and CL17 are seeded only on freshly built databases (Demo after a reset, Verify). On Azure, issue a Homeowners policy yourself (Policies → + New policy → Homeowners), link it to a customer, then report a fire claim from that customer's Dashboard.

Policies issued by the admin (Policies → + New policy) get the next number for their product: PA08 (Auto) or PH02 (Homeowners) on a fresh database.

## VINs for demos

When adding a car (admin: **Policies → + New policy**; customer: **My policies → + Add a vehicle**),
the quickest way is **Use a sample VIN** next to the VIN box: one click fills in a valid VIN that no
car in ClaimSphere has yet, and the car fills in from it. (It appears only while running ClaimSphere
for development.)

Or copy one of these. Each is valid (right check digit) and decodes to the car shown. A car can be
on only one active policy, so each VIN works once until you run `scripts/demo-db.sh reset`.

| VIN | Car | Class |
|---|---|---|
| `2T3RWRFV5PW410201` | 2023 Toyota RAV4 | Standard |
| `1HGCV1F30MA420302` | 2021 Honda Accord | Standard |
| `1FMCU9J96NU430403` | 2022 Ford Escape | Standard |
| `4T1G11AK1PU440504` | 2023 Toyota Camry | Standard |
| `2HGFE2F54NH450605` | 2022 Honda Civic | Standard |
| `5YJ3E1EA1PF460706` | 2023 Tesla Model 3 | EV |
| `1N4BL4BV4NN470807` | 2022 Nissan Altima | Standard |
| `KM8KN4AE2PU480908` | 2023 Hyundai Ioniq 5 | EV |
| `2GNAXKEV7N6491009` | 2022 Chevrolet Equinox | Standard |
| `4S4BTAFC2M3501110` | 2021 Subaru Outback | Standard |
| `1C4RJFAG3MC511211` | 2021 Jeep Grand Cherokee | Standard |
| `3MW5R1J06M8521312` | 2021 BMW 330i | Luxury |
| `WBA53BH04NC531413` | 2022 BMW 530i | Luxury |
| `JTDKAMFU9N3541514` | 2022 Toyota Prius | Standard |
| `2T3RWRFVXPW612001` | 2023 Toyota RAV4 | Standard |
| `1HGCV1F31MA622002` | 2021 Honda Accord | Standard |
| `1FMCU9J93NU632003` | 2022 Ford Escape | Standard |
| `4T1G11AK5PU642004` | 2023 Toyota Camry | Standard |
| `2HGFE2F54NH652005` | 2022 Honda Civic | Standard |
| `5YJ3E1EA8PF662006` | 2023 Tesla Model 3 | EV |

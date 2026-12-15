# Fabric notebook source

# METADATA ********************

# META {
# META   "kernel_info": {
# META     "name": "synapse_pyspark"
# META   },
# META   "dependencies": {}
# META }

# MARKDOWN ********************

# # nb_silver: `lh_bronze` → `lh_silver`
#
# Stage 9d (docs/STAGE9-FABRIC-PLAN.md). Turns the raw copies into one clean table per business thing, rebuilt whole on
# every run (the largest is about 80,000 rows):
#
# | Rule | Example |
# |---|---|
# | Latest version of each row | CL2041 copied three times today (New, Under review, Approved) → one row, Approved |
# | Numbers → names (ReferenceCodes) | status 6 → "Settlement in progress"; product 6 → "General Liability", family "Liability" |
# | UTC times → New Jersey dates, as the app does (`BusinessClock.DateOn`) | a claim filed 10 pm on 31 Dec 2025 in New Jersey is stored as 03:00 UTC on 1 Jan; reported **31 Dec 2025** |
# | Merged duplicate customers folded into the record they were merged into, and left out as customers | Jordan #10 → #1 |
# | A row whose parent hasn't arrived waits (decision 9.7) | a claim copied before its new policy: left out, listed in `dq_issues`, included next run |
# | Checks written to `dq_issues`, never dropped silently | a closed claim with money still set aside |
#
# Customer rules: state = the state of the customer's first policy; a business if any of their policies insures a
# business; customer since = the start of their first policy.

# CELL ********************

from datetime import datetime, timezone

from pyspark.sql import DataFrame, Window
from pyspark.sql import functions as F

spark.conf.set("spark.sql.session.timeZone", "UTC")
BUSINESS_TIME_ZONE = "America/New_York"
RUN_AT = datetime.now(timezone.utc)


def tables_path(lakehouse):
    item = notebookutils.lakehouse.get(lakehouse)
    item_id = item["id"] if isinstance(item, dict) else item.id
    workspace_id = notebookutils.runtime.context["currentWorkspaceId"]
    return f"abfss://{workspace_id}@onelake.dfs.fabric.microsoft.com/{item_id}/Tables"


BRONZE = tables_path("lh_bronze")
SILVER = tables_path("lh_silver")

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Bronze: the latest version of each row. Rows from a "changes" run are added on top of the nightly full copy, so a row
# can be there several times; the one most recently changed (then most recently loaded) wins.
KEYS = {
    "Customers": ["Id"], "Policies": ["Id"], "PolicyTerms": ["Id"], "PolicyCoverages": ["Id"],
    "InsuredBusinesses": ["Id"], "InsuredProperties": ["Id"], "Vehicles": ["Id"], "PolicyVehicles": ["Id"],
    "Claims": ["Id"], "ClaimCoverages": ["Id"], "ThirdPartyClaimants": ["Id"],
    "LiabilityClaimDetails": ["ClaimId"], "WorkersCompClaimDetails": ["ClaimId"],
    "Employees": ["Id"], "EmployeeSpecialties": ["EmployeeId", "Family"],
    "ClaimTransactions": ["Id"], "ClaimStatusHistory": ["Id"],
    "ReferenceCodes": ["Kind", "Code"], "CoverageDefinitions": ["CoverageType", "ProductLine"], "Departments": ["Id"],
}


def bronze(view) -> DataFrame:
    rows = spark.read.format("delta").load(f"{BRONZE}/{view}")
    order = [F.col("LastChangedAt").desc()] if "LastChangedAt" in rows.columns else []
    latest = Window.partitionBy(*KEYS[view]).orderBy(*order, F.col("_loaded_at").desc())
    return (rows.withColumn("_n", F.row_number().over(latest)).where("_n = 1")
            .drop("_n", "_loaded_at", "_run_id"))


def nj_date(column):
    # The New Jersey date of a UTC time, as the app's BusinessClock.DateOn.
    return F.to_date(F.from_utc_timestamp(F.col(column), BUSINESS_TIME_ZONE))


codes = bronze("ReferenceCodes").collect()


def name_of(kind, column):
    # Numbers → names from ReferenceCodes, e.g. ClaimStatus 6 → "Settlement in progress".
    pairs = [x for r in codes if r["Kind"] == kind for x in (F.lit(r["Code"]), F.lit(r["Name"]))]
    return F.create_map(*pairs)[F.col(column)]


def family_of(column):
    # A product's family code (ReferenceCodes GroupCode), e.g. General Liability → 2 (Liability).
    pairs = [x for r in codes if r["Kind"] == "ProductLine" for x in (F.lit(r["Code"]), F.lit(r["GroupCode"]))]
    return F.create_map(*pairs)[F.col(column)]


issues = []   # (table, row_id, rule) DataFrames, written to dq_issues at the end


def issue(df, table, id_column, rule):
    issues.append(df.select(F.lit(table).alias("table"), F.col(id_column).cast("string").alias("row_id"),
                            F.lit(rule).alias("rule")))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Policies and customers.

customers_raw = bronze("Customers")

# The record each customer really is: merged records point at the one they were merged into (up to three in a row).
links = customers_raw.select(F.col("Id").alias("_id"), F.col("MergedIntoCustomerId").alias("_into"))
canonical = customers_raw.select(F.col("Id").alias("CustomerId"), F.coalesce("MergedIntoCustomerId", "Id").alias("_to"))
for _ in range(3):
    canonical = (canonical.join(links, canonical._to == links._id, "left")
                 .select("CustomerId", F.coalesce("_into", "_to").alias("_to")))
canonical = canonical.withColumnRenamed("_to", "customer_id")

policies_raw = bronze("Policies")
policies_waiting = policies_raw.join(customers_raw.select(F.col("Id").alias("CustomerId")), "CustomerId", "left_anti")
issue(policies_waiting, "policy", "Id", "waiting for its customer")

terms_raw = bronze("PolicyTerms")
term_summary = terms_raw.groupBy(F.col("PolicyId").alias("Id")).agg(
    F.min("EffectiveDate").alias("first_term_start"), F.count(F.lit(1)).alias("terms"))
business = bronze("InsuredBusinesses").select(
    F.col("PolicyId").alias("Id"), F.col("LegalName").alias("business_name"), F.col("Industry").alias("industry"),
    F.col("Employees").alias("business_employees"), F.col("AnnualRevenue").alias("business_revenue"),
    F.col("AnnualPayroll").alias("business_payroll"))
home = bronze("InsuredProperties").select(
    F.col("PolicyId").alias("Id"), F.col("City").alias("home_city"), F.col("Zip").alias("home_zip"),
    F.col("YearBuilt").alias("home_year_built"), F.col("ReplacementCost").alias("home_rebuild_cost"))

policy = (policies_raw.join(policies_waiting.select("Id"), "Id", "left_anti")
          .join(canonical, "CustomerId", "left")
          .join(term_summary, "Id", "left").join(business, "Id", "left").join(home, "Id", "left")
          .select(F.col("Id").alias("policy_id"), F.col("PolicyNumber").alias("policy_number"),
                  F.col("ProductLine").alias("product_code"), name_of("ProductLine", "ProductLine").alias("product"),
                  family_of("ProductLine").alias("family_code"),
                  F.col("State").alias("state"), F.col("Status").alias("status_code"),
                  name_of("PolicyStatus", "Status").alias("status"), F.col("CancelledOn").alias("cancelled_on"),
                  name_of("PolicyEndReason", "EndReason").alias("end_reason"), "customer_id",
                  "business_name", "industry", "business_employees", "business_revenue", "business_payroll",
                  "home_city", "home_zip", "home_year_built", "home_rebuild_cost",
                  "first_term_start", F.coalesce("terms", F.lit(0)).alias("terms"),
                  F.col("GenerationRunId").alias("generation_run_id")))
policy = policy.withColumn("family", name_of("ProductFamily", "family_code")).cache()
issue(policy.where("terms = 0"), "policy", "policy_id", "has no terms")

# Customers: every record that isn't merged away and holds at least one policy.
first_policy = Window.partitionBy("customer_id").orderBy(F.col("first_term_start").asc_nulls_last(), "policy_id")
per_customer = (policy.withColumn("_first", F.row_number().over(first_policy) == 1)
                .groupBy("customer_id").agg(
                    F.min("first_term_start").alias("customer_since"),
                    F.max(F.col("business_name").isNotNull().cast("int")).alias("_business"),
                    F.max(F.when(F.col("_first"), F.col("state"))).alias("state"),
                    F.count(F.lit(1)).alias("policies")))
customer = (customers_raw.where("MergedIntoCustomerId IS NULL").withColumnRenamed("Id", "customer_id")
            .join(per_customer, "customer_id")
            .select("customer_id", F.concat_ws(" ", "FirstName", "LastName").alias("name"),
                    F.when(F.col("_business") == 1, "Business").otherwise("Person").alias("kind"),
                    F.col("AgeBand").alias("age_band"),
                    F.coalesce(name_of("Gender", "Gender"), F.lit("Unknown")).alias("gender"),
                    "state", "customer_since", "policies", F.col("GenerationRunId").alias("generation_run_id")))

# Terms of the policies that are here.
policy_term = (terms_raw.join(policy.select(F.col("policy_id").alias("PolicyId")), "PolicyId")
               .select(F.col("Id").alias("term_id"), F.col("PolicyId").alias("policy_id"),
                       F.col("TermNumber").alias("term_number"), name_of("TermType", "TermType").alias("term_type"),
                       F.col("EffectiveDate").alias("effective_date"), F.col("ExpirationDate").alias("expiration_date"),
                       F.col("WrittenPremium").alias("written_premium"),
                       F.col("RetroactiveDate").alias("retroactive_date")))

# Coverages, named as the loss run names them: the product's own name for it, else the general one.
definitions = bronze("CoverageDefinitions").select(
    F.col("CoverageType").alias("_type"), F.col("ProductLine").alias("_product"), F.col("DisplayName").alias("_name"))
coverage = (bronze("PolicyCoverages")
            .join(policy.select(F.col("policy_id").alias("PolicyId"), "product_code"), "PolicyId")
            .join(definitions, (F.col("CoverageType") == F.col("_type")) & (F.col("product_code") == F.col("_product")), "left")
            .select(F.col("Id").alias("coverage_id"), F.col("PolicyId").alias("policy_id"),
                    F.col("PolicyTermId").alias("term_id"), F.col("CoverageType").alias("coverage_code"),
                    F.coalesce("_name", name_of("CoverageType", "CoverageType")).alias("coverage"),
                    F.col("IsIncluded").alias("included"), F.col("Limit").alias("limit"),
                    F.col("Deductible").alias("deductible"), F.col("PerPersonLimit").alias("per_person_limit"),
                    F.col("PerAccidentLimit").alias("per_accident_limit"),
                    F.col("AggregateLimit").alias("aggregate_limit")))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Claims, their status changes and their money record.

claims_raw = bronze("Claims")
claims_waiting = claims_raw.join(policy.select(F.col("policy_id").alias("PolicyId")), "PolicyId", "left_anti")
issue(claims_waiting, "claim", "Id", "waiting for its policy")

third_party = bronze("ThirdPartyClaimants").select(
    F.col("Id").alias("ThirdPartyClaimantId"), F.col("Name").alias("claimant"),
    F.col("RepresentedByAttorney").alias("claimant_has_attorney"), F.col("DemandAmount").alias("claimant_demand"))
liability = bronze("LiabilityClaimDetails").select(
    F.col("ClaimId").alias("Id"), name_of("LiabilityAllegation", "Allegation").alias("allegation"),
    F.col("LawsuitFiled").alias("lawsuit_filed"), F.col("LawsuitFiledOn").alias("lawsuit_filed_on"))
workers_comp = bronze("WorkersCompClaimDetails").select(
    F.col("ClaimId").alias("Id"), name_of("WorkInjuryType", "Injury").alias("injury"),
    F.col("BodyPart").alias("body_part"), F.col("LostTime").alias("lost_time"),
    F.col("LostTimeDays").alias("lost_time_days"), F.col("BackToWorkOn").alias("back_to_work_on"))

claim = (claims_raw.join(claims_waiting.select("Id"), "Id", "left_anti")
         .join(policy.select(F.col("policy_id").alias("PolicyId"), "product_code", "product", "family_code", "family",
                             "state", F.col("customer_id").alias("_customer")), "PolicyId")
         .join(third_party, "ThirdPartyClaimantId", "left")
         .join(liability, "Id", "left").join(workers_comp, "Id", "left")
         .select(F.col("Id").alias("claim_id"), F.col("ClaimNumber").alias("claim_number"),
                 F.col("PolicyId").alias("policy_id"), F.col("PolicyTermId").alias("term_id"),
                 F.col("_customer").alias("customer_id"),
                 "product_code", "product", "family_code", "family", "state",
                 name_of("ClaimantType", "ClaimantType").alias("claimant_type"), "claimant", "claimant_has_attorney",
                 F.col("AssignedEmployeeId").alias("adjuster_id"),
                 name_of("IncidentType", "IncidentType").alias("cause"), F.col("IncidentTypeLabel").alias("what_happened"),
                 F.col("IncidentDate").alias("date_of_loss"),
                 F.col("CreatedAt").alias("reported_at"), nj_date("CreatedAt").alias("reported_on"),
                 nj_date("DecidedAt").alias("decided_on"), nj_date("ClosedAt").alias("closed_on"),
                 F.col("Status").alias("status_code"), name_of("ClaimStatus", "Status").alias("status"),
                 name_of("ClaimSeverity", "Severity").alias("severity"),
                 name_of("DecisionType", "DecisionType").alias("decision_type"),
                 # What was claimed, as on the loss run: the claimant's demand on liability claims, else the customer's figure.
                 F.when(F.col("family_code") == 2, F.col("claimant_demand")).otherwise(F.col("ReportedLossAmount")).alias("claimed"),
                 F.col("EstimatedLossAmount").alias("estimated"), F.col("PayableAmount").alias("payable"),
                 F.col("HeldBackAmount").alias("held_back"),
                 "allegation", "lawsuit_filed", "lawsuit_filed_on",
                 "injury", "body_part", "lost_time", "lost_time_days", "back_to_work_on",
                 F.col("GenerationRunId").alias("generation_run_id")))
claim = claim.cache()
claim_ids = claim.select(F.col("claim_id").alias("ClaimId"))

claim_status_change = (bronze("ClaimStatusHistory").join(claim_ids, "ClaimId")
                       .select(F.col("Id").alias("change_id"), F.col("ClaimId").alias("claim_id"),
                               F.col("FromStatus").alias("from_status_code"), name_of("ClaimStatus", "FromStatus").alias("from_status"),
                               F.col("ToStatus").alias("status_code"), name_of("ClaimStatus", "ToStatus").alias("status"),
                               F.col("ChangedAt").alias("changed_at"), nj_date("ChangedAt").alias("changed_on"),
                               F.col("IsReconstructed").alias("is_reconstructed")))

# The money record. Paid = payments; still to pay = reserves − payments; total cost = payments − recoveries + still to pay
# (LossRunService). Each row carries what it adds to each.
money = bronze("ClaimTransactions")
issue(money.join(claim_ids, "ClaimId", "left_anti"), "money_movement", "Id", "waiting for its claim")
kind = F.col("TransactionType")   # 0 reserve set, 1 reserve change, 2 payment, 3 recovery
money_movement = (money.join(claim_ids, "ClaimId")
                  .select(F.col("Id").alias("money_id"), F.col("ClaimId").alias("claim_id"),
                          F.col("TransactionType").alias("kind_code"), name_of("TransactionType", "TransactionType").alias("kind"),
                          F.col("ReserveBucket").alias("pot_code"), name_of("ReserveBucket", "ReserveBucket").alias("pot"),
                          F.col("Amount").alias("amount"), F.col("EffectiveDate").alias("effective_date"),
                          F.col("CreatedAt").alias("created_at"), F.col("IsReconstructed").alias("is_reconstructed"),
                          F.when(kind == 2, F.col("Amount")).otherwise(F.lit(0)).cast("decimal(18,2)").alias("paid"),
                          F.when(kind == 3, F.col("Amount")).otherwise(F.lit(0)).cast("decimal(18,2)").alias("recovered"),
                          F.when(kind.isin(0, 1), F.col("Amount")).when(kind == 2, -F.col("Amount"))
                           .otherwise(F.lit(0)).cast("decimal(18,2)").alias("still_to_pay_change"),
                          # payments − recoveries + (reserves − payments) = reserves − recoveries
                          F.when(kind.isin(0, 1), F.col("Amount")).when(kind == 3, -F.col("Amount"))
                           .otherwise(F.lit(0)).cast("decimal(18,2)").alias("total_cost_change")))
# Each row carries what it adds, so any "as of" figure is a plain sum of the rows dated up to that day.

# Adjusters (every employee, with the kinds of claim they handle).
specialties = (bronze("EmployeeSpecialties").withColumn("_family", name_of("ProductFamily", "Family"))
               .groupBy(F.col("EmployeeId").alias("Id"))
               .agg(F.concat_ws(", ", F.sort_array(F.collect_list("_family"))).alias("specialties")))
adjuster = (bronze("Employees").join(specialties, "Id", "left")
            .select(F.col("Id").alias("adjuster_id"), F.concat_ws(" ", "FirstName", "LastName").alias("name"),
                    name_of("EmployeeRole", "Role").alias("role"), name_of("AdjusterLevel", "AdjusterLevel").alias("level"),
                    F.coalesce("specialties", F.lit("Auto")).alias("specialties"),
                    F.col("IsActive").alias("active"), F.col("IsSystem").alias("is_system"),
                    F.col("GenerationRunId").alias("generation_run_id")))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Checks: problems are listed, not dropped.

totals_now = money_movement.groupBy("claim_id").agg(F.sum("still_to_pay_change").alias("still_to_pay"))
closed_with_money = (claim.where(F.col("status_code").isin(5, 7))   # Denied, Closed
                     .join(totals_now, "claim_id").where("still_to_pay <> 0"))
issue(closed_with_money, "claim", "claim_id", "closed or denied with money still set aside")

term_dates = policy_term.select("term_id", F.col("policy_id").alias("_term_policy"), "effective_date", "expiration_date")
claim_terms = claim.join(term_dates, "term_id", "left")
issue(claim_terms.where("_term_policy IS NULL OR _term_policy <> policy_id"), "claim", "claim_id",
      "its term isn't one of its policy's terms")
issue(claim_terms.where("date_of_loss < effective_date OR date_of_loss > expiration_date"), "claim", "claim_id",
      "date of loss outside its term")

last_change = Window.partitionBy("claim_id").orderBy(F.col("changed_at").desc(), F.col("change_id").desc())
latest_status = (claim_status_change.withColumn("_n", F.row_number().over(last_change)).where("_n = 1")
                 .select("claim_id", F.col("status_code").alias("_history_status")))
issue(claim.join(latest_status, "claim_id", "left").where("_history_status IS NULL OR _history_status <> status_code"),
      "claim", "claim_id", "status history doesn't end at the current status")

dq_issues = issues[0]
for more in issues[1:]:
    dq_issues = dq_issues.unionByName(more)
dq_issues = dq_issues.withColumn("found_at", F.lit(RUN_AT))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Write silver: every table replaced whole.
SILVER_TABLES = {
    "customer": customer, "policy": policy, "policy_term": policy_term, "coverage": coverage, "claim": claim,
    "claim_status_change": claim_status_change, "money_movement": money_movement, "adjuster": adjuster,
    "dq_issues": dq_issues,
}
written = {}
for name, df in SILVER_TABLES.items():
    df.write.format("delta").mode("overwrite").option("overwriteSchema", "true").save(f"{SILVER}/{name}")
    written[name] = spark.read.format("delta").load(f"{SILVER}/{name}").count()

display(spark.createDataFrame(list(written.items()), "table string, rows long"))
display(spark.read.format("delta").load(f"{SILVER}/dq_issues").groupBy("table", "rule").count())

import json
notebookutils.notebook.exit(json.dumps(written))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

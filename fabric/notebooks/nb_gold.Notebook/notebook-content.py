# Fabric notebook source

# METADATA ********************

# META {
# META   "kernel_info": {
# META     "name": "synapse_pyspark"
# META   },
# META   "dependencies": {}
# META }

# MARKDOWN ********************

# # nb_gold: `lh_silver` → `lh_gold` (star schema for Power BI)
#
# Stage 9d (docs/STAGE9-FABRIC-PLAN.md). Dimensions describe; facts count and add up. Rebuilt whole on every run.
#
# | Table | One row per |
# |---|---|
# | `dim_date`, `dim_valuation_date` | day 2021–2027 / day up to today (the Loss run's "as of" list) |
# | `dim_customer`, `dim_policy`, `dim_product`, `dim_state`, `dim_adjuster` | customer, policy, product, state, employee |
# | `fact_term` | policy term: written premium, days in force, earned premium as of today (rounded per term, as the loss run) |
# | `fact_premium` | term × month: written premium (in the month the term starts), earned premium and policy-days, **up to today** |
# | `fact_claim` | claim: dates, days to decide and close, claimed, current status, totals as of today |
# | `fact_claim_status_change` | status change (status on any date) |
# | `fact_money` | money row: paid, recovered, still-to-pay and total-cost change, by effective date |
# | `fact_open_claims_monthly` | open claim × snapshot day (month ends, today, today's day in earlier years): status, age bucket, still to pay |
# | `fact_customer_monthly` | customer × snapshot day (as above), from the day they became a customer: policies in force, active, new, lost |
# | `etl_refresh` | one row: when gold was built ("Last refreshed") |
# | `dim_claim_band` | the Customers page's "claims per customer" bands: no claims, 1, 2, 3 or more |
# | `dim_claim` | claim: its number and the words shown in the Loss run's claim lists, all in one table so they stay fast |
# | `dim_lr_basis`, `dim_lr_years`, `dim_lr_status`, `dim_lr_size`, `dim_lr_show`, `dim_lr_year`, `dim_lr_month` | the Loss run's choices: policy or loss year, last 5 or 3 years, status, minimum size, cost or count; its years and month ends |
#
# Money rules as in the app's loss run (LossRunService): paid = payments; still to pay = reserves − payments;
# total cost = paid − recovered + still to pay. Open = not Closed and not Denied.

# CELL ********************

import calendar
import json
from datetime import datetime, timezone

from pyspark.sql import Window
from pyspark.sql import functions as F

spark.conf.set("spark.sql.session.timeZone", "UTC")
BUSINESS_TIME_ZONE = "America/New_York"
RUN_AT = datetime.now(timezone.utc)
FIRST_DAY, LAST_DAY = "2021-01-01", "2027-12-31"
CLOSED, DENIED = 7, 5
MONEY = "decimal(18,2)"


def tables_path(lakehouse):
    item = notebookutils.lakehouse.get(lakehouse)
    item_id = item["id"] if isinstance(item, dict) else item.id
    workspace_id = notebookutils.runtime.context["currentWorkspaceId"]
    return f"abfss://{workspace_id}@onelake.dfs.fabric.microsoft.com/{item_id}/Tables"


SILVER = tables_path("lh_silver")
GOLD = tables_path("lh_gold")


def silver(name):
    return spark.read.format("delta").load(f"{SILVER}/{name}")


# "Today" in New Jersey, as the app's BusinessClock.
TODAY = spark.range(1).select(
    F.to_date(F.from_utc_timestamp(F.lit(RUN_AT), BUSINESS_TIME_ZONE)).alias("d")).collect()[0]["d"]
today = F.lit(TODAY)

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Dimensions.

days = spark.sql(f"SELECT explode(sequence(DATE'{FIRST_DAY}', DATE'{LAST_DAY}', INTERVAL 1 DAY)) AS date")
month_day = F.month("date") * 100 + F.dayofmonth("date")
dim_date = days.select(
    "date",
    (F.year("date") * 10000 + month_day).alias("date_key"),
    F.year("date").alias("year"),
    F.quarter("date").alias("quarter"),
    F.concat(F.lit("Q"), F.quarter("date")).alias("quarter_label"),
    F.concat(F.year("date"), F.lit(" Q"), F.quarter("date")).alias("year_quarter"),
    F.month("date").alias("month"),
    F.date_format("date", "MMM").alias("month_name"),
    F.date_format("date", "yyyy-MM").alias("year_month"),
    F.trunc("date", "month").alias("month_start"),
    F.last_day("date").alias("month_end"),
    F.dayofyear("date").alias("day_of_year"),
    # The same days of every year as this year so far (1 Jan – today's day and month), for "same period last year".
    (month_day <= F.lit(TODAY.month * 100 + TODAY.day)).alias("is_to_date"),
    (F.col("date") <= today).alias("is_past"),
)
# Month ends (and today) let the loss run show how each policy year's cost developed, valued month by month.
dim_valuation_date = (days.where(F.col("date") <= today).select(F.col("date").alias("valuation_date"))
                      .withColumn("is_month_end", (F.col("valuation_date") == F.last_day("valuation_date"))
                                  | (F.col("valuation_date") == today)))

policy = silver("policy")
dim_policy = policy.select("policy_id", "policy_number", "product_code", "product", "family", "state", "status",
                           "cancelled_on", "end_reason", "customer_id", "business_name", "industry",
                           "home_city", "home_zip", "first_term_start", "generation_run_id")
# Names repeat (e.g. several "Fatima Russo"), so the label adds the customer number: one pick = one customer.
dim_customer = silver("customer").withColumn(
    "customer_label", F.concat_ws(" · #", F.col("name"), F.col("customer_id").cast("string")))
dim_product = (policy.select("product_code", "product", "family_code", "family").distinct()
               .withColumn("is_liability", F.col("family_code") == 2)
               .withColumn("ratio_label", F.when(F.col("is_liability"), "Loss & defence ratio").otherwise("Loss ratio")))
STATE_NAMES = {"NJ": "New Jersey", "NY": "New York", "PA": "Pennsylvania", "CT": "Connecticut"}
dim_state = (policy.select("state").distinct()
             .withColumn("state_name", F.create_map(*[x for k, v in STATE_NAMES.items() for x in (F.lit(k), F.lit(v))])[F.col("state")]))
dim_state = dim_state.withColumn("state_name", F.coalesce("state_name", "state"))
dim_adjuster = silver("adjuster")

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Premium: one row per term, then term × month.

terms = silver("policy_term").join(
    policy.select("policy_id", "customer_id", "product_code", "state", "cancelled_on"), "policy_id")
next_terms = terms.select("policy_id", (F.col("term_number") - 1).alias("term_number")).withColumn("has_renewal", F.lit(True))

term_days = F.datediff("expiration_date", "effective_date") + 1
# A cancelled policy covers nothing from its cancellation date (the loss run's rule).
last_covered = F.when(F.col("cancelled_on").isNotNull(),
                      F.least("expiration_date", F.date_sub("cancelled_on", 1))).otherwise(F.col("expiration_date"))
fact_term = (terms.join(next_terms, ["policy_id", "term_number"], "left")
             .withColumn("term_days", term_days)
             .withColumn("last_covered_on", last_covered)
             .withColumn("cancelled_in_term", F.col("cancelled_on").between(F.col("effective_date"), F.col("expiration_date")))
             .withColumn("cancelled_in_term", F.coalesce("cancelled_in_term", F.lit(False)))
             .withColumn("has_renewal", F.coalesce("has_renewal", F.lit(False)))
             .withColumn("covered_days", F.greatest(F.lit(0), F.datediff("last_covered_on", "effective_date") + 1))
             # Earned as of today, rounded per term as LossRunService.EarnedPremium (days counted inclusive).
             .withColumn("covered_days_to_date",
                         F.greatest(F.lit(0), F.datediff(F.least("last_covered_on", today), "effective_date") + 1))
             .withColumn("earned_premium_to_date",
                         F.round(F.col("written_premium") * F.col("covered_days_to_date") / F.col("term_days"), 2)
                          .cast("decimal(18,2)"))
             # The unused part of a term cut short by a cancellation (no refunds are recorded; the usual day-by-day rule).
             .withColumn("refund_on_cancellation",
                         F.when(F.col("cancelled_in_term"),
                                F.round(F.col("written_premium") * (F.col("term_days") - F.col("covered_days"))
                                        / F.col("term_days"), 2)).otherwise(F.lit(0)).cast("decimal(18,2)"))
             # A term that came up for renewal: it ran to its end (not cut short) and that end has passed.
             .withColumn("came_up_for_renewal", (~F.col("cancelled_in_term")) & (F.col("expiration_date") < today))
             # The loss run's "policy year": the year the term started.
             .withColumn("term_year", F.year("effective_date"))
             .select("term_id", "policy_id", "customer_id", "product_code", "state", "term_number", "term_type", "term_year",
                     "effective_date", "expiration_date", "last_covered_on", "term_days", "covered_days",
                     "written_premium", "earned_premium_to_date", "refund_on_cancellation", "cancelled_on",
                     "cancelled_in_term", "came_up_for_renewal", "has_renewal", "retroactive_date"))
fact_term = fact_term.cache()

# Term × month, up to today: months from the term's start to the last day it covered (or today).
month_rows = (fact_term.where(F.col("effective_date") <= today)
              .withColumn("_last", F.least("last_covered_on", today))
              .withColumn("month_start", F.explode(F.sequence(F.trunc("effective_date", "month"),
                                                              F.trunc(F.greatest("_last", "effective_date"), "month"),
                                                              F.expr("INTERVAL 1 MONTH")))))
in_month_from = F.greatest("effective_date", "month_start")
in_month_to = F.least("_last", F.last_day("month_start"))
fact_premium = (month_rows
                .withColumn("month_end", F.last_day("month_start"))
                .withColumn("policy_days", F.greatest(F.lit(0), F.datediff(in_month_to, in_month_from) + 1))
                .withColumn("written_premium_in_month",
                            F.when(F.trunc("effective_date", "month") == F.col("month_start"), F.col("written_premium"))
                             .otherwise(F.lit(0)).cast("decimal(18,2)"))
                .withColumn("refund_in_month",
                            F.when(F.col("cancelled_in_term") & (F.trunc("cancelled_on", "month") == F.col("month_start")),
                                   F.col("refund_on_cancellation")).otherwise(F.lit(0)).cast("decimal(18,2)"))
                .withColumn("earned_premium",
                            (F.col("written_premium") * F.col("policy_days") / F.col("term_days")).cast("decimal(18,4)"))
                .withColumn("in_force_at_month_end",
                            (F.col("month_end") >= F.col("effective_date")) & (F.col("month_end") <= F.col("last_covered_on")))
                .select("term_id", "policy_id", "customer_id", "product_code", "state", "month_start", "month_end",
                        "written_premium_in_month", "refund_in_month", "earned_premium", "policy_days",
                        (F.col("policy_days") / F.lit(365.0)).alias("policy_years"), "in_force_at_month_end"))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Claims, status changes and money.

claim = silver("claim")
changes = silver("claim_status_change")
money = silver("money_movement")
term_dates = fact_term.select("term_id", "term_year", F.col("effective_date").alias("term_start"),
                              F.col("expiration_date").alias("term_end"))
claim_keys = claim.select("claim_id", "policy_id", "term_id", "customer_id", "product_code", "state", "adjuster_id",
                          "date_of_loss", "reported_on")

# The Loss run's three "paid" columns, as on a loss run report: medical, expense, and everything else.
money = money.withColumn("pot_group", F.when(F.col("pot") == "Medical", "Medical")
                         .when(F.col("pot").startswith("ALAE"), "Expense").otherwise("Indemnity/property"))
NO_END = datetime(2099, 12, 31).date()

# The term's and loss's years and dates ride on each money row, so the Loss run's totals are plain filters.
fact_money = (money.join(claim_keys, "claim_id").join(term_dates, "term_id", "left")
              .withColumn("loss_year", F.year("date_of_loss"))
              .select("money_id", "claim_id", "policy_id", "term_id", "customer_id", "product_code", "state", "adjuster_id",
                      "date_of_loss", "reported_on", "effective_date", "kind", "pot", "pot_group", "amount",
                      "paid", "recovered", "still_to_pay_change", "total_cost_change", "is_reconstructed",
                      "term_year", "term_start", "term_end", "loss_year"))

# status_until: the day the next change happened, so "status on a date" is a plain filter on the Loss run.
# Changes earlier the same day end the day they start, so the last change of a day wins, as in the app.
next_change = F.lead("changed_on").over(Window.partitionBy("claim_id").orderBy("changed_at", "change_id"))
fact_claim_status_change = (changes.join(claim_keys, "claim_id")
                            .withColumn("status_until", F.coalesce(next_change, F.lit(NO_END)))
                            .select("change_id", "claim_id", "policy_id", "term_id", "customer_id", "product_code", "state",
                                    "adjuster_id", "reported_on", "from_status", "status_code", "status", "changed_at",
                                    "changed_on", "status_until", "is_reconstructed"))

totals_today = (money.where(F.col("effective_date") <= today).groupBy("claim_id")
                .agg(F.sum("paid").alias("paid"), F.sum("recovered").alias("recovered"),
                     F.sum("still_to_pay_change").alias("still_to_pay")))
first_decision = (changes.where(F.col("status_code").isin(4, DENIED))
                  .withColumn("_n", F.row_number().over(Window.partitionBy("claim_id").orderBy("changed_at", "change_id")))
                  .where("_n = 1").select("claim_id", F.col("status").alias("first_decision")))
fact_claim = (claim.join(totals_today, "claim_id", "left").join(first_decision, "claim_id", "left")
              .join(term_dates, "term_id", "left")
              .withColumn("loss_year", F.year("date_of_loss"))
              .fillna(0, ["paid", "recovered", "still_to_pay"])
              .withColumn("total_cost", F.col("paid") - F.col("recovered") + F.col("still_to_pay"))
              # Sums widen decimals (to 28–30 digits); Direct Lake loads money only as decimal(18,2)-sized numbers.
              .withColumn("paid", F.col("paid").cast(MONEY))
              .withColumn("recovered", F.col("recovered").cast(MONEY))
              .withColumn("still_to_pay", F.col("still_to_pay").cast(MONEY))
              .withColumn("total_cost", F.col("total_cost").cast(MONEY))
              .withColumn("is_open", ~F.col("status_code").isin(CLOSED, DENIED))
              .withColumn("is_denied", F.col("status_code") == DENIED)
              .withColumn("closed_without_payment", (F.col("status_code") == CLOSED) & (F.col("paid") == 0))
              .withColumn("days_to_decide", F.datediff("decided_on", "reported_on"))
              .withColumn("days_to_close", F.datediff("closed_on", "reported_on"))
              .withColumn("report_delay_days", F.datediff("reported_on", "date_of_loss"))
              .withColumn("is_liability", F.col("family_code") == 2)
              .select("claim_id", "claim_number", "policy_id", "term_id", "customer_id", "product_code", "state",
                      "adjuster_id", "claimant_type", "claimant", "cause", "what_happened", "date_of_loss",
                      "reported_on", "decided_on", "closed_on", "days_to_decide", "days_to_close", "report_delay_days",
                      "status_code", "status", "first_decision", "is_open", "is_denied", "closed_without_payment",
                      "is_liability", "claimed", "estimated", "paid", "recovered", "still_to_pay", "total_cost",
                      "lawsuit_filed", "lawsuit_filed_on", "injury", "body_part", "lost_time", "term_year", "term_start",
                      "term_end", "loss_year", "generation_run_id"))
fact_claim = fact_claim.cache()

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Snapshots: every month end up to last month, today, and today's day in each earlier year (e.g. 30 Oct 2025),
# so "same period last year" stops on the same day.

month_ends = (days.select(F.last_day("date").alias("snapshot_date")).distinct()
              .where(F.col("snapshot_date") < today))
same_days = [TODAY.replace(year=y, day=min(TODAY.day, calendar.monthrange(y, TODAY.month)[1]))
             for y in range(int(FIRST_DAY[:4]), TODAY.year)]
snapshots = (month_ends.unionByName(spark.createDataFrame([(d,) for d in [*same_days, TODAY]], "snapshot_date date"))
             .distinct().cache())

# Each status held from its change's day until the next change's day (the last change of a day wins, as in the app).
held = (changes.withColumn("_next", F.lead("changed_on").over(Window.partitionBy("claim_id").orderBy("changed_at", "change_id")))
        .where(F.col("_next").isNull() | (F.col("_next") > F.col("changed_on")))
        .select("claim_id", F.col("status").alias("snapshot_status"), F.col("status_code").alias("snapshot_status_code"),
                F.col("changed_on").alias("_from"), F.col("_next").alias("_to")))

claim_days = claim.select("claim_id", "policy_id", "customer_id", "product_code", "state", "adjuster_id", "reported_on")
pairs = claim_days.join(snapshots, F.col("reported_on") <= F.col("snapshot_date"))
with_status = (pairs.join(held, (pairs.claim_id == held.claim_id) & (held._from <= pairs.snapshot_date)
                          & (held._to.isNull() | (held._to > pairs.snapshot_date)), "left")
               .drop(held.claim_id)
               .withColumn("snapshot_status", F.coalesce("snapshot_status", F.lit("New")))   # the loss run's default
               .withColumn("snapshot_status_code", F.coalesce("snapshot_status_code", F.lit(1)))
               .where(~F.col("snapshot_status_code").isin(CLOSED, DENIED)))
still_to_pay = (with_status.select("claim_id", "snapshot_date")
                .join(money.select("claim_id", "effective_date", "still_to_pay_change"), "claim_id")
                .where(F.col("effective_date") <= F.col("snapshot_date"))
                .groupBy("claim_id", "snapshot_date").agg(F.sum("still_to_pay_change").alias("still_to_pay")))
age = F.datediff("snapshot_date", "reported_on")
fact_open_claims_monthly = (with_status.join(still_to_pay, ["claim_id", "snapshot_date"], "left")
                            .fillna(0, ["still_to_pay"])
                            .withColumn("still_to_pay", F.col("still_to_pay").cast(MONEY))
                            .withColumn("age_days", age)
                            .withColumn("age_bucket", F.when(age <= 30, "0-30").when(age <= 60, "31-60")
                                        .when(age <= 90, "61-90").otherwise("Over 90"))
                            .withColumn("is_today", F.col("snapshot_date") == today)
                            .select("claim_id", "policy_id", "customer_id", "product_code", "state", "adjuster_id",
                                    "snapshot_date", "is_today", "snapshot_status", "age_days", "age_bucket",
                                    "still_to_pay"))

# Customers at each snapshot: policies in force, and whether they're new or lost.
in_force = (fact_term.select("customer_id", "policy_id", "effective_date", "last_covered_on")
            .join(snapshots, (F.col("effective_date") <= F.col("snapshot_date"))
                  & (F.col("last_covered_on") >= F.col("snapshot_date")))
            .groupBy("customer_id", "snapshot_date").agg(F.countDistinct("policy_id").alias("policies_in_force")))
grid = (dim_customer.select("customer_id", "customer_since")
        .join(snapshots, F.col("customer_since") <= F.col("snapshot_date")))
by_customer = Window.partitionBy("customer_id").orderBy("snapshot_date")
fact_customer_monthly = (grid.join(in_force, ["customer_id", "snapshot_date"], "left")
                         .fillna(0, ["policies_in_force"])
                         .withColumn("is_active", F.col("policies_in_force") > 0)
                         .withColumn("_was_active", F.lag("is_active").over(by_customer))
                         # New on their first snapshot day (a customer is counted once, whatever the snapshot days).
                         .withColumn("is_new", F.row_number().over(by_customer) == 1)
                         .withColumn("is_lost", F.coalesce("_was_active", F.lit(False)) & ~F.col("is_active"))
                         .withColumn("is_today", F.col("snapshot_date") == today)
                         .select("customer_id", "snapshot_date", "is_today", "policies_in_force", "is_active",
                                 "is_new", "is_lost"))

etl_refresh = spark.createDataFrame(
    [(RUN_AT, RUN_AT.astimezone().strftime("%Y-%m-%d %H:%M UTC"), TODAY)],
    "refreshed_at timestamp, refreshed_text string, data_as_of date")

# The bands of the Customers page's "claims per customer" chart (a Direct Lake model can't make its own tables).
dim_claim_band = spark.createDataFrame([(0, "No claims"), (1, "1 claim"), (2, "2 claims"), (3, "3 or more")],
                                       "claims_from int, band string")

# The words of the Loss run's claim lists, in one table: a list built from several tables would try every combination.
dim_claim = (fact_claim.join(dim_customer.select("customer_id", F.col("customer_label").alias("customer")), "customer_id", "left")
             .join(dim_policy.select("policy_id", "policy_number", "product"), "policy_id", "left")
             .join(dim_state.select("state", "state_name"), "state", "left")
             .join(dim_adjuster.select(F.col("adjuster_id"), F.col("name").alias("adjuster")), "adjuster_id", "left")
             .withColumn("in_suit", F.when(F.col("lawsuit_filed"), "Yes").otherwise("No"))
             .withColumn("policy_year", F.col("term_year"))
             .select("claim_id", "claim_number", "customer", "policy_number", "product", "state_name", "cause", "what_happened",
                     "claimant_type", "claimant", "injury", "body_part", "adjuster", "in_suit", "policy_year", "date_of_loss",
                     "reported_on"))

# The Loss run's choices (a Direct Lake model can't make its own tables). No "all" rows: nothing picked means all.
dim_lr_basis = spark.createDataFrame([("Policy year", 1), ("Loss year", 2)], "basis string, sort_order int")
dim_lr_years = spark.createDataFrame([("Last 5 years", 5), ("Last 3 years", 3)], "label string, years int")
dim_lr_status = spark.createDataFrame([("Open", 1), ("Closed", 2), ("In suit", 3)], "status string, sort_order int")
dim_lr_size = spark.createDataFrame([("$10,000+", 10000), ("$25,000+", 25000), ("$50,000+", 50000), ("$100,000+", 100000)],
                                    "label string, min_size int")
dim_lr_show = spark.createDataFrame([("Cost", 1), ("Claims", 2)], "show string, sort_order int")
dim_lr_year = spark.createDataFrame([(y,) for y in range(int(FIRST_DAY[:4]), TODAY.year + 1)], "year int")
dim_lr_month = days.select(F.last_day("date").alias("month_end")).distinct().where(F.col("month_end") <= F.last_day(today))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Write gold: every table replaced whole.
GOLD_TABLES = {
    "dim_date": dim_date, "dim_valuation_date": dim_valuation_date, "dim_customer": dim_customer,
    "dim_policy": dim_policy, "dim_product": dim_product, "dim_state": dim_state, "dim_adjuster": dim_adjuster,
    "fact_term": fact_term, "fact_premium": fact_premium, "fact_claim": fact_claim,
    "fact_claim_status_change": fact_claim_status_change, "fact_money": fact_money,
    "fact_open_claims_monthly": fact_open_claims_monthly, "fact_customer_monthly": fact_customer_monthly,
    "etl_refresh": etl_refresh, "dim_claim_band": dim_claim_band, "dim_claim": dim_claim,
    "dim_lr_basis": dim_lr_basis, "dim_lr_years": dim_lr_years, "dim_lr_status": dim_lr_status,
    "dim_lr_size": dim_lr_size, "dim_lr_show": dim_lr_show, "dim_lr_year": dim_lr_year, "dim_lr_month": dim_lr_month,
}
written = {}
for name, df in GOLD_TABLES.items():
    df.write.format("delta").mode("overwrite").option("overwriteSchema", "true").save(f"{GOLD}/{name}")
    written[name] = spark.read.format("delta").load(f"{GOLD}/{name}").count()

display(spark.createDataFrame(list(written.items()), "table string, rows long"))
notebookutils.notebook.exit(json.dumps(written))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

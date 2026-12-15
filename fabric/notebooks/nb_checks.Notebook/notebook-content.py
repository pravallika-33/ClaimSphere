# Fabric notebook source

# METADATA ********************

# META {
# META   "kernel_info": {
# META     "name": "synapse_pyspark"
# META   },
# META   "dependencies": {}
# META }

# MARKDOWN ********************

# # nb_checks: nothing lost between bronze, silver and gold
#
# Stage 9d (docs/STAGE9-FABRIC-PLAN.md). Runs after `nb_gold`. Each check compares the same number in two layers, e.g.
# "payments in bronze $28,463,100 = payments in `fact_money` $28,463,100". Results are added to `lh_gold.etl_checks`;
# if any check fails, the notebook fails (so a pipeline run shows red). Rows that wait for their parent (silver's
# `dq_issues`, decision 9.7) are counted in, so they never look like a loss.

# CELL ********************

import json
from datetime import datetime, timezone
from decimal import Decimal

from pyspark.sql import Window
from pyspark.sql import functions as F

spark.conf.set("spark.sql.session.timeZone", "UTC")
RUN_AT = datetime.now(timezone.utc)


def tables_path(lakehouse):
    item = notebookutils.lakehouse.get(lakehouse)
    item_id = item["id"] if isinstance(item, dict) else item.id
    workspace_id = notebookutils.runtime.context["currentWorkspaceId"]
    return f"abfss://{workspace_id}@onelake.dfs.fabric.microsoft.com/{item_id}/Tables"


BRONZE, SILVER, GOLD = tables_path("lh_bronze"), tables_path("lh_silver"), tables_path("lh_gold")


def table(root, name):
    return spark.read.format("delta").load(f"{root}/{name}")


def bronze(view, keys):
    # The latest version of each row, as nb_silver reads bronze.
    rows = table(BRONZE, view)
    order = [F.col("LastChangedAt").desc()] if "LastChangedAt" in rows.columns else []
    latest = Window.partitionBy(*keys).orderBy(*order, F.col("_loaded_at").desc())
    return rows.withColumn("_n", F.row_number().over(latest)).where("_n = 1").drop("_n")


def total(df, column, where=None):
    rows = df.where(where) if where is not None else df
    value = rows.agg(F.sum(column)).collect()[0][0]
    return Decimal(value or 0).quantize(Decimal("0.01"))


waiting = table(SILVER, "dq_issues").where(F.col("rule").startswith("waiting"))


def waiting_count(table_name):
    return waiting.where(F.col("table") == table_name).count()


checks = []


def check(name, expected, actual, tolerance=0):
    ok = abs(Decimal(str(expected)) - Decimal(str(actual))) <= Decimal(str(tolerance))
    checks.append((name, str(expected), str(actual), ok))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Rows.
b_customers = bronze("Customers", ["Id"])
b_policies = bronze("Policies", ["Id"])
b_terms = bronze("PolicyTerms", ["Id"])
b_claims = bronze("Claims", ["Id"])
b_changes = bronze("ClaimStatusHistory", ["Id"])
b_money = bronze("ClaimTransactions", ["Id"])

s_customers, s_policies, s_terms = table(SILVER, "customer"), table(SILVER, "policy"), table(SILVER, "policy_term")
s_claims, s_changes, s_money = table(SILVER, "claim"), table(SILVER, "claim_status_change"), table(SILVER, "money_movement")

# Customers: bronze = silver + merged records + records holding no policy.
merged = b_customers.where("MergedIntoCustomerId IS NOT NULL").count()
owners = s_policies.select(F.col("customer_id").alias("Id")).distinct()
without_policy = b_customers.where("MergedIntoCustomerId IS NULL").join(owners, "Id", "left_anti").count()
check(f"customers: bronze = silver + {merged} merged + {without_policy} without a policy",
      b_customers.count(), s_customers.count() + merged + without_policy)
check("customers: silver = dim_customer", s_customers.count(), table(GOLD, "dim_customer").count())

check("policies: bronze = silver + waiting", b_policies.count(), s_policies.count() + waiting_count("policy"))
check("policies: silver = dim_policy", s_policies.count(), table(GOLD, "dim_policy").count())
check("terms: silver = fact_term", s_terms.count(), table(GOLD, "fact_term").count())
check("claims: bronze = silver + waiting", b_claims.count(), s_claims.count() + waiting_count("claim"))
check("claims: silver = fact_claim", s_claims.count(), table(GOLD, "fact_claim").count())
check("status changes: silver = fact_claim_status_change", s_changes.count(), table(GOLD, "fact_claim_status_change").count())
check("money rows: bronze = silver + waiting", b_money.count(), s_money.count() + waiting_count("money_movement"))
check("money rows: silver = fact_money", s_money.count(), table(GOLD, "fact_money").count())

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Money and premium.
fact_money, fact_claim = table(GOLD, "fact_money"), table(GOLD, "fact_claim")
fact_term, fact_premium = table(GOLD, "fact_term"), table(GOLD, "fact_premium")
today = table(GOLD, "etl_refresh").collect()[0]["data_as_of"]

if waiting.count() == 0:   # with rows waiting, bronze holds money gold doesn't have yet
    check("payments: bronze = fact_money", total(b_money, "Amount", "TransactionType = 2"), total(fact_money, "paid"))
    check("recoveries: bronze = fact_money", total(b_money, "Amount", "TransactionType = 3"), total(fact_money, "recovered"))
    check("reserves: bronze = fact_money (still to pay + paid)",
          total(b_money, "Amount", "TransactionType IN (0, 1)"),
          total(fact_money, "still_to_pay_change") + total(fact_money, "paid"))

check("written premium: bronze = fact_term", total(b_terms, "WrittenPremium"), total(fact_term, "written_premium"))
check("written premium to date: fact_term = fact_premium",
      total(fact_term, "written_premium", F.col("effective_date") <= F.lit(today)),
      total(fact_premium, "written_premium_in_month"))
# Monthly earned premium isn't rounded; the per-term figure is (to the cent, as the loss run): at most half a cent per term.
terms = fact_term.count()
check("earned premium to date: fact_term (rounded per term) = fact_premium (by month)",
      total(fact_term, "earned_premium_to_date"), total(fact_premium, "earned_premium"), tolerance=Decimal("0.005") * terms)

check("still to pay today: fact_claim = fact_money",
      total(fact_claim, "still_to_pay"), total(fact_money, "still_to_pay_change", F.col("effective_date") <= F.lit(today)))
check("total cost today: fact_claim = fact_money",
      total(fact_claim, "total_cost"), total(fact_money, "total_cost_change", F.col("effective_date") <= F.lit(today)))
check("open claims today: fact_claim = fact_open_claims_monthly",
      fact_claim.where("is_open").count(), table(GOLD, "fact_open_claims_monthly").where("is_today").count())

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

results = spark.createDataFrame([(RUN_AT, *c) for c in checks],
                                "checked_at timestamp, check string, expected string, actual string, ok boolean")
results.write.format("delta").mode("append").save(f"{GOLD}/etl_checks")
display(results)

failed = [c[0] for c in checks if not c[3]]
summary = {"checks": len(checks), "failed": failed, "dq_issues": table(SILVER, "dq_issues").count(),
           "results": [{"check": c[0], "expected": c[1], "actual": c[2], "ok": c[3]} for c in checks]}
if failed:
    raise RuntimeError(f"nb_checks: {len(failed)} of {len(checks)} checks failed: {'; '.join(failed)}")
notebookutils.notebook.exit(json.dumps(summary))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

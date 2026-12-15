# Fabric notebook source

# METADATA ********************

# META {
# META   "kernel_info": {
# META     "name": "synapse_pyspark"
# META   },
# META   "dependencies": {}
# META }

# MARKDOWN ********************

# # nb_bronze_load: Azure SQL `fabric` views → `lh_bronze`
#
# Stage 9c (docs/STAGE9-FABRIC-PLAN.md). Signs in to ClaimSphere's Azure SQL through the Fabric connection
# "ClaimSphere Azure SQL" (the password never appears here) and copies the 20 `fabric` views into Delta tables in
# `lh_bronze`, one view at a time so the small Basic database isn't strained.
#
# | mode | What it does |
# |---|---|
# | `check` | Signs in and counts the rows of each view. Copies nothing |
# | `changes` | Every 2 hours: only rows changed between the last mark and Azure SQL's clock minus 5 minutes (saves still finishing are left for the next run), **appended** |
# | `full` | Nightly: every view whole, **replacing** the bronze table (picks up deleted rows and the reference lists) |
#
# Bookkeeping in `lh_bronze`: `etl_watermarks` (per view, how far it has copied) and `etl_load_runs` (per run and view:
# rows, marks, times, OK or failed). A view's mark only moves after its rows are safely written; if any view fails, the
# notebook fails at the end (so the pipeline stops before silver). Why a run failed: Files/etl_errors.

# PARAMETERS CELL ********************

mode = "check"   # check | changes | full
# The ID of the connection's binding to this notebook (Connections pane → Current Notebook → … → Copy ID), not the
# connection's own ID. It changes if the connection is disconnected and connected again.
connection_id = "96c41c74-c971-4986-8389-5e4c2d929f2b"   # "ClaimSphere Azure SQL" bound to nb_bronze_load

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

import json
import re
import time
import uuid
from datetime import datetime, timezone

from delta.tables import DeltaTable
from pyspark.sql import functions as F

assert mode in ("check", "changes", "full"), f"Unknown mode '{mode}': use check, changes or full"

SERVER = "<your-server>.database.windows.net"  # your Azure SQL server
DATABASE = "ClaimSphere-Fabrics"
LAKEHOUSE = "lh_bronze"
# A run reads changes up to Azure SQL's own clock minus this, so a save still finishing is left for the next run.
SETTLE_MINUTES = 5

# Each view and the column that tells which rows changed. None: copied whole by the nightly full run only.
VIEWS = [
    ("Customers", "LastChangedAt"),
    ("Policies", "LastChangedAt"),
    ("PolicyTerms", "LastChangedAt"),
    ("PolicyCoverages", "LastChangedAt"),
    ("InsuredBusinesses", "LastChangedAt"),
    ("InsuredProperties", "LastChangedAt"),
    ("Vehicles", "LastChangedAt"),
    ("PolicyVehicles", "LastChangedAt"),
    ("Claims", "LastChangedAt"),
    ("ClaimCoverages", "LastChangedAt"),
    ("ThirdPartyClaimants", "LastChangedAt"),
    ("LiabilityClaimDetails", "LastChangedAt"),
    ("WorkersCompClaimDetails", "LastChangedAt"),
    ("Employees", "LastChangedAt"),
    ("EmployeeSpecialties", "LastChangedAt"),
    # Only ever added to; their dates can be in the past (back-dated payments, generated history), the Id always grows.
    ("ClaimTransactions", "Id"),
    ("ClaimStatusHistory", "Id"),
    # A few hundred rows: whole, nightly.
    ("ReferenceCodes", None),
    ("CoverageDefinitions", None),
    ("Departments", None),
]

# Datetimes from Azure SQL are UTC; keep them as they are.
spark.conf.set("spark.sql.session.timeZone", "UTC")

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

# Where lh_bronze lives in OneLake, whichever workspace this runs in.
_lakehouse = notebookutils.lakehouse.get(LAKEHOUSE)
_lakehouse_id = _lakehouse["id"] if isinstance(_lakehouse, dict) else _lakehouse.id
_workspace_id = notebookutils.runtime.context["currentWorkspaceId"]
_root = f"abfss://{_workspace_id}@onelake.dfs.fabric.microsoft.com/{_lakehouse_id}"
TABLES = f"{_root}/Tables"
RUN_ID = str(uuid.uuid4())
RUN_STARTED = datetime.now(timezone.utc)


def record_error(step, error):
    # A failed run leaves its reason in lh_bronze Files/etl_errors, readable without opening the run.
    notebookutils.fs.put(f"{_root}/Files/etl_errors/{RUN_STARTED:%Y%m%dT%H%M%S}_{RUN_ID}.txt",
                         f"mode={mode}\nstep={step}\n{type(error).__name__}: {str(error)[:4000]}\n", True)


# Sign-in details from the Fabric connection; never printed.
def _connection_login(connection):
    credential = notebookutils.connections.getCredential(connection)
    data = json.loads(credential["credential"])["credentialData"]
    values = {item["name"].lower(): item["value"] for item in data}
    return values["username"], values["password"]

try:
    _user, _password = _connection_login(connection_id)
except Exception as error:
    record_error("sign-in", error)
    raise RuntimeError("Couldn't get the sign-in from the Fabric connection 'ClaimSphere Azure SQL'. Is it bound to this "
                       "notebook (Connections pane → Global permissions → Connect) and is connection_id right?") from error
JDBC_URL = (f"jdbc:sqlserver://{SERVER}:1433;databaseName={DATABASE};encrypt=true;trustServerCertificate=false;"
            "hostNameInCertificate=*.database.windows.net;loginTimeout=60;")


def read_sql(query):
    # Only the fabric views: the privacy rule (no emails, birth dates, addresses, …) lives in them.
    sources = re.findall(r"\bfrom\s+([\w.\[\]]+)", query, re.IGNORECASE)
    assert all(s.lower().startswith("fabric.") for s in sources), "nb_bronze_load reads only the fabric views"
    return (spark.read.format("jdbc")
            .option("url", JDBC_URL)
            .option("driver", "com.microsoft.sqlserver.jdbc.SQLServerDriver")
            .option("user", _user)
            .option("password", _password)
            .option("query", query)
            .option("fetchsize", 5000)
            .load())


def with_retries(work, attempts=3, wait_seconds=20):
    # Azure SQL Basic drops a connection now and then; try again before giving up.
    for attempt in range(1, attempts + 1):
        try:
            return work()
        except Exception:
            if attempt == attempts:
                raise
            time.sleep(wait_seconds * attempt)

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

WATERMARKS = f"{TABLES}/etl_watermarks"
LOAD_RUNS = f"{TABLES}/etl_load_runs"


def table_exists(path):
    return DeltaTable.isDeltaTable(spark, path)


def load_marks():
    if not table_exists(WATERMARKS):
        return {}
    return {r["view"]: r["mark"] for r in spark.read.format("delta").load(WATERMARKS).collect()}


def save_mark(view, column, mark):
    row = spark.createDataFrame([(view, column, mark, datetime.now(timezone.utc))],
                                "view string, column string, mark string, updated_at timestamp")
    if not table_exists(WATERMARKS):
        row.write.format("delta").save(WATERMARKS)
        return
    (DeltaTable.forPath(spark, WATERMARKS).alias("w")
        .merge(row.alias("n"), "w.view = n.view")
        .whenMatchedUpdateAll().whenNotMatchedInsertAll().execute())


def log_run(view, rows, mark_from, mark_to, started, status, error=None):
    row = spark.createDataFrame(
        [(RUN_ID, view, mode, rows, mark_from, mark_to, started, datetime.now(timezone.utc), status, error)],
        "run_id string, view string, mode string, rows long, mark_from string, mark_to string, "
        "started_at timestamp, finished_at timestamp, status string, error string")
    row.write.format("delta").mode("append").save(LOAD_RUNS)


def cutoff():
    # Azure SQL's own clock minus SETTLE_MINUTES, as text, so no other clock or time zone can shift it.
    query = f"SELECT CONVERT(varchar(27), DATEADD(minute, -{SETTLE_MINUTES}, SYSUTCDATETIME()), 121) AS cutoff"
    return with_retries(lambda: read_sql(query).collect()[0]["cutoff"])


def changed_rows_query(view, column, mark, until):
    if column == "Id":
        return f"SELECT * FROM fabric.[{view}] WHERE [Id] > {int(mark)}"
    return f"SELECT * FROM fabric.[{view}] WHERE [{column}] > '{mark}' AND [{column}] <= '{until}'"

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

results = []

if mode == "check":
    # Sign in and count; no rows are copied.
    for view, _ in VIEWS:
        try:
            count = with_retries(lambda: read_sql(f"SELECT COUNT_BIG(*) AS n FROM fabric.[{view}]").collect()[0]["n"])
            results.append({"view": view, "rows": int(count), "status": "OK"})
        except Exception as error:
            record_error(f"check {view}", error)
            results.append({"view": view, "rows": None, "status": "FAILED", "error": str(error)[:1000]})
else:
    marks = load_marks()
    # Changes up to here are read now; the next run starts from here. Taken before any view is read.
    until = cutoff()
    for view, column in VIEWS:
        if mode == "changes" and column is None:
            continue   # reference lists: nightly only
        started = datetime.now(timezone.utc)
        mark_from = marks.get(view)
        whole = mode == "full" or mark_from is None
        path = f"{TABLES}/{view}"
        try:
            query = f"SELECT * FROM fabric.[{view}]" if whole else changed_rows_query(view, column, mark_from, until)

            def copy():
                rows = (read_sql(query)
                        .withColumn("_loaded_at", F.lit(started))
                        .withColumn("_run_id", F.lit(RUN_ID)))
                writer = rows.write.format("delta")
                if whole:
                    writer.mode("overwrite").option("overwriteSchema", "true").save(path)
                else:
                    writer.mode("append").option("mergeSchema", "true").save(path)

            with_retries(copy)

            # Counted from what was written (one read of Azure per view).
            written = spark.read.format("delta").load(path).where(F.col("_run_id") == RUN_ID)
            stats = written.agg(F.count(F.lit(1)).alias("rows"),
                                F.max("Id").alias("max_id") if column == "Id" else F.lit(None).alias("max_id")).collect()[0]
            # The next run starts from: the highest Id copied (rows only ever added), or this run's cut-off.
            if column == "Id":
                mark_to = str(stats["max_id"]) if stats["max_id"] is not None else mark_from
            else:
                mark_to = until if column else None
            if column and mark_to is not None:
                save_mark(view, column, mark_to)
            log_run(view, int(stats["rows"]), mark_from, mark_to, started, "OK")
            results.append({"view": view, "rows": int(stats["rows"]), "status": "OK", "mark": mark_to,
                            "how": "whole" if whole else "changes"})
        except Exception as error:
            message = str(error)[:1000]
            record_error(f"{mode} {view}", error)
            log_run(view, None, mark_from, None, started, "FAILED", message)
            results.append({"view": view, "rows": None, "status": "FAILED", "error": message})

display(spark.createDataFrame([(r["view"], r.get("rows"), r["status"], r.get("how"), r.get("mark")) for r in results],
                              "view string, rows long, status string, how string, mark string"))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

# CELL ********************

failed = [r["view"] for r in results if r["status"] != "OK"]
summary = {"run_id": RUN_ID, "mode": mode, "started_at": RUN_STARTED.isoformat(), "views": len(results), "failed": failed,
           "rows": sum(r["rows"] or 0 for r in results), "per_view": {r["view"]: r["rows"] for r in results}}
if mode == "full" and not failed:
    # The same money totals as 04-source-totals.sql, to compare with Azure.
    money = spark.read.format("delta").load(f"{TABLES}/ClaimTransactions")
    summary["money"] = {str(r["TransactionType"]): str(r["amount"])
                        for r in money.groupBy("TransactionType").agg(F.sum("Amount").alias("amount")).collect()}
    summary["written_premium"] = str(spark.read.format("delta").load(f"{TABLES}/PolicyTerms")
                                     .agg(F.sum("WrittenPremium")).collect()[0][0])
# Each run's summary in lh_bronze Files/etl_runs, readable without opening the run.
notebookutils.fs.put(f"{_root}/Files/etl_runs/{RUN_STARTED:%Y%m%dT%H%M%S}_{mode}_{RUN_ID}.json",
                     json.dumps(summary, indent=1), True)
if failed:
    raise RuntimeError(f"nb_bronze_load ({mode}) failed for: {', '.join(failed)}. See lh_bronze.etl_load_runs.")
notebookutils.notebook.exit(json.dumps(summary))

# METADATA ********************

# META {
# META   "language": "python",
# META   "language_group": "synapse_pyspark"
# META }

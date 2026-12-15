"""Writes the "ClaimSphere Dashboards" Power BI report (PBIR files) for `fab import`.

Stage 9e (docs/STAGE9-FABRIC-PLAN.md). Run from the repo root:  python3 fabric/report/build_report.py
Output: fabric/report/ClaimSphere Dashboards.Report/ (replaced whole each run). Pages follow the mockups on the design
canvas "ClaimSphere Fabric Dashboards" (16:9, header, filter strip, 5 KPI cards, 2 × 2 panels); every number comes from
a measure in ClaimSphere Model. The theme (fabric/report/theme.json) gives every visual the white panel look.
"""
import json
import shutil
from pathlib import Path

MODEL_ID = "bd6216e3-c8b2-4285-94dd-05ca903fb96a"   # ClaimSphere Model in "ClaimSphere Analytics"
HERE = Path(__file__).parent
OUT = HERE / "ClaimSphere Dashboards.Report"
SCHEMA = "https://developer.microsoft.com/json-schemas/fabric/item/report/definition"
BLUE, ORANGE, NAVY, INK, GREY = "#2a78d6", "#eb6834", "#1d3557", "#1b2430", "#5b6675"


def write(path, data):
    file = OUT / path
    file.parent.mkdir(parents=True, exist_ok=True)
    file.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n")


# Expressions ----------------------------------------------------------------------------------------------------

def literal(value):
    """A literal in Power BI's expression syntax: strings quoted, numbers with D/L suffixes, booleans plain."""
    if isinstance(value, bool):
        text = "true" if value else "false"
    elif isinstance(value, str):
        text = "'" + value.replace("'", "''") + "'"
    elif isinstance(value, int):
        text = f"{value}L"
    else:
        text = f"{value}D"
    return {"expr": {"Literal": {"Value": text}}}


def column(table, name):
    return {"Column": {"Expression": {"SourceRef": {"Entity": table}}, "Property": name}}


def measure(table, name):
    return {"Measure": {"Expression": {"SourceRef": {"Entity": table}}, "Property": name}}


def query_ref(field):
    if isinstance(field, tuple):
        field = field[0]
    ref = field.get("Measure") or field.get("Column")
    return f"{ref['Expression']['SourceRef']['Entity']}.{ref['Property']}"


def projection(field):
    """A field in a visual; (field, "Title") shows it under another name, e.g. a table column header."""
    if isinstance(field, tuple):
        return {"field": field[0], "queryRef": query_ref(field), "displayName": field[1]}
    return {"field": field, "queryRef": query_ref(field)}


def solid(color):
    """A fixed colour, or a colour taken from a measure that returns "#rrggbb"."""
    return {"solid": {"color": {"expr": color} if isinstance(color, dict) else literal(color)}}


def where_in(table, name, values, negate=False):
    """A filter keeping (or, negated, dropping) the given values of one column."""
    condition = {"In": {"Expressions": [{"Column": {"Expression": {"SourceRef": {"Source": "t"}}, "Property": name}}],
                        "Values": [[literal(v)["expr"] if v is not None else {"Literal": {"Value": "null"}}] for v in values]}}
    if negate:
        condition = {"Not": {"Expression": condition}}
    return {"Version": 2, "From": [{"Name": "t", "Entity": table, "Type": 0}], "Where": [{"Condition": condition}]}


def filter_on(name, table, col, values, negate=False):
    return {"name": name, "field": column(table, col), "type": "Categorical", "filter": where_in(table, col, values, negate)}


def props(**values):
    return [{"properties": {k: (v if isinstance(v, dict) and ("expr" in v or "solid" in v) else literal(v)) for k, v in values.items()}}]


# Visuals ----------------------------------------------------------------------------------------------------------

class Page:
    def __init__(self, name, title, width=1600, height=900, tooltip=False, hidden=False):
        self.name, self.title, self.width, self.height = name, title, width, height
        self.tooltip, self.hidden = tooltip, hidden
        self.visuals, self.no_filter, self.filters = [], [], []
        self.drillthrough = []   # fields another page can drill through on: (parameter name, field)

    def add(self, name, visual_type, x, y, w, h, query=None, objects=None, container=None, filters=None, sort=None):
        visual = {"visualType": visual_type, "drillFilterOtherVisuals": True}
        if query:
            visual["query"] = {"queryState": {role: {"projections": [projection(f) for f in fields]} for role, fields in query.items()}}
            if sort:
                visual["query"]["sortDefinition"] = {"sort": [{"field": sort[0], "direction": sort[1]}]}
        if objects:
            visual["objects"] = objects
        if container:
            visual["visualContainerObjects"] = container
        data = {"$schema": f"{SCHEMA}/visualContainer/2.0.0/schema.json", "name": name,
                "position": {"x": x, "y": y, "z": len(self.visuals) * 100, "width": w, "height": h,
                             "tabOrder": len(self.visuals) * 100},
                "visual": visual}
        if filters:
            data["filterConfig"] = {"filters": filters}
        self.visuals.append(data)
        return data


def titled(text, show=True, subtitle=None):
    """A panel title; subtitle can be a measure, shown in grey under the title."""
    container = {"title": props(show=show, text=text)}
    if subtitle:
        container["subTitle"] = props(show=True, text={"expr": subtitle}, fontColor=solid(GREY), fontSize=9.0)
    return container


def bare():
    """No panel: transparent, no border, no title (for overlays and header pieces)."""
    return {"background": props(show=False), "border": props(show=False), "title": props(show=False),
            "padding": props(top=0.0, bottom=0.0, left=0.0, right=0.0)}


def text_box(page, name, x, y, w, h, text, size=11, bold=False, color=INK, panel=False, fill=None, align=None):
    style = {"fontSize": f"{size}pt", "color": color}
    if bold:
        style["fontWeight"] = "bold"
    container = bare()
    if fill:
        container["background"] = props(show=True, color=solid(fill), transparency=0.0)
    paragraph = {"textRuns": [{"value": text, "textStyle": style}]}
    if align:
        paragraph["horizontalTextAlignment"] = align
    page.add(name, "textbox", x, y, w, h, container=container if not panel else None,
             objects={"general": [{"properties": {"paragraphs": [paragraph]}}]})


def value_card(page, name, x, y, w, h, field, size=12, color=INK, title=None, panel=False, millions=False, exact=False):
    container = titled(title) if title else ({} if panel else bare())
    labels = {"color": solid(color), "fontSize": float(size)}
    if millions:
        labels.update(labelDisplayUnits=1000000.0, labelPrecision=2)
    if exact:
        labels.update(labelDisplayUnits=1.0)
    page.add(name, "card", x, y, w, h, query={"Values": [field]}, container=container,
             objects={"labels": props(**labels), "categoryLabels": props(show=False)})


def kpi(page, name, x, y, label, value, change, change_color, value_color=INK, millions=False):
    """A KPI card: the label and value, and under it the change against last year in blue, orange or grey.
    Colours are "#rrggbb" or a measure returning one."""
    value_card(page, f"{name}_value", x, y, 300, 120, value, size=26, color=value_color, title=label, panel=True, millions=millions)
    value_card(page, f"{name}_change", x + 8, y + 84, 284, 30, change, size=9.5, color=change_color)


def slicer(page, name, x, y, w, h, field, title, single=False, default=None, search=False, tiles=False, sort=None):
    """A dropdown; tiles shows the choices side by side instead, always with one picked."""
    selection = {"singleSelect": single, "selectAllCheckboxEnabled": not single}
    if tiles:
        selection["strictSingleSelect"] = True
    objects = {"data": props(mode="Basic" if tiles else "Dropdown"), "selection": props(**selection)}
    if search:
        objects["general"] = props(selfFilterEnabled=True)
    if default is not None:
        table, col = field["Column"]["Expression"]["SourceRef"]["Entity"], field["Column"]["Property"]
        objects["general"] = [{"properties": {"filter": {"filter": where_in(table, col, [default])}}}]
    if tiles:
        objects.setdefault("general", [{"properties": {}}])[0]["properties"]["orientation"] = literal(1.0)
        objects["items"] = props(textSize=8.5)
    objects["header"] = props(show=True, text=title, fontColor=solid(GREY), textSize=9.0) if title else props(show=False)
    # Each page keeps its own choice: synced slicers that each stored a default year left the page blank on another year.
    page.add(name, "slicer", x, y, w, h, query={"Values": [field]}, objects=objects, sort=sort,
             container={"title": props(show=False), "padding": props(top=2.0, bottom=2.0, left=8.0, right=8.0)})


def date_slicer(page, name, x, y, w, h, field, title):
    """Two date boxes with calendars: the second is the date that counts (measures read the latest day left)."""
    page.add(name, "slicer", x, y, w, h, query={"Values": [field]},
             objects={"data": props(mode="Between"), "slider": props(show=False),
                      "header": props(show=True, text=title, fontColor=solid(GREY), textSize=9.0)},
             container={"title": props(show=False), "padding": props(top=2.0, bottom=2.0, left=8.0, right=8.0)})


def target_line(value, label):
    return [{"properties": {"show": literal(True), "value": literal(value), "lineColor": solid("#3d4756"),
                            "style": literal("dashed"), "width": literal(2.0), "displayName": literal(label),
                            "dataLabelShow": literal(True), "dataLabelColor": solid("#3d4756"),
                            "dataLabelDecimalPoints": literal(0), "dataLabelHorizontalPosition": literal("right")},
             "selector": {"id": "1"}}]


def button(page, name, x, y, w, h, text, link, color="#1c5cab"):
    """A text button. Power BI keeps a button's on/off switches apart from its per-state look (here the default state)."""
    state = {"selector": {"id": "default"}}
    page.add(name, "actionButton", x, y, w, h,
             objects={"text": [{"properties": {"show": literal(True)}},
                               {"properties": {"text": literal(text), "fontColor": solid(color), "fontSize": literal(10.0),
                                               "bold": literal(True)}, **state}],
                      "icon": [{"properties": {"show": literal(False)}}],
                      "outline": [{"properties": {"show": literal(False)}}],
                      "fill": [{"properties": {"show": literal(True)}},
                               {"properties": {"fillColor": solid("#FFFFFF"), "transparency": literal(0.0)}, **state}]},
             container={"visualLink": props(show=True, **link), "title": props(show=False)})


def measure_filter(name, table, measure_name, kind, value):
    """A visual filter on a measure's value; kind: 1 greater than, 2 at least."""
    return {"name": name, "field": measure(table, measure_name), "type": "Advanced",
            "filter": {"Version": 2, "From": [{"Name": "t", "Entity": table, "Type": 0}],
                       "Where": [{"Condition": {"Comparison": {
                           "ComparisonKind": kind,
                           "Left": {"Measure": {"Expression": {"SourceRef": {"Source": "t"}}, "Property": measure_name}},
                           "Right": literal(value)["expr"]}}}]}}


def tooltip_page_link(page_name):
    return {"tooltips": props(show=True, type="ReportPage", section=page_name)}


# Theme ----------------------------------------------------------------------------------------------------------

THEME = {
    "name": "ClaimSphere",
    "dataColors": [BLUE, ORANGE, NAVY, "#8bb8ec", "#9aa4b2", GREY, "#c4501f", "#1c5cab"],
    "background": "#FFFFFF", "foreground": INK, "tableAccent": NAVY, "good": BLUE, "bad": ORANGE, "neutral": "#9aa4b2",
    "textClasses": {
        "label": {"fontFace": "Segoe UI", "color": "#3d4756", "fontSize": 10},
        "title": {"fontFace": "Segoe UI Semibold", "color": NAVY, "fontSize": 11},
        "header": {"fontFace": "Segoe UI Semibold", "color": NAVY, "fontSize": 12},
        "callout": {"fontFace": "Segoe UI Semibold", "color": INK, "fontSize": 26},
    },
    "visualStyles": {
        "*": {"*": {
            "background": [{"show": True, "color": {"solid": {"color": "#FFFFFF"}}, "transparency": 0}],
            "border": [{"show": True, "color": {"solid": {"color": "#E3E7EE"}}, "radius": 8}],
            "dropShadow": [{"show": False}],
            "padding": [{"top": 10, "bottom": 10, "left": 14, "right": 14}],
            "title": [{"show": True, "fontColor": {"solid": {"color": NAVY}}, "fontSize": 11, "bold": True,
                       "fontFamily": "Segoe UI Semibold"}],
            "visualHeader": [{"show": True}],
        }},
        "page": {"*": {"background": [{"color": {"solid": {"color": "#eef1f5"}}, "transparency": 0}],
                       "outspace": [{"color": {"solid": {"color": "#eef1f5"}}, "transparency": 0}]}},
    },
}


# Pages ----------------------------------------------------------------------------------------------------------

def header(page, title, subtitle_measure):
    text_box(page, "hdr_band", 20, 16, 1560, 64, " ", fill="#FFFFFF")
    text_box(page, "hdr_mark", 20, 16, 64, 64, "\nCS", size=14, bold=True, color="#FFFFFF", fill=NAVY, align="center")
    text_box(page, "hdr_title", 100, 20, 520, 34, title, size=17, bold=True, color=NAVY)
    value_card(page, "hdr_period", 100, 52, 620, 24, subtitle_measure, size=9, color=GREY)
    value_card(page, "hdr_refreshed", 1220, 30, 350, 30, measure("etl_refresh", "Last refreshed"), size=9, color=GREY)


def filter_strip(page, extra=None, y=92):
    """Year, quarter, family, product, state, and optionally one more slicer (name, field, title); then the colour key."""
    slicer(page, "f_year", 20, y, 150, 58, column("dim_date", "year"), "Year", single=True, default=2026)
    slicer(page, "f_quarter", 180, y, 170, 58, column("dim_date", "quarter_label"), "Quarter (all = full year)", single=True)
    slicer(page, "f_family", 360, y, 210, 58, column("dim_product", "family"), "Product family")
    slicer(page, "f_product", 580, y, 260, 58, column("dim_product", "product"), "Product")
    slicer(page, "f_state", 850, y, 190, 58, column("dim_state", "state_name"), "State")
    x = 1050
    if extra:
        slicer(page, extra[0], x, y, 200, 58, extra[1], extra[2])
        x += 210
    text_box(page, "legend", x + 10, y + 6, 1580 - x - 10, 46,
             "■ blue: on track   ■ orange: needs attention\ncompared with the same period last year", size=8.5, color=GREY)
    return ["f_year", "f_quarter"]


def kpi_row(page, kpis, y=206):
    """Five KPI cards: (key, label, table, measure name[, value colour measure][, in millions])."""
    for i, (key, label, table, name, *rest) in enumerate(kpis):
        value_color = measure("etl_refresh", rest[0]) if rest and rest[0] else INK
        kpi(page, f"kpi_{key}", 20 + i * 315, y, label, measure(table, name),
            measure("etl_refresh", f"{name} vs last year"), measure("etl_refresh", f"{name} vs last year color"),
            value_color=value_color, millions=len(rest) > 1 and rest[1])


FROM_2022 = filter_on("from_2022", "dim_date", "year", [2021, 2027], negate=True)


def not_blank_filters(page):
    page.filters += [filter_on("nb_family", "dim_product", "family", [None], negate=True),
                     filter_on("nb_state", "dim_state", "state_name", [None], negate=True)]


def business_performance():
    page = Page("business", "Business performance")
    not_blank_filters(page)
    header(page, "Business performance", measure("etl_refresh", "Period label"))
    period_slicers = filter_strip(page)
    value_card(page, "summary", 20, 158, 1560, 38, measure("etl_refresh", "Business summary"), size=10.5, color=NAVY, panel=True)
    kpi_row(page, [("written", "Written premium", "fact_term", "Written premium", None, True),
                   ("earned", "Earned premium", "fact_term", "Earned premium", None, True),
                   ("cost", "Total cost of claims", "fact_claim", "Total cost of claims", None, True),
                   ("ratio", "Loss ratio (target ≤ 65%)", "fact_claim", "Loss ratio", "Loss ratio color"),
                   ("inforce", "Policies in force (period end)", "fact_term", "Policies in force")])

    # Premium vs claim cost, every year (the year and quarter slicers don't filter it).
    cols = page.add("premium_vs_cost", "clusteredColumnChart", 20, 338, 774, 270,
                    query={"Category": [column("dim_date", "year")],
                           "Y": [measure("fact_term", "Earned premium"), measure("fact_claim", "Total cost of claims")]},
                    container=titled("Premium vs claim cost · every year from 2022"),
                    objects={"dataPoint": [{"properties": {"fill": solid(BLUE)}, "selector": {"metadata": "fact_term.Earned premium"}},
                                           {"properties": {"fill": solid(ORANGE)}, "selector": {"metadata": "fact_claim.Total cost of claims"}}],
                             "legend": props(show=True, position="Top"), "labels": props(show=False),
                             "categoryAxis": props(showAxisTitle=False), "valueAxis": props(showAxisTitle=False),
                             **tooltip_page_link("tip_period")},
                    filters=[FROM_2022])

    # Loss ratio by family → product → state, against the 65% target.
    page.add("ratio_breakdown", "clusteredBarChart", 806, 338, 774, 270,
             query={"Category": [column("dim_product", "family"), column("dim_product", "product"), column("dim_state", "state_name")],
                    "Y": [measure("fact_claim", "Loss ratio")]},
             sort=(measure("fact_claim", "Loss ratio"), "Descending"),
             container=titled("Loss ratio by family → product → state · click a bar's ↓ to drill"),
             objects={"dataPoint": [{"properties": {"fill": solid(measure("etl_refresh", "Loss ratio color"))},
                                     "selector": {"data": [{"dataViewWildcard": {"matchingOption": 1}}]}}],
                      "labels": props(show=True, labelPrecision=1),
                      "categoryAxis": props(showAxisTitle=False), "valueAxis": props(showAxisTitle=False),
                      "y1AxisReferenceLine": target_line(0.65, "Target 65%"),
                      **tooltip_page_link("tip_period")})
    button(page, "explore_drivers", 1390, 336, 180, 40, "Explore the drivers ›", {"type": "PageNavigation", "navigationSection": "drivers"})

    # Loss ratio trend by year (drill to quarters), against the target.
    trend = page.add("ratio_trend", "lineChart", 20, 620, 774, 264,
                     query={"Category": [column("dim_date", "year"), column("dim_date", "quarter_label")],
                            "Y": [measure("fact_claim", "Loss ratio")]},
                     container=titled("Loss ratio trend · every year from 2022 (drill down for quarters)"),
                     objects={"dataPoint": [{"properties": {"fill": solid(BLUE)}}],
                              "lineStyles": props(showMarker=True, strokeWidth=3),
                              "labels": props(show=True, labelPrecision=1),
                              "categoryAxis": props(showAxisTitle=False), "valueAxis": props(showAxisTitle=False),
                              "y1AxisReferenceLine": target_line(0.65, "Target 65%"),
                              **tooltip_page_link("tip_period")},
                     filters=[FROM_2022])

    # Results: this period, the same period last year and the change, for 8 measures.
    results = [measure("fact_term", "Written premium"), measure("fact_term", "Earned premium"),
               measure("fact_claim", "Total cost of claims"), measure("fact_claim", "Loss ratio"),
               measure("fact_term", "Policies in force"), measure("fact_claim", "Claims reported"),
               measure("fact_claim", "Frequency"), measure("fact_claim", "Severity")]
    page.add("results", "pivotTable", 806, 620, 774, 264,
             query={"Columns": [column("Comparison", "Comparison")], "Values": results},
             container=titled("Results · this period vs the same period last year"),
             objects={"values": props(valuesOnRow=True, fontSize=10.0), "columnHeaders": props(fontSize=10.0, bold=True),
                      "rowHeaders": props(fontSize=10.0), "subTotals": props(rowSubtotals=False, columnSubtotals=False),
                      "general": props(layout="Tabular")},
             filters=[filter_on("cmp_items", "Comparison", "Comparison", ["This period", "Same period last year", "Change"])])

    for target in ("premium_vs_cost", "ratio_trend"):
        for source in period_slicers:
            page.no_filter.append((source, target))
    return page


def claims_operations():
    page = Page("claims", "Claims operations")
    not_blank_filters(page)
    page.filters.append(filter_on("nb_adjuster", "dim_adjuster", "name", [None], negate=True))
    header(page, "Claims operations", measure("etl_refresh", "Period label"))
    filter_strip(page, extra=("f_adjuster", column("dim_adjuster", "name"), "Adjuster"))
    value_card(page, "summary", 20, 158, 1560, 38, measure("etl_refresh", "Claims summary"), size=10.5, color=NAVY, panel=True)
    kpi_row(page, [("reported", "Claims reported", "fact_claim", "Claims reported"),
                   ("closed", "Claims closed (incl. denied)", "fact_claim", "Claims closed"),
                   ("open", "Open claims (period end)", "fact_open_claims_monthly", "Open claims"),
                   ("days", "Average days to decide (target 10 / 60)", "fact_claim", "Average days to decide", "Days to decide color"),
                   ("owed", "Still to pay on open claims", "fact_open_claims_monthly", "Still to pay on open claims", None, True)])

    # Reported vs closed, month by month: if reported stays above closed, work piles up.
    page.add("reported_vs_closed", "lineChart", 20, 338, 774, 270,
             query={"Category": [column("dim_date", "month_name")],
                    "Y": [measure("fact_claim", "Claims reported"), measure("fact_claim", "Claims closed")]},
             container=titled("Reported vs closed · month by month (reported above closed = work piling up)"),
             objects={"dataPoint": [{"properties": {"fill": solid(ORANGE)}, "selector": {"metadata": "fact_claim.Claims reported"}},
                                    {"properties": {"fill": solid(BLUE)}, "selector": {"metadata": "fact_claim.Claims closed"}}],
                      "lineStyles": props(showMarker=True, strokeWidth=3), "legend": props(show=True, position="Top"),
                      "labels": props(show=True), "categoryAxis": props(showAxisTitle=False), "valueAxis": props(showAxisTitle=False)})

    # Open claims on the period's last day, by status, with the money still to pay.
    page.add("open_by_status", "clusteredBarChart", 806, 338, 774, 270,
             query={"Category": [column("fact_open_claims_monthly", "snapshot_status")],
                    "Y": [measure("fact_open_claims_monthly", "Open claims")],
                    "Tooltips": [measure("fact_open_claims_monthly", "Still to pay on open claims")]},
             sort=(measure("fact_open_claims_monthly", "Open claims"), "Descending"),
             container=titled("Open claims by status · at the period end (hover for still to pay)"),
             objects={"dataPoint": [{"properties": {"fill": solid(BLUE)}}], "labels": props(show=True),
                      "categoryAxis": props(showAxisTitle=False), "valueAxis": props(showAxisTitle=False)})

    # Open claims by age; over 90 days in orange (target: under 10% of open claims).
    page.add("open_by_age", "clusteredColumnChart", 20, 620, 774, 264,
             query={"Category": [column("fact_open_claims_monthly", "age_bucket")],
                    "Y": [measure("fact_open_claims_monthly", "Open claims")]},
             sort=(column("fact_open_claims_monthly", "age_bucket"), "Ascending"),
             container=titled("Open claims by age · days since reported · target: under 10% over 90 days"),
             objects={"dataPoint": [{"properties": {"fill": solid(measure("etl_refresh", "Age bucket color"))},
                                     "selector": {"data": [{"dataViewWildcard": {"matchingOption": 1}}]}}],
                      "labels": props(show=True), "categoryAxis": props(showAxisTitle=False), "valueAxis": props(showAxisTitle=False)})

    # Adjuster workload; days to decide orange when slower than the target of the claims' family.
    days = measure("fact_claim", "Average days to decide")
    page.add("workload", "tableEx", 806, 620, 774, 264,
             query={"Values": [(column("dim_adjuster", "name"), "Adjuster"), measure("fact_open_claims_monthly", "Open claims"),
                               measure("fact_claim", "Claims closed"), days, measure("fact_claim", "% denied"),
                               measure("fact_open_claims_monthly", "Still to pay on open claims")]},
             sort=(measure("fact_open_claims_monthly", "Open claims"), "Descending"),
             container=titled("Adjuster workload · click a name to filter the page"),
             objects={"values": [{"properties": {"fontSize": literal(10.0)}},
                                 {"properties": {"fontColor": solid(measure("etl_refresh", "Days to decide color"))},
                                  "selector": {"data": [{"dataViewWildcard": {"matchingOption": 1}}], "metadata": query_ref(days)}}],
                      "columnHeaders": props(fontSize=10.0, bold=True), "total": props(totals=False)},
             filters=[filter_on("people_only", "dim_adjuster", "is_system", [True], negate=True)])
    return page


def customers():
    page = Page("customers", "Customers")
    not_blank_filters(page)
    header(page, "Customers", measure("etl_refresh", "Period label"))
    filter_strip(page, extra=("f_kind", column("dim_customer", "kind"), "People / Businesses"))
    value_card(page, "summary", 20, 158, 1560, 38, measure("etl_refresh", "Customers summary"), size=10.5, color=NAVY, panel=True)
    kpi_row(page, [("active", "Active customers (period end)", "fact_term", "Active customers"),
                   ("new", "New customers", "fact_term", "New customers"),
                   ("retention", "Retention (target ≥ 85%)", "fact_term", "Retention", "Retention color"),
                   ("cancelled", "Cancellations (policies)", "fact_term", "Cancellations"),
                   ("claimed", "Customers who claimed", "fact_term", "Customers who claimed %")])

    # New vs lost customers, month by month.
    page.add("new_vs_lost", "clusteredColumnChart", 20, 338, 774, 270,
             query={"Category": [column("dim_date", "month_name")],
                    "Y": [measure("fact_term", "New customers"), measure("fact_term", "Lost customers")]},
             container=titled("New vs lost customers · month by month (lost = no policy in force any more)"),
             objects={"dataPoint": [{"properties": {"fill": solid(BLUE)}, "selector": {"metadata": "fact_term.New customers"}},
                                    {"properties": {"fill": solid(ORANGE)}, "selector": {"metadata": "fact_term.Lost customers"}}],
                      "legend": props(show=True, position="Top"), "labels": props(show=True),
                      "categoryAxis": props(showAxisTitle=False), "valueAxis": props(showAxisTitle=False)})

    # Active customers by state, people and businesses (a customer counts where their policies are).
    kind = column("dim_customer", "kind")
    page.add("by_state", "barChart", 806, 338, 774, 270,
             query={"Category": [column("dim_state", "state_name")], "Series": [kind],
                    "Y": [measure("fact_term", "Active customers")]},
             sort=(measure("fact_term", "Active customers"), "Descending"),
             container=titled("Active customers by state · people and businesses, at the period end"),
             objects={"dataPoint": [{"properties": {"fill": solid(color)},
                                     "selector": {"data": [{"scopeId": {"Comparison": {"ComparisonKind": 0, "Left": kind,
                                                                                       "Right": {"Literal": {"Value": f"'{value}'"}}}}}]}}
                                    for value, color in (("Person", "#8bb8ec"), ("Business", NAVY))],
                      "legend": props(show=True, position="Top", showTitle=False), "labels": props(show=True),
                      "categoryAxis": props(showAxisTitle=False), "valueAxis": props(showAxisTitle=False)})

    # Claims per active customer in the 5 years before the period end; "3 or more" in orange.
    page.add("claims_per_customer", "clusteredColumnChart", 20, 620, 774, 264,
             query={"Category": [column("dim_claim_band", "band")], "Y": [measure("dim_claim_band", "Customers by claims")]},
             sort=(column("dim_claim_band", "band"), "Ascending"),
             container=titled("Claims per customer · active customers by claims in the 5 years to the period end"),
             objects={"dataPoint": [{"properties": {"fill": solid(measure("dim_claim_band", "Claim band color"))},
                                     "selector": {"data": [{"dataViewWildcard": {"matchingOption": 1}}]}}],
                      "labels": props(show=True, labelDisplayUnits=1.0), "categoryAxis": props(showAxisTitle=False),
                      "valueAxis": props(showAxisTitle=False, labelDisplayUnits=1.0)})

    # Customers with 3 or more claims in 5 years (names: underwriting only if the report is shared).
    ratio = measure("etl_refresh", "Loss ratio, last 5 years")
    claims5 = measure("etl_refresh", "Claims, last 5 years")
    page.add("most_claims", "tableEx", 806, 620, 774, 264,
             query={"Values": [(column("dim_customer", "customer_label"), "Customer"), (kind, "Kind"), (column("dim_customer", "state"), "State"),
                               (measure("fact_term", "Policies in force"), "Policies"), (claims5, "Claims, 5 yrs"),
                               (measure("etl_refresh", "Total cost, last 5 years"), "Total cost"),
                               (measure("etl_refresh", "Earned premium, last 5 years"), "Earned premium"), (ratio, "Loss ratio")]},
             sort=(claims5, "Descending"),
             container=titled("Customers with 3 or more claims in 5 years"),
             objects={"values": [{"properties": {"fontSize": literal(10.0)}},
                                 {"properties": {"fontColor": solid(measure("etl_refresh", "Loss ratio, last 5 years color"))},
                                  "selector": {"data": [{"dataViewWildcard": {"matchingOption": 1}}], "metadata": query_ref(ratio)}}],
                      "columnHeaders": props(fontSize=10.0, bold=True), "total": props(totals=False)},
             filters=[{"name": "three_plus", "field": claims5, "type": "Advanced",
                       "filter": {"Version": 2, "From": [{"Name": "t", "Entity": "etl_refresh", "Type": 0}],
                                  "Where": [{"Condition": {"Comparison": {
                                      "ComparisonKind": 2,
                                      "Left": {"Measure": {"Expression": {"SourceRef": {"Source": "t"}}, "Property": "Claims, last 5 years"}},
                                      "Right": {"Literal": {"Value": "3L"}}}}}]}}])
    return page


def loss_kpis(page, cards, y):
    """Five cards like the other pages': (key, label, value measure, line under it, value colour)."""
    for i, (key, label, value, line, color) in enumerate(cards):
        x = 20 + i * 315
        value_card(page, f"kpi_{key}", x, y, 300, 120, value, size=26, color=color, title=label, panel=True, exact=True)
        if line:
            value_card(page, f"kpi_{key}_line", x + 8, y + 84, 284, 30, line, size=9.5, color=GREY)


def loss_columns(m):
    """The money columns of a claim list."""
    return [(m("Paid indemnity/property (as of)"), "Indemnity/property"), (m("Paid medical (as of)"), "Medical"),
            (m("Paid expense (as of)"), "Expense"), (m("Recovered (as of)"), "Recovered"), (m("Still to pay (as of)"), "Still to pay"),
            (m("Total cost (as of)"), "Total incurred")]


def column_widths(*pairs):
    """Fixed widths (so headings wrap and every column fits): (field or (field, title), width)."""
    return [{"properties": {"value": literal(float(w))}, "selector": {"metadata": query_ref(f)}} for f, w in pairs]


def year_colors():
    """One blue per year, older lighter: a year keeps its colour whatever is filtered."""
    ramp = {2021: "#a9c7ec", 2022: "#7dabe3", 2023: "#4f8fdc", 2024: "#2a78d6", 2025: "#1c5cab", 2026: "#1d3557"}
    return [{"properties": {"fill": solid(color)},
             "selector": {"data": [{"scopeId": {"Comparison": {"ComparisonKind": 0, "Left": column("dim_lr_year", "year"),
                                                               "Right": {"Literal": {"Value": f"{year}L"}}}}}]}}
            for year, color in ramp.items()]


def in_loss_run():
    return measure_filter("in_loss_run", "fact_money", "Claims (as of)", 1, 0)


def loss_run():
    """The company's loss run, valued as of any date (design canvas: 4 · Loss run)."""
    page = Page("lossrun", "Loss run")
    # Reached from another page for one customer or policy, as well as from the tabs.
    page.drillthrough = [("customer", column("dim_customer", "customer_label")), ("policy", column("dim_policy", "policy_number"))]
    not_blank_filters(page)
    header(page, "Loss run", measure("dim_valuation_date", "Loss run label"))
    # In the header, not on a panel: a panel comes to the front when clicked and would cover the button.
    button(page, "see_claims", 760, 28, 150, 40, "See claims ›", {"type": "Drillthrough", "drillthroughSection": "lossdetail"})
    button(page, "open_claim", 920, 28, 150, 40, "Open claim ›", {"type": "Drillthrough", "drillthroughSection": "claimdetail"})
    button(page, "back", 1090, 28, 110, 40, "‹ Back", {"type": "Back"})
    date_slicer(page, "f_asof", 20, 92, 270, 58, column("dim_valuation_date", "valuation_date"), "From (optional) · Valued as of")
    slicer(page, "f_basis", 300, 92, 210, 58, column("dim_lr_basis", "basis"), None, single=True, default="Policy year", tiles=True)
    slicer(page, "f_years", 520, 92, 220, 58, column("dim_lr_years", "label"), None, single=True, default="Last 5 years", tiles=True,
           sort=(column("dim_lr_years", "label"), "Descending"))
    slicer(page, "f_family", 750, 92, 150, 58, column("dim_product", "family"), "Product family")
    slicer(page, "f_product", 910, 92, 200, 58, column("dim_product", "product"), "Product")
    slicer(page, "f_state", 1120, 92, 130, 58, column("dim_state", "state_name"), "State")
    slicer(page, "f_status", 1260, 92, 155, 58, column("dim_lr_status", "status"), "Status", single=True)
    slicer(page, "f_size", 1425, 92, 155, 58, column("dim_lr_size", "label"), "Claim size", single=True)

    m = lambda name: measure("fact_money", name)
    ratio_color = measure("dim_valuation_date", "Loss ratio (as of) color")
    loss_kpis(page, [("claims", "Claims", m("Claims (as of)"), m("Claims line"), INK),
                     ("incurred", "Total incurred", m("Total cost (as of)"), m("Incurred line"), INK),
                     ("paid", "Paid", m("Paid (as of)"), m("Paid line"), INK),
                     ("owed", "Still to pay", m("Still to pay (as of)"), m("Still to pay line"), INK),
                     ("ratio", "Loss ratio", m("Loss ratio (as of)"), m("Loss ratio line"), ratio_color)], 160)
    for i in range(5):
        value_card(page, f"kpi_years_{i}", 20 + i * 315 + 196, 164, 96, 26, measure("dim_valuation_date", "Loss run years shown"), size=9, color=NAVY)

    money = loss_columns(m)
    font_color = lambda field, color: {"properties": {"fontColor": solid(color)},
                                       "selector": {"data": [{"dataViewWildcard": {"matchingOption": 1}}], "metadata": query_ref(field)}}
    ratio, margin = m("Loss ratio (as of)"), m("Margin after claims (as of)")
    summary = [((column("dim_lr_year", "year"), "Year"), 40), ((m("Claims (as of)"), "Claims"), 48), ((m("Open claims (as of)"), "Open"), 46),
               ((money[0][0], "Paid: indemnity/ property"), 86), ((money[1][0], "Paid: medical"), 84), ((money[2][0], "Paid: expense"), 84),
               ((m("Paid (as of)"), "Paid: total"), 86), (money[3], 72), (money[4], 76), (money[5], 86),
               ((m("Earned premium (as of)"), "Earned premium"), 86), ((margin, "Margin after claims"), 86), ((ratio, "Loss ratio"), 52)]
    page.add("summary", "tableEx", 20, 292, 980, 316, query={"Values": [f for f, _ in summary]},
             sort=(column("dim_lr_year", "year"), "Descending"),
             container=titled("Summary by year · click a year, then See claims at the top", subtitle=measure("dim_valuation_date", "Loss run window")),
             objects={"values": [{"properties": {"fontSize": literal(9.5)}}, font_color(ratio, ratio_color),
                                 font_color(margin, measure("dim_valuation_date", "Margin after claims (as of) color"))],
                      "columnHeaders": props(fontSize=9.0, bold=True, wordWrap=True, autoSizeColumnWidth=False),
                      "columnWidth": column_widths(*summary), "total": props(fontSize=9.5)})

    slicer(page, "f_show", 1012, 292, 568, 44, column("dim_lr_show", "show"), None, single=True, default="Cost", tiles=True)
    page.add("by_cause", "clusteredBarChart", 1012, 340, 568, 268,
             query={"Category": [column("fact_claim", "cause")], "Y": [(m("Cause value"), "Total incurred or claims")],
                    "Tooltips": [m("Claims (as of)"), (m("Total cost (as of)"), "Total incurred")]},
             sort=(m("Cause value"), "Descending"), container=titled("By cause · click a cause to filter this page"),
             objects={"dataPoint": [{"properties": {"fill": solid(BLUE)}}], "labels": props(show=True),
                      "categoryAxis": props(showAxisTitle=False), "valueAxis": props(show=False, showAxisTitle=False)})

    c = lambda name, title: (column("dim_claim", name), title)
    claims = [(c("claim_number", "Claim"), 58), (c("customer", "Customer"), 150), (c("product", "Product"), 146), (c("cause", "Cause"), 136),
              (c("date_of_loss", "Date of loss"), 64), ((m("Status on the date"), "Status"), 142), ((m("Paid (as of)"), "Paid"), 76),
              (money[4], 76), (money[5], 80)]
    page.add("claims", "tableEx", 20, 620, 980, 264, query={"Values": [f for f, _ in claims]},
             sort=(m("Total cost (as of)"), "Descending"), filters=[in_loss_run()],
             container=titled("Largest claims · every matching claim, biggest first", subtitle=measure("dim_valuation_date", "Loss run window")),
             objects={"values": props(fontSize=9.5, wordWrap=False), "total": props(totals=False),
                      "columnHeaders": props(fontSize=9.0, bold=True, wordWrap=True, autoSizeColumnWidth=False), "columnWidth": column_widths(*claims)})

    page.add("development", "lineChart", 1012, 620, 568, 264,
             query={"Category": [column("dim_lr_month", "month_end")], "Series": [(column("dim_lr_year", "year"), "Year")],
                    "Y": [(m("Development"), "Total incurred")]},
             container=titled("How each year developed · total incurred at each month end"),
             objects={"lineStyles": props(strokeWidth=2), "legend": props(show=True, position="Top", showTitle=False),
                      "categoryAxis": props(showAxisTitle=False), "valueAxis": props(showAxisTitle=False), "dataPoint": year_colors()})
    return page


def loss_detail():
    """The claims behind a year on the Loss run, with its filters."""
    page = Page("lossdetail", "Loss detail", hidden=True)
    page.drillthrough = [("year", column("dim_lr_year", "year"))]
    header(page, "Loss detail", measure("dim_valuation_date", "Loss run label"))
    button(page, "back", 1090, 28, 110, 40, "‹ Loss run", {"type": "Back"})
    value_card(page, "scope", 20, 92, 1560, 38, measure("dim_valuation_date", "Loss detail scope"), size=10.5, color=NAVY, panel=True)
    m = lambda name: measure("fact_money", name)
    loss_kpis(page, [("claims", "Claims", m("Claims (as of)"), m("Claims line"), INK),
                     ("incurred", "Total incurred", m("Total cost (as of)"), m("Incurred line"), INK),
                     ("report", "Days to report (average)", m("Days to report (as of)"), None, INK),
                     ("close", "Days to close (average)", m("Days to close (as of)"), None, INK),
                     ("suit", "In suit", m("Claims in suit (as of)"), m("Suit line"), INK)], 142)
    money = loss_columns(m)
    page.add("claims", "tableEx", 20, 274, 1560, 610,
             query={"Values": [(column("dim_claim", "claim_number"), "Claim"), (column("dim_claim", "customer"), "Customer"),
                               (column("dim_claim", "policy_number"), "Policy"), (column("dim_claim", "product"), "Product"),
                               (column("dim_claim", "state_name"), "State"), (column("dim_claim", "cause"), "Cause"),
                               (column("dim_claim", "date_of_loss"), "Date of loss"), (column("dim_claim", "reported_on"), "Reported"),
                               (m("Status on the date"), "Status")] + money + [(m("Last activity (as of)"), "Last activity")]},
             sort=(m("Total cost (as of)"), "Descending"), filters=[in_loss_run()],
             container=titled("Claims · click a heading to sort · ⋯ exports to Excel · right-click a claim to open it"),
             objects={"values": props(fontSize=9.5), "columnHeaders": props(fontSize=9.0, bold=True, wordWrap=True)})
    return page


def claim_detail():
    """One claim as it stood on the valuation date."""
    page = Page("claimdetail", "Claim detail", hidden=True)
    page.drillthrough = [("claim", column("dim_claim", "claim_number"))]
    m = lambda name: measure("fact_money", name)
    header(page, "Claim detail", m("Claim label"))
    button(page, "back", 1090, 28, 110, 40, "‹ Back", {"type": "Back"})
    for i, (key, label, value) in enumerate([("incurred", "Total incurred", m("Total cost (as of)")), ("paid", "Paid", m("Paid (as of)")),
                                             ("recovered", "Recovered", m("Recovered (as of)")), ("owed", "Still to pay", m("Still to pay (as of)")),
                                             ("status", "Status that day", m("Status on the date"))]):
        value_card(page, f"kpi_{key}", 20 + i * 315, 92, 300, 110, value, size=16 if key == "status" else 24, title=label, panel=True, exact=True)
    c = lambda name: column("dim_claim", name)
    page.add("facts", "multiRowCard", 20, 214, 500, 670,
             query={"Values": [(c("customer"), "Customer"), (c("policy_number"), "Policy"), (c("product"), "Product"), (c("policy_year"), "Policy year"),
                               (c("state_name"), "State"), (c("adjuster"), "Adjuster"), (c("cause"), "Cause"), (c("what_happened"), "What happened"),
                               (c("claimant_type"), "Claimant"), (c("injury"), "Injury"), (c("body_part"), "Body part"), (c("in_suit"), "In suit"),
                               (c("date_of_loss"), "Date of loss"), (c("reported_on"), "Reported")]},
             container=titled("About the claim"))
    page.add("by_type", "tableEx", 532, 214, 500, 329,
             query={"Values": [(column("fact_money", "pot"), "Type"), (m("Paid (as of)"), "Paid"), (m("Still to pay (as of)"), "Still to pay")]},
             filters=[measure_filter("has_money", "fact_money", "Money entry (as of)", 1, 0)],
             container=titled("Money by type"), objects={"values": props(fontSize=10.0), "columnHeaders": props(fontSize=9.5, bold=True)})
    page.add("history", "tableEx", 532, 555, 500, 329,
             query={"Values": [(column("fact_claim_status_change", "changed_on"), "Date"), (column("fact_claim_status_change", "status"), "Status")]},
             sort=(column("fact_claim_status_change", "changed_on"), "Ascending"),
             filters=[measure_filter("in_date", "fact_money", "Status change (as of)", 1, 0)],
             container=titled("Status history"), objects={"values": props(fontSize=10.0), "columnHeaders": props(fontSize=9.5, bold=True)})
    page.add("entries", "tableEx", 1044, 214, 536, 670,
             query={"Values": [(column("fact_money", "effective_date"), "Date"), (column("fact_money", "kind"), "Entry"), (column("fact_money", "pot"), "Type"),
                               (m("Money entry (as of)"), "Amount")]},
             sort=(column("fact_money", "effective_date"), "Ascending"),
             container=titled("Every money entry · up to the valuation date"),
             objects={"values": props(fontSize=10.0), "columnHeaders": props(fontSize=9.5, bold=True), "total": props(totals=False)})
    return page


def drivers():
    page = Page("drivers", "Loss ratio drivers")
    not_blank_filters(page)
    header(page, "Loss ratio drivers", measure("etl_refresh", "Period label"))
    filter_strip(page)
    button(page, "back", 1430, 100, 150, 40, "‹ Back", {"type": "Back"})
    page.add("tree", "decompositionTreeVisual", 20, 162, 1560, 722,
             query={"Analyze": [measure("fact_claim", "Loss ratio")],
                    "ExplainBy": [column("dim_product", "family"), column("dim_product", "product"),
                                  column("dim_state", "state_name"), column("dim_customer", "kind"),
                                  column("dim_customer", "age_band"), column("dim_date", "quarter_label")]},
             container=titled("Why is the loss ratio what it is? Click + on a bar to split it by family, product, state, "
                              "people/businesses, age band or quarter; the lightbulb picks the biggest driver"))
    return page


def tooltip_period():
    page = Page("tip_period", "Tooltip · loss ratio", width=320, height=240, tooltip=True, hidden=True)
    rows = [("tip_earned", "Earned premium", measure("fact_term", "Earned premium")),
            ("tip_cost", "Total cost of claims", measure("fact_claim", "Total cost of claims")),
            ("tip_ratio", "Loss ratio", measure("fact_claim", "Loss ratio")),
            ("tip_claims", "Claims (by date of loss)", measure("fact_claim", "Claims"))]
    for i, (name, label, field) in enumerate(rows):
        value_card(page, name, 8 + (i % 2) * 156, 8 + (i // 2) * 76, 148, 70, field, size=14, title=label, panel=True)
    value_card(page, "tip_change", 8, 164, 304, 66, measure("etl_refresh", "Loss ratio vs last year"), size=10,
               color=measure("etl_refresh", "Loss ratio vs last year color"), title="Loss ratio vs last year", panel=True)
    return page


def build(pages):
    if OUT.exists():
        shutil.rmtree(OUT)
    (HERE / "theme.json").write_text(json.dumps(THEME, indent=2) + "\n")
    write(".platform", {
        "$schema": "https://developer.microsoft.com/json-schemas/fabric/gitIntegration/platformProperties/2.0.0/schema.json",
        "metadata": {"type": "Report", "displayName": "ClaimSphere Dashboards",
                     "description": "Stage 9e: Business performance, Claims operations, Customers, Loss run"},
        "config": {"version": "2.0", "logicalId": "00000000-0000-0000-0000-000000000000"}})
    write("definition.pbir", {
        "$schema": "https://developer.microsoft.com/json-schemas/fabric/item/report/definitionProperties/2.0.0/schema.json",
        "version": "4.0", "datasetReference": {"byConnection": {"connectionString": f"semanticmodelid={MODEL_ID}"}}})
    write("StaticResources/RegisteredResources/ClaimSphereTheme.json", THEME)
    imported = {"visual": "2.5.0", "report": "3.1.0", "page": "2.3.0"}
    write("definition/version.json", {"$schema": f"{SCHEMA}/versionMetadata/1.0.0/schema.json", "version": "2.0.0"})
    write("definition/report.json", {
        "$schema": f"{SCHEMA}/report/3.1.0/schema.json",
        "themeCollection": {"baseTheme": {"name": "CY25SU12", "type": "SharedResources", "reportVersionAtImport": imported},
                            "customTheme": {"name": "ClaimSphereTheme.json", "type": "RegisteredResources",
                                            "reportVersionAtImport": imported}},
        "resourcePackages": [
            {"name": "SharedResources", "type": "SharedResources",
             "items": [{"name": "CY25SU12", "path": "BaseThemes/CY25SU12.json", "type": "BaseTheme"}]},
            {"name": "RegisteredResources", "type": "RegisteredResources",
             "items": [{"name": "ClaimSphereTheme.json", "path": "ClaimSphereTheme.json", "type": "CustomTheme"}]}],
        "settings": {"useStylableVisualContainerHeader": True, "defaultFilterActionIsDataFilter": True,
                     "defaultDrillFilterOtherVisuals": True, "allowChangeFilterTypes": True, "useEnhancedTooltips": True}})
    write("definition/pages/pages.json", {"$schema": f"{SCHEMA}/pagesMetadata/1.0.0/schema.json",
                                          "pageOrder": [p.name for p in pages], "activePageName": pages[0].name})
    for page in pages:
        data = {"$schema": f"{SCHEMA}/page/2.0.0/schema.json", "name": page.name, "displayName": page.title,
                "displayOption": "ActualSize" if page.tooltip else "FitToPage", "height": page.height, "width": page.width}
        if page.tooltip:
            data["type"] = "Tooltip"
            data["pageBinding"] = {"name": f"{page.name}_binding", "type": "Tooltip"}
        if page.drillthrough:
            data["type"] = "Drillthrough"
            data["pageBinding"] = {"name": f"{page.name}_binding", "type": "Drillthrough",
                                   "parameters": [{"name": name, "boundFilter": f"dt_{name}", "fieldExpr": field}
                                                  for name, field in page.drillthrough]}
            page.filters += [{"name": f"dt_{name}", "field": field, "type": "Categorical", "howCreated": "Drillthrough"}
                             for name, field in page.drillthrough]
        if page.hidden:
            data["visibility"] = "HiddenInViewMode"
        if page.filters:
            data["filterConfig"] = {"filters": page.filters}
        if page.no_filter:
            data["visualInteractions"] = [{"source": s, "target": t, "type": "NoFilter"} for s, t in page.no_filter]
        write(f"definition/pages/{page.name}/page.json", data)
        for visual in page.visuals:
            write(f"definition/pages/{page.name}/visuals/{visual['name']}/visual.json", visual)
    print(f"{OUT.name}: {len(pages)} page(s), {sum(len(p.visuals) for p in pages)} visuals")


if __name__ == "__main__":
    build([business_performance(), claims_operations(), customers(), loss_run(), loss_detail(), claim_detail(), drivers(), tooltip_period()])

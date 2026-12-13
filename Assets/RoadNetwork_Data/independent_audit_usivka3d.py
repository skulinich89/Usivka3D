#!/usr/bin/env python3
"""
Independent read-only audit script for Usivka3D coordinate network.
Does NOT modify input files, does NOT touch Unity/Assets, and writes report
to a path outside Unity/Assets by default.
"""

from __future__ import annotations

import argparse
import json
import math
from collections import Counter
from dataclasses import dataclass
from pathlib import Path
from typing import Any

import openpyxl
import pandas as pd
from pyproj import Transformer

ANCHOR_ID = "anchor_usivka_center_church"
ANCHOR_LON = 31.687820
ANCHOR_LAT = 50.521978
ANCHOR_E_SPEC = 406983.5430242991
ANCHOR_N_SPEC = 5597491.427126644
K_FACTOR = 0.40

EXPECTED_FEATURES = 37
EXPECTED_POINTS = 30
EXPECTED_LINES = 7
EXPECTED_LINE_VERTICES = 25
EXPECTED_DATA_ROWS = 55

EXPECTED_SETTLEMENTS = [
    "Усівка",
    "Нова Басань",
    "Старий Биків",
    "Новий Биків",
    "Красне",
    "Софіївка",
    "Черевки",
    "Згурівка",
]

EXPECTED_DAMS = {
    "dam_1_usivka_zhurivka": ("T-1024", "road_dam1_corridor_line"),
    "dam_2_cherevky_zhurivka": ("O-101004", "road_dam2_corridor_line"),
    "dam_3_staryi_bykiv_novyi_bykiv": ("H07", "road_dam3_corridor_line"),
}

DEG_TOL = 1e-9
UTM_TOL = 1e-6
LOCAL_TOL = 1e-6

KNOWN_ID_VARIANTS = {
    "0101004": "O-101004",
    "O101004": "O-101004",
    "T2541": "T-25-41",
}


@dataclass
class Finding:
    level: str
    code: str
    message: str


class AuditCollector:
    def __init__(self) -> None:
        self.findings: list[Finding] = []

    def add(self, level: str, code: str, message: str) -> None:
        self.findings.append(Finding(level=level, code=code, message=message))

    def pass_if(self, condition: bool, code: str, pass_msg: str, fail_msg: str) -> None:
        if condition:
            self.add("PASS", code, pass_msg)
        else:
            self.add("FAIL", code, fail_msg)

    def warn(self, code: str, message: str) -> None:
        self.add("WARN", code, message)

    @property
    def counts(self) -> dict[str, int]:
        c = Counter(f.level for f in self.findings)
        return {
            "PASS": c.get("PASS", 0),
            "WARN": c.get("WARN", 0),
            "FAIL": c.get("FAIL", 0),
        }

    @property
    def final_status(self) -> str:
        c = self.counts
        if c["FAIL"] > 0:
            return "FAIL"
        if c["WARN"] > 0:
            return "PASS WITH WARNINGS"
        return "PASS"


def parse_num(val: Any) -> float | None:
    if val is None or isinstance(val, bool):
        return None
    if isinstance(val, (int, float)):
        f = float(val)
        return f if math.isfinite(f) else None
    s = str(val).strip().replace(",", ".")
    if not s or s.startswith("="):
        return None
    try:
        f = float(s)
        return f if math.isfinite(f) else None
    except ValueError:
        return None


def is_valid_wgs84(lon: float | None, lat: float | None) -> bool:
    if lon is None or lat is None:
        return False
    return (-180.0 <= lon <= 180.0) and (-90.0 <= lat <= 90.0)


def extract_feature_id(feat: dict[str, Any]) -> str | None:
    props = feat.get("properties")
    props = props if isinstance(props, dict) else {}
    for cand in [
        feat.get("id"),
        props.get("id"),
        props.get("feature_id"),
        props.get("Feature ID"),
        props.get("ID"),
    ]:
        if cand is not None and str(cand).strip():
            return str(cand).strip()
    return None


def load_xlsx_data_rows(xlsx_path: Path, audit: AuditCollector) -> tuple[list[dict[str, Any]], int, str]:
    wb_f = openpyxl.load_workbook(xlsx_path, data_only=False)
    wb_v = openpyxl.load_workbook(xlsx_path, data_only=True)
    try:
        target_sheet = None
        for name in wb_f.sheetnames:
            ws = wb_f[name]
            first_row = [str(c.value).strip() if c.value is not None else "" for c in ws[1]]
            if "Feature ID" in first_row and "WGS84 longitude" in first_row:
                target_sheet = name
                break
        if target_sheet is None:
            raise ValueError("No worksheet with 'Feature ID' and 'WGS84 longitude' found.")

        ws_f = wb_f[target_sheet]
        ws_v = wb_v[target_sheet]
        headers = [str(c.value).strip() if c.value is not None else f"Col_{i+1}" for i, c in enumerate(ws_f[1])]

        data_rows: list[dict[str, Any]] = []
        summary_rows_count = 0

        for r_idx in range(2, ws_f.max_row + 1):
            vals_f = [ws_f.cell(r_idx, c_idx).value for c_idx in range(1, ws_f.max_column + 1)]
            vals_v = [ws_v.cell(r_idx, c_idx).value for c_idx in range(1, ws_v.max_column + 1)]
            if all(v is None for v in vals_f):
                continue

            row_f = {headers[i]: vals_f[i] for i in range(len(headers))}
            row_v = {headers[i]: vals_v[i] for i in range(len(headers))}
            gtype = str(row_v.get("Тип геометрії") or "").strip()

            if gtype in ("Point", "LineString"):
                idx_raw = row_v.get("Індекс вершини")
                idx_num = parse_num(idx_raw)
                v_idx = int(idx_num) if (idx_num is not None and idx_num.is_integer()) else None
                data_rows.append(
                    {
                        "_excel_row": r_idx,
                        "Feature ID": str(row_v.get("Feature ID") or "").strip(),
                        "Тип геометрії": gtype,
                        "Індекс вершини": v_idx,
                        "values": row_v,
                        "formulas": row_f,
                    }
                )
            else:
                summary_rows_count += 1

        if summary_rows_count > 0:
            audit.warn(
                "XLSX_SUMMARY_ROWS",
                f"Аркуш '{target_sheet}' містить {summary_rows_count} непусті підсумкові/службові рядки поза основними вершинами (відокремлено при аналізі даних).",
            )
        return data_rows, summary_rows_count, target_sheet
    finally:
        wb_f.close()
        wb_v.close()


def run_audit(geojson_path: Path, csv_path: Path, xlsx_path: Path) -> AuditCollector:
    audit = AuditCollector()

    for label, p in [("GeoJSON", geojson_path), ("CSV", csv_path), ("XLSX", xlsx_path)]:
        exists = p.is_file() and p.stat().st_size > 0
        audit.pass_if(
            exists,
            f"FILE_{label.upper()}",
            f"{label} існує та не порожній: {p}",
            f"{label} відсутній або порожній: {p}",
        )
        if not exists:
            return audit

    try:
        gj = json.loads(geojson_path.read_text(encoding="utf-8-sig"))
    except Exception as exc:
        audit.add("FAIL", "GEOJSON_PARSE", f"Помилка парсингу GeoJSON: {exc}")
        return audit

    is_fc = isinstance(gj, dict) and gj.get("type") == "FeatureCollection"
    audit.pass_if(
        is_fc,
        "GEOJSON_FC",
        "Кореневий об'єкт GeoJSON має тип FeatureCollection.",
        "GeoJSON не є FeatureCollection.",
    )
    if not is_fc:
        return audit

    features = gj.get("features")
    if not isinstance(features, list):
        audit.add("FAIL", "GEOJSON_FEATURES_LIST", "Поле 'features' не є списком.")
        return audit

    audit.pass_if(
        len(features) == EXPECTED_FEATURES,
        "GEOJSON_FEATURE_COUNT",
        f"Кількість GeoJSON Features коректна: {len(features)}.",
        f"Кількість GeoJSON Features={len(features)}, очікується {EXPECTED_FEATURES}.",
    )

    geom_types = Counter(
        (f.get("geometry") or {}).get("type") if isinstance(f.get("geometry"), dict) else None
        for f in features
    )
    audit.pass_if(
        geom_types.get("Point", 0) == EXPECTED_POINTS,
        "GEOJSON_POINT_COUNT",
        f"Кількість Point={geom_types.get('Point', 0)}.",
        f"Кількість Point={geom_types.get('Point', 0)}, очікується {EXPECTED_POINTS}.",
    )
    audit.pass_if(
        geom_types.get("LineString", 0) == EXPECTED_LINES,
        "GEOJSON_LINE_COUNT",
        f"Кількість LineString={geom_types.get('LineString', 0)}.",
        f"Кількість LineString={geom_types.get('LineString', 0)}, очікується {EXPECTED_LINES}.",
    )
    extra_types = {k: v for k, v in geom_types.items() if k not in {"Point", "LineString"}}
    audit.pass_if(
        len(extra_types) == 0,
        "GEOJSON_NO_EXTRA_GEOM",
        "Сторонні типи геометрій відсутні.",
        f"Виявлено сторонні типи геометрій: {extra_types}.",
    )

    point_coords: dict[str, tuple[float, float]] = {}
    line_coords: dict[str, list[tuple[float, float]]] = {}
    all_fids: list[str] = []
    missing_id_count = 0
    invalid_coord_features: list[str] = []

    for idx_f, feat in enumerate(features):
        fid = extract_feature_id(feat)
        if not fid:
            missing_id_count += 1
            audit.add("FAIL", "GEOJSON_MISSING_ID", f"Feature #{idx_f} не має валідного ID.")
            continue
        all_fids.append(fid)
        geom = feat.get("geometry") or {}
        gtype = geom.get("type")
        coords = geom.get("coordinates")

        if gtype == "Point":
            if not (isinstance(coords, list) and len(coords) >= 2):
                invalid_coord_features.append(fid)
                continue
            lon = parse_num(coords[0])
            lat = parse_num(coords[1])
            if not is_valid_wgs84(lon, lat):
                invalid_coord_features.append(fid)
                continue
            point_coords[fid] = (lon, lat)

        elif gtype == "LineString":
            if not (isinstance(coords, list) and len(coords) >= 2):
                invalid_coord_features.append(fid)
                continue
            verts: list[tuple[float, float]] = []
            bad_v = False
            for c_pair in coords:
                if not (isinstance(c_pair, list) and len(c_pair) >= 2):
                    bad_v = True
                    break
                lon = parse_num(c_pair[0])
                lat = parse_num(c_pair[1])
                if not is_valid_wgs84(lon, lat):
                    bad_v = True
                    break
                verts.append((lon, lat))
            if bad_v:
                invalid_coord_features.append(fid)
            else:
                line_coords[fid] = verts

    fid_counts = Counter(all_fids)
    dups = {k: v for k, v in fid_counts.items() if v > 1}
    audit.pass_if(
        len(dups) == 0 and missing_id_count == 0,
        "GEOJSON_UNIQUE_IDS",
        f"Усі {len(all_fids)} ID унікальні та непорожні.",
        f"Проблеми з ID у GeoJSON: дублікати={dups}, порожніх={missing_id_count}.",
    )
    audit.pass_if(
        len(invalid_coord_features) == 0,
        "GEOJSON_VALID_COORDS",
        "Усі координати WGS84 у GeoJSON скінченні та в допустимих межах.",
        f"Некоректні координати у GeoJSON: {invalid_coord_features}.",
    )

    total_line_verts = sum(len(v) for v in line_coords.values())
    audit.pass_if(
        total_line_verts == EXPECTED_LINE_VERTICES,
        "GEOJSON_LINE_VERTEX_COUNT",
        f"Сумарна кількість вершин усіх LineString={total_line_verts}.",
        f"Сумарна кількість вершин LineString={total_line_verts}, очікується {EXPECTED_LINE_VERTICES}.",
    )

    transformer = Transformer.from_crs("EPSG:4326", "EPSG:32636", always_xy=True)
    e0_calc, n0_calc = transformer.transform(ANCHOR_LON, ANCHOR_LAT)

    if ANCHOR_ID in point_coords:
        a_lon, a_lat = point_coords[ANCHOR_ID]
        anchor_pos_ok = abs(a_lon - ANCHOR_LON) <= DEG_TOL and abs(a_lat - ANCHOR_LAT) <= DEG_TOL
        audit.pass_if(
            anchor_pos_ok,
            "ANCHOR_WGS84",
            f"Опорна точка {ANCHOR_ID} відповідає [{ANCHOR_LON}, {ANCHOR_LAT}].",
            f"Координати {ANCHOR_ID}=[{a_lon}, {a_lat}] відрізняються від [{ANCHOR_LON}, {ANCHOR_LAT}].",
        )
    else:
        audit.add("FAIL", "ANCHOR_MISSING", f"Опорна точка '{ANCHOR_ID}' відсутня в GeoJSON.")

    e0_ok = abs(e0_calc - ANCHOR_E_SPEC) <= UTM_TOL
    n0_ok = abs(n0_calc - ANCHOR_N_SPEC) <= UTM_TOL
    audit.pass_if(
        e0_ok and n0_ok,
        "ANCHOR_UTM_SPEC",
        f"Незалежний UTM опорної точки узгоджений зі специфікацією: E0={e0_calc:.10f}, N0={n0_calc:.10f}.",
        f"Розбіжність UTM опорної точки: calc=({e0_calc:.10f}, {n0_calc:.10f}) vs spec=({ANCHOR_E_SPEC:.10f}, {ANCHOR_N_SPEC:.10f}).",
    )

    gj_str = json.dumps(gj, ensure_ascii=False)
    for sett in EXPECTED_SETTLEMENTS:
        if sett not in gj_str:
            audit.warn("SETTLEMENT_NOT_IN_GEOJSON", f"Населений пункт '{sett}' не знайдено у тексті GeoJSON.")

    for dam_id, (_, corr_id) in EXPECTED_DAMS.items():
        if dam_id not in point_coords:
            audit.add("FAIL", f"DAM_MISSING_{dam_id}", f"Відсутня точка переправи '{dam_id}'.")
        if corr_id not in line_coords:
            audit.add("FAIL", f"CORRIDOR_MISSING_{corr_id}", f"Відсутній коридор переправи '{corr_id}'.")

    df_csv = pd.read_csv(csv_path, encoding="utf-8-sig")
    xlsx_rows, _, xlsx_sheet = load_xlsx_data_rows(xlsx_path, audit)

    audit.pass_if(
        len(df_csv) == EXPECTED_DATA_ROWS,
        "CSV_ROW_COUNT",
        f"CSV містить рівно {len(df_csv)} рядків даних.",
        f"CSV містить {len(df_csv)} рядків, очікується {EXPECTED_DATA_ROWS}.",
    )
    audit.pass_if(
        len(xlsx_rows) == EXPECTED_DATA_ROWS,
        "XLSX_DATA_ROW_COUNT",
        f"XLSX ('{xlsx_sheet}') містить рівно {len(xlsx_rows)} рядків даних.",
        f"XLSX ('{xlsx_sheet}') містить {len(xlsx_rows)} рядків даних, очікується {EXPECTED_DATA_ROWS}.",
    )

    expected_records: dict[tuple[str, str, int | None], tuple[float, float]] = {}
    for fid, (lon, lat) in point_coords.items():
        expected_records[(fid, "Point", None)] = (lon, lat)
    for fid, verts in line_coords.items():
        for v_idx, (lon, lat) in enumerate(verts):
            expected_records[(fid, "LineString", v_idx)] = (lon, lat)

    csv_map: dict[tuple[str, str, int | None], dict[str, float]] = {}
    csv_keys: list[tuple[str, str, int | None]] = []
    csv_math_errors: list[str] = []

    for i, r in df_csv.iterrows():
        fid = str(r.get("Feature ID") or "").strip()
        gtype = str(r.get("Тип геометрії") or "").strip()
        raw_v = r.get("Індекс вершини")
        v_num = parse_num(raw_v)
        v_idx = int(v_num) if (v_num is not None and v_num.is_integer()) else None
        key = (fid, gtype, v_idx)
        csv_keys.append(key)

        lon = parse_num(r.get("WGS84 longitude"))
        lat = parse_num(r.get("WGS84 latitude"))
        e_tab = parse_num(r.get("UTM Easting (EPSG:32636)"))
        n_tab = parse_num(r.get("UTM Northing (EPSG:32636)"))
        de_tab = parse_num(r.get("ΔE (м)"))
        dn_tab = parse_num(r.get("ΔN (м)"))
        x_tab = parse_num(r.get("x_local (м)"))
        z_tab = parse_num(r.get("z_local (м)"))

        if not is_valid_wgs84(lon, lat) or None in (e_tab, n_tab, de_tab, dn_tab, x_tab, z_tab):
            csv_math_errors.append(f"Row {i} ({key}): відсутнє/некоректне число")
            continue

        e_ind, n_ind = transformer.transform(lon, lat)
        de_ind = e_ind - e0_calc
        dn_ind = n_ind - n0_calc
        x_ind = K_FACTOR * de_ind
        z_ind = K_FACTOR * dn_ind

        if (
            abs(e_tab - e_ind) > UTM_TOL
            or abs(n_tab - n_ind) > UTM_TOL
            or abs(de_tab - de_ind) > LOCAL_TOL
            or abs(dn_tab - dn_ind) > LOCAL_TOL
            or abs(x_tab - x_ind) > LOCAL_TOL
            or abs(z_tab - z_ind) > LOCAL_TOL
        ):
            csv_math_errors.append(f"Row {i} ({key}): розбіжність перерахунку")

        csv_map[key] = {
            "lon": lon,
            "lat": lat,
            "E": e_ind,
            "N": n_ind,
            "dE": de_ind,
            "dN": dn_ind,
            "x": x_ind,
            "z": z_ind,
        }

    audit.pass_if(
        len(csv_keys) == len(set(csv_keys)),
        "CSV_UNIQUE_KEYS",
        "У CSV немає дубльованих ключів (Feature ID, тип, індекс вершини).",
        "У CSV виявлено дубльовані ключі рядків.",
    )
    audit.pass_if(
        set(csv_map.keys()) == set(expected_records.keys()),
        "CSV_MATCHES_GEOJSON_KEYS",
        "Набір точок і вершин LineString у CSV точно відповідає GeoJSON.",
        f"Розбіжність ключів CSV vs GeoJSON: лише CSV={sorted(set(csv_map)-set(expected_records))}, лише GeoJSON={sorted(set(expected_records)-set(csv_map))}.",
    )
    audit.pass_if(
        len(csv_math_errors) == 0,
        "CSV_INDEPENDENT_MATH",
        f"Усі {len(csv_map)} рядків CSV пройшли незалежний перерахунок WGS84->UTM36N та K=0.40 у межах допусків.",
        f"Помилки перерахунку в CSV ({len(csv_math_errors)}): {csv_math_errors[:5]}.",
    )

    line_order_errors: list[str] = []
    for fid, verts in line_coords.items():
        for v_idx, (g_lon, g_lat) in enumerate(verts):
            c_rec = csv_map.get((fid, "LineString", v_idx))
            if c_rec is None:
                line_order_errors.append(f"{fid}[{v_idx}] відсутня у CSV")
            elif abs(c_rec["lon"] - g_lon) > DEG_TOL or abs(c_rec["lat"] - g_lat) > DEG_TOL:
                line_order_errors.append(f"{fid}[{v_idx}] координати CSV != GeoJSON")
    audit.pass_if(
        len(line_order_errors) == 0,
        "LINESTRING_ALL_VERTICES_CSV",
        "Усі вершини всіх 7 LineString (включно з проміжними) у CSV збігаються з GeoJSON за індексом і координатами.",
        f"Помилки вершин LineString у CSV: {line_order_errors}.",
    )

    xlsx_keys: list[tuple[str, str, int | None]] = []
    xlsx_missing_cached = 0
    xlsx_formula_mismatches: list[str] = []
    xlsx_vs_csv_mismatches: list[str] = []

    for r_obj in xlsx_rows:
        key = (r_obj["Feature ID"], r_obj["Тип геометрії"], r_obj["Індекс вершини"])
        xlsx_keys.append(key)
        vals = r_obj["values"]
        forms = r_obj["formulas"]

        lon = parse_num(vals.get("WGS84 longitude"))
        lat = parse_num(vals.get("WGS84 latitude"))
        e_val = parse_num(vals.get("UTM Easting (EPSG:32636)"))
        n_val = parse_num(vals.get("UTM Northing (EPSG:32636)"))

        if not is_valid_wgs84(lon, lat) or e_val is None or n_val is None:
            xlsx_formula_mismatches.append(f"Row {r_obj['_excel_row']} {key}: некоректні базові WGS84/UTM")
            continue

        e_ind, n_ind = transformer.transform(lon, lat)
        de_ind = e_ind - e0_calc
        dn_ind = n_ind - n0_calc
        x_ind = K_FACTOR * de_ind
        z_ind = K_FACTOR * dn_ind

        for col_name, calc_val in [
            ("ΔE (м)", de_ind),
            ("ΔN (м)", dn_ind),
            ("x_local (м)", x_ind),
            ("z_local (м)", z_ind),
        ]:
            raw_cell = vals.get(col_name)
            parsed_cell = parse_num(raw_cell)
            f_str = forms.get(col_name)
            if parsed_cell is None:
                xlsx_missing_cached += 1
                if not (isinstance(f_str, str) and f_str.startswith("=")):
                    xlsx_formula_mismatches.append(
                        f"Row {r_obj['_excel_row']} {key} {col_name}: порожнє значення без формули"
                    )
            elif abs(parsed_cell - calc_val) > LOCAL_TOL:
                xlsx_formula_mismatches.append(
                    f"Row {r_obj['_excel_row']} {key} {col_name}: розбіжність кешу {parsed_cell} vs {calc_val}"
                )

        c_rec = csv_map.get(key)
        if c_rec is None:
            xlsx_vs_csv_mismatches.append(f"{key}: відсутній у CSV")
        else:
            if abs(lon - c_rec["lon"]) > DEG_TOL or abs(lat - c_rec["lat"]) > DEG_TOL:
                xlsx_vs_csv_mismatches.append(f"{key}: WGS84 CSV != XLSX")
            if abs(e_val - c_rec["E"]) > UTM_TOL or abs(n_val - c_rec["N"]) > UTM_TOL:
                xlsx_vs_csv_mismatches.append(f"{key}: UTM CSV != XLSX")
            for col_name, ind_val in [
                ("ΔE (м)", de_ind),
                ("ΔN (м)", dn_ind),
                ("x_local (м)", x_ind),
                ("z_local (м)", z_ind),
            ]:
                parsed_cell = parse_num(vals.get(col_name))
                if parsed_cell is None or abs(parsed_cell - ind_val) > LOCAL_TOL:
                    xlsx_vs_csv_mismatches.append(
                        f"{key} {col_name}: XLSX значення={parsed_cell} != CSV/calc={ind_val:.6f}"
                    )

    audit.pass_if(
        len(xlsx_keys) == len(set(xlsx_keys)),
        "XLSX_UNIQUE_KEYS",
        "У XLSX немає дубльованих ключів даних.",
        "У XLSX виявлено дубльовані ключі даних.",
    )
    audit.pass_if(
        set(xlsx_keys) == set(expected_records.keys()),
        "XLSX_MATCHES_GEOJSON_KEYS",
        "Набір точок і вершин LineString у XLSX точно відповідає GeoJSON.",
        "Розбіжність ключів XLSX vs GeoJSON.",
    )
    if xlsx_missing_cached > 0:
        audit.add(
            "FAIL",
            "XLSX_MISSING_CACHED_VALUES",
            f"У XLSX виявлено {xlsx_missing_cached} клітинок із формулами без збережених кешованих значень (data_only=True -> None), хоча обчислені за формулами значення збігаються з CSV/pyproj.",
        )
    audit.pass_if(
        len(xlsx_formula_mismatches) == 0,
        "XLSX_FORMULA_INTEGRITY",
        "Формули та числові значення XLSX узгоджені з незалежним розрахунком.",
        f"Проблеми формул/значень у XLSX ({len(xlsx_formula_mismatches)}): {xlsx_formula_mismatches[:5]}.",
    )
    audit.pass_if(
        len(xlsx_vs_csv_mismatches) == 0,
        "CSV_XLSX_EXACT_MATCH",
        "CSV та XLSX повністю збігаються за всіма ключами та числовими координатами.",
        f"Розбіжностей між CSV та XLSX зафіксовано: {len(xlsx_vs_csv_mismatches)} (перші: {xlsx_vs_csv_mismatches[:5]}).",
    )

    for bad_token, canonical in KNOWN_ID_VARIANTS.items():
        matched_ids = [
            extract_feature_id(f) or f"<idx:{i}>"
            for i, f in enumerate(features)
            if bad_token in json.dumps(f, ensure_ascii=False)
        ]
        if matched_ids:
            audit.warn(
                f"METADATA_VARIANT_{bad_token}",
                f"Знайдено варіант '{bad_token}' (очікуваний формат '{canonical}') у features: {matched_ids}.",
            )

    if "Т 1024" in gj_str:
        cyr_ids = [
            extract_feature_id(f) or f"<idx:{i}>"
            for i, f in enumerate(features)
            if "Т 1024" in json.dumps(f, ensure_ascii=False)
        ]
        audit.warn(
            "METADATA_CYRILLIC_T1024",
            f"Знайдено 'Т 1024' (кирилична 'Т' та пробіл замість латинського 'T-1024') у features: {cyr_ids}.",
        )

    audit.pass_if(
        EXPECTED_FEATURES == EXPECTED_POINTS + EXPECTED_LINES,
        "SELF_AUDIT_COUNTS_CONSISTENCY",
        f"Баланс очікуваних лічильників узгоджений: {EXPECTED_POINTS} + {EXPECTED_LINES} = {EXPECTED_FEATURES}.",
        "Неузгодженість констант EXPECTED_FEATURES / EXPECTED_POINTS / EXPECTED_LINES.",
    )
    audit.pass_if(
        EXPECTED_DATA_ROWS == EXPECTED_POINTS + EXPECTED_LINE_VERTICES,
        "SELF_AUDIT_ROW_SUM",
        f"Баланс рядків узгоджений: {EXPECTED_POINTS} точок + {EXPECTED_LINE_VERTICES} вершин = {EXPECTED_DATA_ROWS}.",
        "Неузгодженість EXPECTED_DATA_ROWS та суми точок і вершин.",
    )

    return audit


def main() -> int:
    parser = argparse.ArgumentParser(description="Independent read-only Usivka3D coordinate network auditor")
    parser.add_argument("--geojson", type=Path, default=Path("Usivka3D_network_v2_with_anchor.geojson"))
    parser.add_argument("--csv", type=Path, default=Path("Usivka3D_coordinates_v2.csv"))
    parser.add_argument("--xlsx", type=Path, default=Path("Usivka3D_coordinates_v2.xlsx"))
    parser.add_argument(
        "--report",
        type=Path,
        default=Path("../../../../Usivka3D_Audit_Output/independent_audit_report.txt"),
    )
    args = parser.parse_args()

    audit = run_audit(args.geojson, args.csv, args.xlsx)

    lines: list[str] = []
    lines.append("==========================================================")
    lines.append("Usivka3D — НЕЗАЛЕЖНИЙ АУДИТ КООРДИНАТНОЇ МЕРЕЖІ")
    lines.append("==========================================================")
    lines.append(f"GeoJSON : {args.geojson}")
    lines.append(f"CSV     : {args.csv}")
    lines.append(f"XLSX    : {args.xlsx}")
    lines.append(f"Допуски : DEG_TOL={DEG_TOL}, UTM_TOL={UTM_TOL} м, LOCAL_TOL={LOCAL_TOL} м")
    lines.append("----------------------------------------------------------")
    for f in audit.findings:
        lines.append(f"[{f.level}] {f.code}: {f.message}")
    counts = audit.counts
    lines.append("----------------------------------------------------------")
    lines.append(f"Підсумок: PASS={counts['PASS']} | WARN={counts['WARN']} | FAIL={counts['FAIL']}")
    lines.append(f"ФІНАЛЬНИЙ СТАТУС: {audit.final_status}")
    lines.append("==========================================================")

    report_text = "\n".join(lines) + "\n"
    print(report_text, end="")

    report_path = args.report
    report_path.parent.mkdir(parents=True, exist_ok=True)
    report_path.write_text(report_text, encoding="utf-8")
    print(f"Звіт збережено у: {report_path.resolve()}")

    return 1 if counts["FAIL"] > 0 else 0


if __name__ == "__main__":
    raise SystemExit(main())
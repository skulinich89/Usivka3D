#!/usr/bin/env python3
"""
Read-only validator for the Usivka3D road-network coordinate package.

Checks:
- GeoJSON FeatureCollection structure and expected feature counts.
- Unique feature IDs and geometry types.
- CSV/XLSX table structure and row counts.
- GeoJSON coordinates against CSV and XLSX coordinates.
- Every LineString vertex and its order.
- UTM 36N and local coordinates recalculated from WGS84 using K=0.40.
- Known identifier spelling issues (reported only; never auto-corrected).

Dependencies:
    pip install pyproj openpyxl

Example:
    python validate_usivka3d.py \
      --geojson Usivka3D_network_v2_with_anchor.geojson \
      --csv Usivka3D_coordinates_v2.csv \
      --xlsx Usivka3D_coordinates_v2.xlsx

The script never edits input files.
"""

from __future__ import annotations

import argparse
import csv
import json
import math
import sys
from collections import Counter, defaultdict
from pathlib import Path
from typing import Any

try:
    from pyproj import Transformer
except ImportError:
    print("ERROR: Missing dependency 'pyproj'. Install with: pip install pyproj")
    sys.exit(2)

try:
    from openpyxl import load_workbook
except ImportError:
    print("ERROR: Missing dependency 'openpyxl'. Install with: pip install openpyxl")
    sys.exit(2)


EXPECTED_FEATURES = 37
EXPECTED_POINTS = 30
EXPECTED_LINES = 7
EXPECTED_CSV_ROWS = 55
EXPECTED_LINE_VERTICES = 25

ANCHOR_ID = "anchor_usivka_center_church"
ANCHOR_LON = 31.687820
ANCHOR_LAT = 50.521978
K = 0.40

# Numerical tolerances. UTM/local values are stored as decimal text in CSV/XLSX.
DEG_TOL = 1e-9
METRE_TOL = 0.02

REQUIRED_COLUMNS = [
    "Feature ID",
    "Тип геометрії",
    "Індекс вершини",
    "WGS84 longitude",
    "WGS84 latitude",
    "UTM Easting (EPSG:32636)",
    "UTM Northing (EPSG:32636)",
    "ΔE (м)",
    "ΔN (м)",
    "x_local (м)",
    "z_local (м)",
]

KNOWN_ID_ISSUES = {
    "0101004": "O-101004",
    "T2541": "T-25-41",
    "O101004": "O-101004",
}

TO_UTM = Transformer.from_crs("EPSG:4326", "EPSG:32636", always_xy=True)


class Report:
    def __init__(self) -> None:
        self.passed = 0
        self.failed = 0
        self.warnings = 0
        self.details: list[tuple[str, str, str]] = []

    def check(self, name: str, ok: bool, detail: str = "") -> None:
        status = "PASS" if ok else "FAIL"
        self.details.append((status, name, detail))
        if ok:
            self.passed += 1
        else:
            self.failed += 1

    def warn(self, name: str, detail: str) -> None:
        self.details.append(("WARN", name, detail))
        self.warnings += 1

    def print(self) -> None:
        print("\n========== Usivka3D validation report ==========")
        for status, name, detail in self.details:
            suffix = f" — {detail}" if detail else ""
            print(f"[{status}] {name}{suffix}")
        print("------------------------------------------------")
        print(
            f"PASS: {self.passed} | FAIL: {self.failed} | "
            f"WARN: {self.warnings}"
        )
        if self.failed:
            print("RESULT: FAIL — do not use this package as validated.")
        elif self.warnings:
            print("RESULT: PASS WITH WARNINGS — review warnings before approval.")
        else:
            print("RESULT: PASS")
        print("================================================")


def as_float(value: Any) -> float | None:
    if value is None or str(value).strip() == "":
        return None
    try:
        result = float(str(value).strip().replace(",", "."))
        return result if math.isfinite(result) else None
    except (TypeError, ValueError):
        return None


def normalize_header(value: Any) -> str:
    return str(value).strip() if value is not None else ""


def read_csv(path: Path) -> tuple[list[dict[str, Any]], list[str]]:
    with path.open("r", encoding="utf-8-sig", newline="") as f:
        reader = csv.DictReader(f)
        headers = [normalize_header(h) for h in (reader.fieldnames or [])]
        rows = []
        for row in reader:
            rows.append({normalize_header(k): v for k, v in row.items()})
    return rows, headers


def read_xlsx(path: Path) -> tuple[list[dict[str, Any]], list[str], str]:
    wb = load_workbook(path, read_only=True, data_only=True)
    try:
        for ws in wb.worksheets:
            iterator = ws.iter_rows(values_only=True)
            first = next(iterator, None)
            if not first:
                continue
            headers = [normalize_header(v) for v in first]
            if "Feature ID" not in headers:
                continue
            rows = []
            for values in iterator:
                if values is None or all(v is None for v in values):
                    continue
                row = {}
                for idx, header in enumerate(headers):
                    if header:
                        row[header] = values[idx] if idx < len(values) else None
                rows.append(row)
            return rows, headers, ws.title
    finally:
        wb.close()
    raise ValueError("No worksheet with a 'Feature ID' header was found.")


def get_feature_id(feature: dict[str, Any]) -> str | None:
    props = feature.get("properties") or {}
    candidates = [
        feature.get("id"),
        props.get("id"),
        props.get("feature_id"),
        props.get("Feature ID"),
        props.get("ID"),
    ]
    for value in candidates:
        if value is not None and str(value).strip():
            return str(value).strip()
    return None


def geometry_type(feature: dict[str, Any]) -> str | None:
    geom = feature.get("geometry")
    return geom.get("type") if isinstance(geom, dict) else None


def flatten_geojson(geojson: dict[str, Any]) -> tuple[dict[str, dict], dict[str, list]]:
    point_features: dict[str, dict] = {}
    line_features: dict[str, list] = {}
    duplicate_ids: list[str] = []

    for feature in geojson.get("features", []):
        fid = get_feature_id(feature)
        gtype = geometry_type(feature)
        if not fid:
            continue
        if gtype == "Point":
            if fid in point_features:
                duplicate_ids.append(fid)
            point_features[fid] = feature
        elif gtype == "LineString":
            if fid in line_features:
                duplicate_ids.append(fid)
            coords = (feature.get("geometry") or {}).get("coordinates")
            line_features[fid] = coords if isinstance(coords, list) else []
    return point_features, line_features, duplicate_ids


def row_key(row: dict[str, Any]) -> tuple[str, str, int | None]:
    fid = str(row.get("Feature ID", "")).strip()
    gtype = str(row.get("Тип геометрії", "")).strip()
    raw_index = row.get("Індекс вершини")
    if raw_index is None or str(raw_index).strip() == "":
        index = None
    else:
        numeric = as_float(raw_index)
        index = int(numeric) if numeric is not None and numeric.is_integer() else -999999
    return fid, gtype, index


def compare_numeric(
    report: Report,
    label: str,
    actual: Any,
    expected: float | None,
    tolerance: float,
) -> None:
    value = as_float(actual)
    if expected is None or value is None:
        report.check(label, False, f"некоректне або відсутнє число: {actual!r}")
        return
    delta = abs(value - expected)
    report.check(label, delta <= tolerance, f"|Δ|={delta:.12g}, допуск={tolerance:g}")


def validate_table_rows(
    report: Report,
    rows: list[dict[str, Any]],
    source_name: str,
    point_features: dict[str, dict],
    line_features: dict[str, list],
    anchor_e: float,
    anchor_n: float,
) -> None:
    keys = [row_key(r) for r in rows]
    key_counts = Counter(keys)
    report.check(
        f"{source_name}: немає повторних ключів (Feature ID, тип, індекс)",
        all(count == 1 for count in key_counts.values()),
        f"повторів: {sum(c - 1 for c in key_counts.values() if c > 1)}",
    )

    point_rows = {k[0]: r for k, r in zip(keys, rows) if k[1] == "Point"}
    line_rows: dict[str, list[tuple[int | None, dict[str, Any]]]] = defaultdict(list)
    for key, row in zip(keys, rows):
        if key[1] == "LineString":
            line_rows[key[0]].append((key[2], row))

    report.check(
        f"{source_name}: кількість рядків",
        len(rows) == EXPECTED_CSV_ROWS,
        f"отримано {len(rows)}, очікується {EXPECTED_CSV_ROWS}",
    )
    report.check(
        f"{source_name}: кількість Point-рядків",
        len(point_rows) == EXPECTED_POINTS,
        f"отримано {len(point_rows)}, очікується {EXPECTED_POINTS}",
    )
    line_vertex_count = sum(len(v) for v in line_rows.values())
    report.check(
        f"{source_name}: кількість LineString-вершин",
        line_vertex_count == EXPECTED_LINE_VERTICES,
        f"отримано {line_vertex_count}, очікується {EXPECTED_LINE_VERTICES}",
    )

    expected_point_ids = set(point_features)
    expected_line_ids = set(line_features)
    report.check(
        f"{source_name}: Point ID відповідають GeoJSON",
        set(point_rows) == expected_point_ids,
        f"відсутні={sorted(expected_point_ids - set(point_rows))}; "
        f"зайві={sorted(set(point_rows) - expected_point_ids)}",
    )
    report.check(
        f"{source_name}: LineString ID відповідають GeoJSON",
        set(line_rows) == expected_line_ids,
        f"відсутні={sorted(expected_line_ids - set(line_rows))}; "
        f"зайві={sorted(set(line_rows) - expected_line_ids)}",
    )

    # Point rows: compare coordinates and independently recompute UTM/local values.
    for fid, feature in point_features.items():
        row = point_rows.get(fid)
        if row is None:
            continue
        coords = (feature.get("geometry") or {}).get("coordinates")
        if not isinstance(coords, list) or len(coords) < 2:
            report.check(f"{source_name}: геометрія точки {fid}", False, "невалідні координати")
            continue
        lon, lat = float(coords[0]), float(coords[1])
        compare_numeric(report, f"{source_name}: {fid} longitude", row.get("WGS84 longitude"), lon, DEG_TOL)
        compare_numeric(report, f"{source_name}: {fid} latitude", row.get("WGS84 latitude"), lat, DEG_TOL)
        check_recalculated(report, source_name, fid, row, lon, lat, anchor_e, anchor_n)

    # LineString rows: compare each vertex by index and preserve vertex order.
    for fid, coords in line_features.items():
        indexed_rows = line_rows.get(fid, [])
        indexed_rows.sort(key=lambda item: item[0] if item[0] is not None else -1)
        report.check(
            f"{source_name}: {fid} індекси вершин",
            [idx for idx, _ in indexed_rows] == list(range(len(coords))),
            f"таблиця={[idx for idx, _ in indexed_rows]}, GeoJSON=0..{len(coords)-1}",
        )
        for idx, coord in enumerate(coords):
            if idx >= len(indexed_rows):
                continue
            row_index, row = indexed_rows[idx]
            if row_index != idx:
                continue
            if not isinstance(coord, list) or len(coord) < 2:
                report.check(f"{source_name}: {fid}[{idx}] геометрія", False, "невалідна вершина")
                continue
            lon, lat = float(coord[0]), float(coord[1])
            label = f"{source_name}: {fid}[{idx}]"
            compare_numeric(report, f"{label} longitude", row.get("WGS84 longitude"), lon, DEG_TOL)
            compare_numeric(report, f"{label} latitude", row.get("WGS84 latitude"), lat, DEG_TOL)
            check_recalculated(report, source_name, f"{fid}[{idx}]", row, lon, lat, anchor_e, anchor_n)


def check_recalculated(
    report: Report,
    source_name: str,
    label: str,
    row: dict[str, Any],
    lon: float,
    lat: float,
    anchor_e: float,
    anchor_n: float,
) -> None:
    easting, northing = TO_UTM.transform(lon, lat)
    de = easting - anchor_e
    dn = northing - anchor_n
    expected = {
        "UTM Easting (EPSG:32636)": easting,
        "UTM Northing (EPSG:32636)": northing,
        "ΔE (м)": de,
        "ΔN (м)": dn,
        "x_local (м)": K * de,
        "z_local (м)": K * dn,
    }
    for column, value in expected.items():
        compare_numeric(
            report,
            f"{source_name}: {label} {column}",
            row.get(column),
            value,
            METRE_TOL,
        )


def main() -> int:
    parser = argparse.ArgumentParser(description="Read-only Usivka3D road network validator")
    parser.add_argument("--geojson", required=True, type=Path)
    parser.add_argument("--csv", required=True, type=Path)
    parser.add_argument("--xlsx", required=True, type=Path)
    parser.add_argument("--report", type=Path, default=Path("Usivka3D_validation_report.txt"))
    args = parser.parse_args()

    report = Report()

    for path in (args.geojson, args.csv, args.xlsx):
        report.check(f"Файл існує: {path}", path.is_file())
    if report.failed:
        report.print()
        return 1

    try:
        geojson = json.loads(args.geojson.read_text(encoding="utf-8-sig"))
    except Exception as exc:
        report.check("Читання GeoJSON", False, str(exc))
        report.print()
        return 1

    report.check(
        "GeoJSON має тип FeatureCollection",
        isinstance(geojson, dict) and geojson.get("type") == "FeatureCollection",
    )
    features = geojson.get("features", []) if isinstance(geojson, dict) else []
    report.check(
        "Кількість GeoJSON Features",
        len(features) == EXPECTED_FEATURES,
        f"отримано {len(features)}, очікується {EXPECTED_FEATURES}",
    )

    type_counts = Counter(geometry_type(f) for f in features)
    report.check(
        "Кількість геометрій Point",
        type_counts.get("Point", 0) == EXPECTED_POINTS,
        f"отримано {type_counts.get('Point', 0)}, очікується {EXPECTED_POINTS}",
    )
    report.check(
        "Кількість геометрій LineString",
        type_counts.get("LineString", 0) == EXPECTED_LINES,
        f"отримано {type_counts.get('LineString', 0)}, очікується {EXPECTED_LINES}",
    )
    unsupported = {k: v for k, v in type_counts.items() if k not in {"Point", "LineString"}}
    report.check("GeoJSON не містить інших типів геометрій", not unsupported, str(unsupported))

    point_features, line_features, duplicate_ids = flatten_geojson(geojson)
    report.check(
        "Унікальність ID GeoJSON",
        not duplicate_ids and len(point_features) + len(line_features) == len(features),
        f"дублікати/відсутні ID: {duplicate_ids}",
    )

    anchor = point_features.get(ANCHOR_ID)
    anchor_coords = (anchor.get("geometry") or {}).get("coordinates") if anchor else None
    anchor_ok = (
        isinstance(anchor_coords, list)
        and len(anchor_coords) >= 2
        and abs(float(anchor_coords[0]) - ANCHOR_LON) <= DEG_TOL
        and abs(float(anchor_coords[1]) - ANCHOR_LAT) <= DEG_TOL
    )
    report.check(
        "Опорна точка anchor_usivka_center_church",
        anchor_ok,
        f"отримано {anchor_coords}, очікується [{ANCHOR_LON}, {ANCHOR_LAT}]",
    )

    if not anchor_ok:
        report.check("Перевірка координатних таблиць", False, "неможливо визначити початок UTM")
        report.print()
        return 1

    anchor_e, anchor_n = TO_UTM.transform(ANCHOR_LON, ANCHOR_LAT)
    compare_numeric(report, "Anchor UTM Easting", anchor_e, 406983.5430242991, 0.02)
    compare_numeric(report, "Anchor UTM Northing", anchor_n, 5597491.427126644, 0.02)

    # Known identifiers are warnings only. The script does not modify source data.
    properties_text = json.dumps(geojson, ensure_ascii=False)
    for bad, expected in KNOWN_ID_ISSUES.items():
        if bad in properties_text:
            report.warn(
                f"Можлива помилка ідентифікатора {bad}",
                f"перевірити вручну; очікуваний запис: {expected}",
            )

    # Check required CSV/XLSX headers.
    try:
        csv_rows, csv_headers = read_csv(args.csv)
        report.check(
            "CSV містить усі обов'язкові колонки",
            all(col in csv_headers for col in REQUIRED_COLUMNS),
            f"відсутні: {[c for c in REQUIRED_COLUMNS if c not in csv_headers]}",
        )
        validate_table_rows(report, csv_rows, "CSV", point_features, line_features, anchor_e, anchor_n)
    except Exception as exc:
        report.check("Читання/перевірка CSV", False, str(exc))

    try:
        xlsx_rows, xlsx_headers, sheet_name = read_xlsx(args.xlsx)
        report.check(
            f"XLSX: аркуш '{sheet_name}' містить усі обов'язкові колонки",
            all(col in xlsx_headers for col in REQUIRED_COLUMNS),
            f"відсутні: {[c for c in REQUIRED_COLUMNS if c not in xlsx_headers]}",
        )
        validate_table_rows(report, xlsx_rows, "XLSX", point_features, line_features, anchor_e, anchor_n)

        # Compare CSV and XLSX cell values on shared logical keys.
        try:
            csv_rows_for_compare, _ = read_csv(args.csv)
            csv_map = {row_key(r): r for r in csv_rows_for_compare}
            xlsx_map = {row_key(r): r for r in xlsx_rows}
            shared = set(csv_map) & set(xlsx_map)
            report.check(
                "CSV і XLSX мають однакові ключі рядків",
                set(csv_map) == set(xlsx_map),
                f"лише CSV={len(set(csv_map)-set(xlsx_map))}; лише XLSX={len(set(xlsx_map)-set(csv_map))}",
            )
            value_mismatches = []
            for key in shared:
                for col in REQUIRED_COLUMNS:
                    a, b = csv_map[key].get(col), xlsx_map[key].get(col)
                    if col == "Feature ID" or col == "Тип геометрії" or col == "Індекс вершини":
                        sa = "" if a is None else str(a).strip()
                        sb = "" if b is None else str(b).strip()
                        if col == "Індекс вершини":
                            na, nb = as_float(a), as_float(b)
                            same = (na is None and nb is None) or (
                                na is not None and nb is not None and na == nb
                            )
                        else:
                            same = sa == sb
                    else:
                        na, nb = as_float(a), as_float(b)
                        same = (na is None and nb is None) or (
                            na is not None and nb is not None and abs(na - nb) <= METRE_TOL
                        )
                    if not same:
                        value_mismatches.append((key, col, a, b))
            report.check(
                "Значення CSV і XLSX збігаються",
                not value_mismatches,
                f"розбіжностей: {len(value_mismatches)}"
                + (f"; перші: {value_mismatches[:3]}" if value_mismatches else ""),
            )
        except Exception as exc:
            report.check("Порівняння CSV/XLSX", False, str(exc))
    except Exception as exc:
        report.check("Читання/перевірка XLSX", False, str(exc))

    report.print()

    lines = [
        "Usivka3D validation report",
        f"GeoJSON: {args.geojson}",
        f"CSV: {args.csv}",
        f"XLSX: {args.xlsx}",
        "",
    ]
    for status, name, detail in report.details:
        lines.append(f"[{status}] {name}" + (f" — {detail}" if detail else ""))
    lines += [
        "",
        f"PASS: {report.passed}",
        f"FAIL: {report.failed}",
        f"WARN: {report.warnings}",
        "RESULT: " + ("FAIL" if report.failed else "PASS WITH WARNINGS" if report.warnings else "PASS"),
    ]
    try:
        args.report.write_text("\n".join(lines) + "\n", encoding="utf-8")
        print(f"\nЗвіт збережено: {args.report.resolve()}")
    except Exception as exc:
        print(f"\nWARNING: не вдалося записати звіт: {exc}")

    return 1 if report.failed else 0


if __name__ == "__main__":
    raise SystemExit(main())

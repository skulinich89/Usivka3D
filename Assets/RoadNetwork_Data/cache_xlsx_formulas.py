#!/usr/bin/env python3
"""
Safe XML formula-cache populator for Usivka3D_coordinates_v2.xlsx.

IMPORTANT NOTICE:
This tool populates cached <v> values programmatically in worksheet XML
after strict pre- and post-checks. It is NOT a native formula calculation
performed by Microsoft Excel or LibreOffice Calc.

Modes:
  --dry-run : Full pre-flight audit and formula-logic calculation with zero disk writes.
  --apply   : External backup outside Unity, staging in target XLSX directory,
              strict verification of staging archive, atomic os.replace(),
              post-replace verification, and rollback from backup if post-replace fails.
"""

from __future__ import annotations

import argparse
import hashlib
import math
import os
import posixpath
import re
import shutil
import sys
import zipfile
import xml.etree.ElementTree as ET
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any

import openpyxl
import pandas as pd
from pyproj import Transformer

MAIN_NS = "http://schemas.openxmlformats.org/spreadsheetml/2006/main"
REL_NS = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"

TARGET_SHEET = "Coordinates_All_Vertices"
EXPECTED_SHEETS = [
    "Overview_Audit",
    "Coordinates_All_Vertices",
    "Dams_Verification",
    "Metadata_Audit",
]
DATA_START_ROW = 2
DATA_END_ROW = 56
EXPECTED_DATA_ROWS = 55
EXPECTED_FORMULA_CELLS = 220
SUMMARY_ROWS = (58, 59, 60)
REQUIRED_CSV_CALC_COLS = ["ΔE (м)", "ΔN (м)", "x_local (м)", "z_local (м)"]

# Agreed audit tolerances
DEG_TOL = 1e-9
UTM_TOL = 1e-6
LOCAL_TOL = 1e-6


class AuditAbortError(RuntimeError):
    """Raised when a mandatory safety, path, hash, ZIP, XML, or data check fails."""


@dataclass
class SummaryCacheStatus:
    row: int
    cells_with_formula_or_val: int
    cells_with_cached_val: int
    cells_missing_cached_val: int


@dataclass
class PreFlightSnapshot:
    target_xlsx: Path
    initial_sha256: str
    sheet_names: list[str]
    e0_ref: str
    n0_ref: str
    k_ref: str
    e0_val: float
    n0_val: float
    k_val: float
    formulas_220: dict[str, str]
    expected_cached_220: dict[str, float]
    max_utm_diff_vs_pyproj: float
    csv_max_diff: float | None
    summary_snapshot: dict[int, list[dict[str, Any]]]
    summary_cache_status: dict[int, SummaryCacheStatus]
    non_target_cells_snapshot: dict[str, dict[str, Any]]
    other_sheets_snapshot: dict[str, dict[str, dict[str, Any]]]
    worksheet_xml_style_map: dict[str, str | None]
    extra_data: dict[str, Any] = field(default_factory=dict)


def sha256_file(path: Path) -> str:
    try:
        h = hashlib.sha256()
        with path.open("rb") as f:
            for chunk in iter(lambda: f.read(65536), b""):
                h.update(chunk)
        return h.hexdigest()
    except OSError as exc:
        raise AuditAbortError(f"Failed to compute SHA-256 for {path}: {exc}") from exc


def parse_float_strict(val: Any, label: str) -> float:
    if val is None or isinstance(val, bool):
        raise AuditAbortError(f"Missing or invalid numeric value at {label}: {val!r}")
    if isinstance(val, (int, float)):
        f = float(val)
        if not math.isfinite(f):
            raise AuditAbortError(f"Non-finite numeric value at {label}: {val!r}")
        return f
    s = str(val).strip().replace(",", ".")
    if not s or s.startswith("="):
        raise AuditAbortError(f"Non-numeric or formula string at {label}: {val!r}")
    try:
        f = float(s)
    except ValueError as exc:
        raise AuditAbortError(f"Cannot parse float at {label}: {val!r}") from exc
    if not math.isfinite(f):
        raise AuditAbortError(f"Non-finite parsed float at {label}: {val!r}")
    return f


def expected_formula_for_cell(col_letter: str, row_idx: int) -> str:
    if col_letter == "I":
        return f"=G{row_idx}-Overview_Audit!$B$10"
    if col_letter == "J":
        return f"=H{row_idx}-Overview_Audit!$B$11"
    if col_letter == "K":
        return f"=Overview_Audit!$B$12*I{row_idx}"
    if col_letter == "L":
        return f"=Overview_Audit!$B$12*J{row_idx}"
    raise AuditAbortError(f"Unexpected formula column: {col_letter}")


def cell_style_dict(cell: Any) -> dict[str, Any]:
    return {
        "data_type": cell.data_type,
        "number_format": cell.number_format,
        "style_idx": getattr(cell, "style_id", None),
        "has_style": getattr(cell, "has_style", None),
        "font": (
            cell.font.name if cell.font else None,
            cell.font.size if cell.font else None,
            cell.font.bold if cell.font else None,
            cell.font.italic if cell.font else None,
            cell.font.underline if cell.font else None,
            cell.font.strike if cell.font else None,
            cell.font.color.type if (cell.font and cell.font.color) else None,
            cell.font.color.rgb if (cell.font and cell.font.color) else None,
            cell.font.color.theme if (cell.font and cell.font.color) else None,
            cell.font.color.tint if (cell.font and cell.font.color) else None,
        ),
        "fill": (
            cell.fill.fill_type if cell.fill else None,
            cell.fill.start_color.type if (cell.fill and cell.fill.start_color) else None,
            cell.fill.start_color.rgb if (cell.fill and cell.fill.start_color) else None,
            cell.fill.start_color.theme if (cell.fill and cell.fill.start_color) else None,
            cell.fill.start_color.tint if (cell.fill and cell.fill.start_color) else None,
            cell.fill.end_color.rgb if (cell.fill and cell.fill.end_color) else None,
        ),
        "border": (
            cell.border.top.style if (cell.border and cell.border.top) else None,
            cell.border.bottom.style if (cell.border and cell.border.bottom) else None,
            cell.border.left.style if (cell.border and cell.border.left) else None,
            cell.border.right.style if (cell.border and cell.border.right) else None,
            cell.border.diagonal.style if (cell.border and cell.border.diagonal) else None,
            cell.border.diagonalUp if cell.border else None,
            cell.border.diagonalDown if cell.border else None,
        ),
        "alignment": (
            (
                cell.alignment.horizontal,
                cell.alignment.vertical,
                cell.alignment.wrap_text,
                cell.alignment.text_rotation,
                cell.alignment.indent,
                cell.alignment.shrink_to_fit,
            )
            if cell.alignment
            else None
        ),
        "protection": (
            (cell.protection.locked, cell.protection.hidden) if cell.protection else None
        ),
    }


def capture_summary_rows(
    ws_f: Any,
    ws_v: Any,
) -> tuple[dict[int, list[dict[str, Any]]], dict[int, SummaryCacheStatus]]:
    snap: dict[int, list[dict[str, Any]]] = {}
    cache_status: dict[int, SummaryCacheStatus] = {}
    for r in SUMMARY_ROWS:
        row_items: list[dict[str, Any]] = []
        with_f_or_v = 0
        with_cached = 0
        missing_cached = 0
        for c in range(1, ws_f.max_column + 1):
            cf = ws_f.cell(r, c)
            cv = ws_v.cell(r, c)
            row_items.append(
                {
                    "coord": cf.coordinate,
                    "formula_or_val": cf.value,
                    "cached_val": cv.value,
                    "style": cell_style_dict(cf),
                }
            )
            if cf.value is not None:
                with_f_or_v += 1
                if isinstance(cf.value, str) and cf.value.startswith("="):
                    if cv.value is None or (isinstance(cv.value, str) and cv.value.strip() == ""):
                        missing_cached += 1
                    else:
                        with_cached += 1
        snap[r] = row_items
        cache_status[r] = SummaryCacheStatus(
            row=r,
            cells_with_formula_or_val=with_f_or_v,
            cells_with_cached_val=with_cached,
            cells_missing_cached_val=missing_cached,
        )
    return snap, cache_status


def capture_sheet_snapshot(ws_f: Any, ws_v: Any) -> dict[str, dict[str, Any]]:
    snap: dict[str, dict[str, Any]] = {}
    for r in range(1, ws_f.max_row + 1):
        for c in range(1, ws_f.max_column + 1):
            cf = ws_f.cell(r, c)
            cv = ws_v.cell(r, c)
            snap[cf.coordinate] = {
                "val_f": cf.value,
                "val_v": cv.value,
                "style": cell_style_dict(cf),
            }
    return snap


def is_path_inside_unity_project(path: Path) -> bool:
    """
    Detects whether a resolved path lies inside a Unity project tree or an 'Assets' folder.
    """
    resolved = path.resolve()
    parts_lower = [p.lower() for p in resolved.parts]
    if "assets" in parts_lower:
        return True

    for anc in [resolved, *resolved.parents]:
        if anc.name.lower() == "assets":
            return True
        if (anc / "Assets").is_dir() and (
            (anc / "ProjectSettings").is_dir() or (anc / "Packages").is_dir()
        ):
            return True
    return False


def validate_paths_strict(
    xlsx_arg: Path | None,
    backup_dir_arg: Path | None,
    csv_arg: Path | None,
    require_backup_dir: bool,
) -> tuple[Path, Path | None, Path | None]:
    if xlsx_arg is None or str(xlsx_arg).strip() == "":
        raise AuditAbortError("Target XLSX path is required and must not be empty.")
    if not xlsx_arg.is_absolute():
        raise AuditAbortError(
            f"Target XLSX path must be an explicit absolute path (relative path rejected): {xlsx_arg}"
        )

    abs_xlsx = xlsx_arg.resolve()
    if is_path_inside_unity_project(abs_xlsx):
        raise AuditAbortError(
            f"Target XLSX path is inside a Unity project / Assets tree, which is forbidden: {abs_xlsx}"
        )

    abs_backup: Path | None = None
    if backup_dir_arg is not None and str(backup_dir_arg).strip() != "":
        if not backup_dir_arg.is_absolute():
            raise AuditAbortError(
                f"Backup directory must be an explicit absolute path (relative path rejected): {backup_dir_arg}"
            )
        abs_backup = backup_dir_arg.resolve()
        if is_path_inside_unity_project(abs_backup):
            raise AuditAbortError(
                f"Backup directory is inside a Unity project / Assets tree, which is forbidden: {abs_backup}"
            )
        if abs_backup == abs_xlsx.parent or abs_backup.is_relative_to(abs_xlsx.parent):
            raise AuditAbortError(
                f"Backup directory must be outside the target XLSX directory and outside Unity: backup={abs_backup}, xlsx_dir={abs_xlsx.parent}"
            )
    elif require_backup_dir:
        raise AuditAbortError(
            "Safe external --backup-dir (explicit absolute path outside target XLSX dir and outside Unity/Assets) is required for --apply."
        )

    abs_csv: Path | None = None
    if csv_arg is not None and str(csv_arg).strip() != "":
        if not csv_arg.is_absolute():
            raise AuditAbortError(
                f"CSV path must be an explicit absolute path (relative path rejected): {csv_arg}"
            )
        abs_csv = csv_arg.resolve()

    return abs_xlsx, abs_backup, abs_csv


def verify_zip_integrity(zip_path: Path) -> None:
    if not zip_path.is_file():
        raise AuditAbortError(f"Archive file does not exist: {zip_path}")
    try:
        if not zipfile.is_zipfile(zip_path):
            raise AuditAbortError(f"File is not a valid ZIP/XLSX archive: {zip_path}")
        with zipfile.ZipFile(zip_path, "r") as zf:
            corrupt_name = zf.testzip()
            if corrupt_name is not None:
                raise AuditAbortError(f"Corrupt ZIP entry detected in {zip_path}: {corrupt_name}")
            names = set(zf.namelist())
            if "xl/workbook.xml" not in names or "[Content_Types].xml" not in names:
                raise AuditAbortError(f"Missing core OOXML parts in {zip_path}")
    except zipfile.BadZipFile as exc:
        raise AuditAbortError(f"BadZipFile while verifying {zip_path}: {exc}") from exc
    except OSError as exc:
        raise AuditAbortError(f"OS/ZIP error while verifying {zip_path}: {exc}") from exc


def resolve_sheet_xml_target(zf: zipfile.ZipFile, sheet_name: str) -> str:
    """
    Resolves worksheet XML path from xl/workbook.xml and xl/_rels/workbook.xml.rels
    relative to 'xl/' (base part of xl/workbook.xml), handling '../' segments,
    rejecting paths escaping outside the ZIP archive, and verifying entry existence.
    """
    try:
        wb_bytes = zf.read("xl/workbook.xml")
        rels_bytes = zf.read("xl/_rels/workbook.xml.rels")
        wb_root = ET.fromstring(wb_bytes)
        rels_root = ET.fromstring(rels_bytes)
    except (KeyError, ET.ParseError, OSError) as exc:
        raise AuditAbortError(f"Failed to read workbook/relationships XML: {exc}") from exc

    rel_map: dict[str, str] = {}
    for rel in rels_root:
        rid = rel.attrib.get("Id")
        target = rel.attrib.get("Target")
        target_mode = rel.attrib.get("TargetMode", "Internal")
        if rid and target is not None:
            if target_mode == "External":
                continue
            rel_map[rid] = target

    target_rid: str | None = None
    for sh in wb_root.findall(f".//{{{MAIN_NS}}}sheet"):
        if sh.attrib.get("name") == sheet_name:
            target_rid = sh.attrib.get(f"{{{REL_NS}}}id")
            break

    if not target_rid or target_rid not in rel_map:
        raise AuditAbortError(f"Relationship ID missing for worksheet {sheet_name!r}")

    raw_target = rel_map[target_rid].strip()
    if not raw_target or "\\" in raw_target:
        raise AuditAbortError(f"Invalid OOXML relationship Target {raw_target!r} for sheet {sheet_name!r}")

    if raw_target.startswith("/"):
        candidate = posixpath.normpath(raw_target.lstrip("/"))
    else:
        candidate = posixpath.normpath(posixpath.join("xl", raw_target))

    if candidate in ("", ".", "..") or candidate.startswith("../") or "/../" in candidate:
        raise AuditAbortError(
            f"Normalized OOXML path escapes archive or is invalid: raw={raw_target!r} -> norm={candidate!r}"
        )

    zip_members = set(zf.namelist())
    if candidate not in zip_members:
        raise AuditAbortError(
            f"Resolved worksheet XML member does not exist in ZIP archive: {candidate!r}"
        )

    return candidate


def _split_qname(tag: str) -> tuple[str | None, str]:
    if tag.startswith("{"):
        ns_uri, local = tag[1:].split("}", 1)
        return ns_uri, local
    return None, tag


def _collect_ns_prefix_map(raw_xml_text: str) -> dict[str, str]:
    prefix_to_ns: dict[str, str] = {}
    for prefix, uri in re.findall(r"\bxmlns:([A-Za-z_][\w.-]*)\s*=\s*[\"']([^\"']+)[\"']", raw_xml_text):
        prefix_to_ns[prefix] = uri
    return prefix_to_ns


def _resolve_main_ns_prefix(raw_xml_text: str) -> str | None:
    """
    Returns the explicit XML namespace prefix bound to MAIN_NS if the worksheet
    uses a prefixed MAIN_NS, or None if MAIN_NS is bound as default xmlns="...".
    """
    prefix_map = _collect_ns_prefix_map(raw_xml_text)
    for prefix, uri in prefix_map.items():
        if uri == MAIN_NS:
            return prefix
    return None


def verify_xml_220_formulas_and_cache(
    xlsx_path: Path,
    expected_formulas: dict[str, str],
    require_cached_v: bool,
    expected_cached_values: dict[str, float] | None = None,
) -> dict[str, str | None]:
    """
    Strict XML audit of all 220 target cells I2:L56:
    - Strictly 1 <c> XML element per target coordinate (rejects missing or duplicate cells).
    - Strictly 1 <f> formula element per target cell matching expected formula.
    - Namespace check: verifies <c>, <f>, and (when require_cached_v=True) <v> belong to MAIN_NS.
    - When require_cached_v=True, verifies strictly 1 numeric <v> per target cell.
    """
    verify_zip_integrity(xlsx_path)
    try:
        with zipfile.ZipFile(xlsx_path, "r") as zf:
            sheet_xml_path = resolve_sheet_xml_target(zf, TARGET_SHEET)
            raw_xml = zf.read(sheet_xml_path).decode("utf-8")
            root = ET.fromstring(raw_xml)
    except ET.ParseError as exc:
        raise AuditAbortError(f"XML parse error in {TARGET_SHEET}: {exc}") from exc
    except OSError as exc:
        raise AuditAbortError(f"File/ZIP read error during XML inspection: {exc}") from exc

    root_ns, root_local = _split_qname(root.tag)
    if root_local != "worksheet" or root_ns != MAIN_NS:
        raise AuditAbortError(
            f"Worksheet root element namespace mismatch: tag={root.tag!r}, expected MAIN_NS={MAIN_NS!r}"
        )

    c_elements_by_coord: dict[str, list[ET.Element]] = {coord: [] for coord in expected_formulas}
    cell_style_attr_map: dict[str, str | None] = {}

    for elem in root.iter():
        e_ns, e_local = _split_qname(elem.tag)
        if e_local == "c":
            if e_ns != MAIN_NS:
                raise AuditAbortError(
                    f"Element <c> has wrong/missing namespace {e_ns!r}, expected MAIN_NS={MAIN_NS!r}"
                )
            coord = elem.attrib.get("r")
            if coord:
                cell_style_attr_map[coord] = elem.attrib.get("s")
                if coord in c_elements_by_coord:
                    c_elements_by_coord[coord].append(elem)

    if len(c_elements_by_coord) != EXPECTED_FORMULA_CELLS:
        raise AuditAbortError(
            f"Expected {EXPECTED_FORMULA_CELLS} target coordinates, got {len(c_elements_by_coord)}"
        )

    for coord, exp_f in expected_formulas.items():
        c_list = c_elements_by_coord.get(coord, [])
        if len(c_list) != 1:
            raise AuditAbortError(
                f"Cell {coord} must have strictly 1 <c> XML element, found {len(c_list)}"
            )
        c_elem = c_list[0]

        f_elems: list[ET.Element] = []
        v_elems: list[ET.Element] = []
        for child in list(c_elem):
            ch_ns, ch_local = _split_qname(child.tag)
            if ch_local == "f":
                if ch_ns != MAIN_NS:
                    raise AuditAbortError(f"Formula <f> at {coord} has non-MAIN_NS namespace: {ch_ns!r}")
                f_elems.append(child)
            elif ch_local == "v":
                if ch_ns != MAIN_NS:
                    raise AuditAbortError(f"Cached value <v> at {coord} has non-MAIN_NS namespace: {ch_ns!r}")
                v_elems.append(child)

        if len(f_elems) != 1:
            raise AuditAbortError(
                f"Cell {coord} must have strictly 1 <f> element, found {len(f_elems)}"
            )
        f_text = (f_elems[0].text or "").strip()
        if not f_text:
            raise AuditAbortError(f"Empty <f> formula text at {coord}")
        if not f_text.startswith("="):
            f_text = "=" + f_text
        if f_text != exp_f:
            raise AuditAbortError(
                f"XML formula mismatch at {coord}: got {f_text!r}, expected {exp_f!r}"
            )

        if require_cached_v:
            if len(v_elems) != 1:
                raise AuditAbortError(
                    f"Cell {coord} must have strictly 1 <v> element after cache injection, found {len(v_elems)}"
                )
            v_num = parse_float_strict(v_elems[0].text, f"xml_v:{coord}")
            if expected_cached_values is not None and coord in expected_cached_values:
                if abs(v_num - expected_cached_values[coord]) > LOCAL_TOL:
                    raise AuditAbortError(
                        f"XML cached value mismatch at {coord}: got {v_num}, expected {expected_cached_values[coord]}"
                    )

    return cell_style_attr_map


def patch_worksheet_xml_cached_values_surgical(
    raw_xml_text: str,
    expected_formulas: dict[str, str],
    cached_values_by_coord: dict[str, float],
) -> str:
    """
    Surgically edits ONLY <v> elements inside matching <c r="..."> elements in raw XML text,
    preserving exact XML declaration, namespace prefixes, mc:Ignorable, extLst, whitespace,
    and all non-target elements/attributes. Uses the worksheet's MAIN_NS prefix (if any) when
    creating/replacing <v> elements and validates namespace membership via ET.fromstring.
    """
    ns_prefix = _resolve_main_ns_prefix(raw_xml_text)
    v_tag_open = f"<{ns_prefix}:v>" if ns_prefix else "<v>"
    v_tag_close = f"</{ns_prefix}:v>" if ns_prefix else "</v>"

    cell_block_pattern = re.compile(
        r"(<(?:\w+:)?c\b[^>]*\br=[\"']([A-Z]+[0-9]+)[\"'][^>]*>)(.*?)(</(?:\w+:)?c>)",
        re.DOTALL,
    )

    seen_coords: dict[str, int] = {coord: 0 for coord in expected_formulas}

    def _repl(match: re.Match[str]) -> str:
        open_tag = match.group(1)
        coord = match.group(2)
        inner_xml = match.group(3)
        close_tag = match.group(4)

        if coord not in cached_values_by_coord:
            return match.group(0)

        seen_coords[coord] = seen_coords.get(coord, 0) + 1
        if seen_coords[coord] > 1:
            raise AuditAbortError(f"Duplicate <c> element for target coordinate {coord} in XML")

        f_matches = list(
            re.finditer(
                r"<(?:\w+:)?f\b[^>]*>.*?</(?:\w+:)?f>|<(?:\w+:)?f\b[^>]*/\s*>",
                inner_xml,
                re.DOTALL,
            )
        )
        if len(f_matches) != 1:
            raise AuditAbortError(
                f"Expected strictly 1 <f> inside cell {coord}, found {len(f_matches)}"
            )

        v_formatted = repr(float(cached_values_by_coord[coord]))
        v_replacement = f"{v_tag_open}{v_formatted}{v_tag_close}"

        v_pair_pattern = re.compile(r"<(?:\w+:)?v\b[^>]*>.*?</(?:\w+:)?v>", re.DOTALL)
        v_self_pattern = re.compile(r"<(?:\w+:)?v\b[^>]*/\s*>", re.DOTALL)

        v_pairs = list(v_pair_pattern.finditer(inner_xml))
        v_selfs = list(v_self_pattern.finditer(inner_xml))
        if len(v_pairs) + len(v_selfs) > 1:
            raise AuditAbortError(f"Multiple <v> elements already present in cell {coord}")

        f_end_pos = f_matches[0].end()
        if len(v_pairs) == 1:
            if v_pairs[0].start() < f_end_pos:
                raise AuditAbortError(f"Expected <f> before <v> in cell {coord}")
            new_inner = v_pair_pattern.sub(v_replacement, inner_xml, count=1)
        elif len(v_selfs) == 1:
            if v_selfs[0].start() < f_end_pos:
                raise AuditAbortError(f"Expected <f> before <v/> in cell {coord}")
            new_inner = v_self_pattern.sub(v_replacement, inner_xml, count=1)
        else:
            new_inner = inner_xml[:f_end_pos] + v_replacement + inner_xml[f_end_pos:]

        return f"{open_tag}{new_inner}{close_tag}"

    updated_xml = cell_block_pattern.sub(_repl, raw_xml_text)

    for coord in expected_formulas:
        if seen_coords.get(coord, 0) != 1:
            raise AuditAbortError(
                f"Target cell {coord} visited {seen_coords.get(coord, 0)} times (expected strictly 1)"
            )

    try:
        parsed_root = ET.fromstring(updated_xml)
    except ET.ParseError as exc:
        raise AuditAbortError(f"Surgically patched XML failed well-formedness check: {exc}") from exc

    coord_to_c: dict[str, ET.Element] = {}
    for elem in parsed_root.iter():
        e_ns, e_local = _split_qname(elem.tag)
        if e_local == "c":
            if e_ns != MAIN_NS:
                raise AuditAbortError(f"Patched <c> has unexpected namespace {e_ns!r}")
            r_attr = elem.attrib.get("r")
            if r_attr in cached_values_by_coord:
                if r_attr in coord_to_c:
                    raise AuditAbortError(f"Duplicate target <c r='{r_attr}'> found after XML patch")
                coord_to_c[r_attr] = elem

    if len(coord_to_c) != EXPECTED_FORMULA_CELLS:
        raise AuditAbortError(
            f"Parsed patched XML contains {len(coord_to_c)} target <c> elements, expected {EXPECTED_FORMULA_CELLS}"
        )

    for coord, c_elem in coord_to_c.items():
        v_children = [ch for ch in list(c_elem) if _split_qname(ch.tag)[1] == "v"]
        if len(v_children) != 1:
            raise AuditAbortError(f"Patched cell {coord} has {len(v_children)} <v> children, expected 1")
        v_ns, _ = _split_qname(v_children[0].tag)
        if v_ns != MAIN_NS:
            raise AuditAbortError(
                f"Patched cell {coord} <v> namespace={v_ns!r} != MAIN_NS={MAIN_NS!r}"
            )

    return updated_xml


def validate_csv_strict(
    csv_path: Path,
    xlsx_rows_keys: list[tuple[str, str, int | None]],
) -> dict[tuple[str, str, int | None], dict[str, float]]:
    if not csv_path.is_file():
        raise AuditAbortError(f"CSV file does not exist: {csv_path}")
    try:
        df_csv = pd.read_csv(csv_path, encoding="utf-8-sig")
    except Exception as exc:
        raise AuditAbortError(f"Failed to read CSV {csv_path}: {exc}") from exc

    if len(df_csv) != EXPECTED_DATA_ROWS:
        raise AuditAbortError(
            f"CSV must contain strictly {EXPECTED_DATA_ROWS} rows, got {len(df_csv)}"
        )

    required_cols = ["Feature ID", "Тип геометрії", "Індекс вершини", *REQUIRED_CSV_CALC_COLS]
    missing_cols = [c for c in required_cols if c not in df_csv.columns]
    if missing_cols:
        raise AuditAbortError(f"CSV missing required columns: {missing_cols}")

    csv_records: dict[tuple[str, str, int | None], dict[str, float]] = {}
    for row_pos, row in df_csv.iterrows():
        fid = str(row["Feature ID"] if row["Feature ID"] is not None else "").strip()
        gtype = str(row["Тип геометрії"] if row["Тип геометрії"] is not None else "").strip()
        if not fid or not gtype:
            raise AuditAbortError(f"CSV row {row_pos} has empty Feature ID or geometry type")

        raw_idx = row["Індекс вершини"]
        if pd.isna(raw_idx) or str(raw_idx).strip() == "":
            v_idx: int | None = None
        else:
            parsed_idx = parse_float_strict(raw_idx, f"CSV[{row_pos}].Індекс вершини")
            if not parsed_idx.is_integer():
                raise AuditAbortError(f"CSV row {row_pos} has non-integer vertex index: {raw_idx!r}")
            v_idx = int(parsed_idx)

        key = (fid, gtype, v_idx)
        if key in csv_records:
            raise AuditAbortError(f"Duplicate logical key in CSV at row {row_pos}: {key}")

        vals = {col: parse_float_strict(row[col], f"CSV[{row_pos}].{col}") for col in REQUIRED_CSV_CALC_COLS}
        csv_records[key] = vals

    if len(csv_records) != EXPECTED_DATA_ROWS:
        raise AuditAbortError(f"CSV unique key count={len(csv_records)} != {EXPECTED_DATA_ROWS}")

    xlsx_key_set = set(xlsx_rows_keys)
    csv_key_set = set(csv_records.keys())
    if len(xlsx_rows_keys) != len(xlsx_key_set):
        raise AuditAbortError("XLSX data rows contain duplicate logical keys")
    if csv_key_set != xlsx_key_set:
        only_csv = sorted(str(k) for k in (csv_key_set - xlsx_key_set))
        only_xlsx = sorted(str(k) for k in (xlsx_key_set - csv_key_set))
        raise AuditAbortError(
            f"CSV and XLSX logical key mismatch: only_in_csv={only_csv}, only_in_xlsx={only_xlsx}"
        )

    return csv_records


def preflight_audit_and_calculate(xlsx_path: Path, csv_path: Path | None) -> PreFlightSnapshot:
    verify_zip_integrity(xlsx_path)
    initial_sha256 = sha256_file(xlsx_path)

    try:
        xls = pd.ExcelFile(xlsx_path)
        try:
            pd_sheets = list(xls.sheet_names)
        finally:
            xls.close()
    except Exception as exc:
        raise AuditAbortError(f"Failed to inspect workbook sheets via pandas: {exc}") from exc

    wb_f = None
    wb_v = None
    try:
        wb_f = openpyxl.load_workbook(xlsx_path, data_only=False)
        wb_v = openpyxl.load_workbook(xlsx_path, data_only=True)
        op_sheets = list(wb_f.sheetnames)

        if pd_sheets != op_sheets:
            raise AuditAbortError(f"Sheet list mismatch pandas={pd_sheets} vs openpyxl={op_sheets}")
        if op_sheets != EXPECTED_SHEETS:
            raise AuditAbortError(
                f"Worksheet list mismatch: got {op_sheets}, expected exact match {EXPECTED_SHEETS}"
            )

        ws_ov_f = wb_f["Overview_Audit"]
        ws_ov_v = wb_v["Overview_Audit"]
        e0_ref = "Overview_Audit!$B$10"
        n0_ref = "Overview_Audit!$B$11"
        k_ref = "Overview_Audit!$B$12"
        e0_val = parse_float_strict(ws_ov_f["B10"].value, "Overview_Audit!B10")
        n0_val = parse_float_strict(ws_ov_f["B11"].value, "Overview_Audit!B11")
        k_val = parse_float_strict(ws_ov_f["B12"].value, "Overview_Audit!B12")

        ws_f = wb_f[TARGET_SHEET]
        ws_v = wb_v[TARGET_SHEET]

        row_span = DATA_END_ROW - DATA_START_ROW + 1
        if row_span != EXPECTED_DATA_ROWS:
            raise AuditAbortError(f"Expected {EXPECTED_DATA_ROWS} data rows, configured {row_span}")

        formulas_220: dict[str, str] = {}
        expected_cached_220: dict[str, float] = {}
        xlsx_keys_ordered: list[tuple[str, str, int | None]] = []

        transformer = Transformer.from_crs("EPSG:4326", "EPSG:32636", always_xy=True)
        max_utm_diff = 0.0

        for r in range(DATA_START_ROW, DATA_END_ROW + 1):
            fid = str(ws_f.cell(r, 1).value or "").strip()
            gtype = str(ws_f.cell(r, 3).value or "").strip()
            raw_idx = ws_f.cell(r, 4).value
            if raw_idx is None or str(raw_idx).strip() == "":
                v_idx: int | None = None
            else:
                p_idx = parse_float_strict(raw_idx, f"D{r}")
                if not p_idx.is_integer():
                    raise AuditAbortError(f"Non-integer vertex index at D{r}: {raw_idx!r}")
                v_idx = int(p_idx)
            xlsx_keys_ordered.append((fid, gtype, v_idx))

            lon = parse_float_strict(ws_f.cell(r, 5).value, f"E{r}")
            lat = parse_float_strict(ws_f.cell(r, 6).value, f"F{r}")
            g_utm_e = parse_float_strict(ws_f.cell(r, 7).value, f"G{r}")
            h_utm_n = parse_float_strict(ws_f.cell(r, 8).value, f"H{r}")

            if not (-180.0 <= lon <= 180.0 and -90.0 <= lat <= 90.0):
                raise AuditAbortError(f"Invalid WGS84 coordinate pair at row {r}: lon={lon}, lat={lat}")

            py_e, py_n = transformer.transform(lon, lat)
            diff_e = abs(g_utm_e - py_e)
            diff_n = abs(h_utm_n - py_n)
            max_utm_diff = max(max_utm_diff, diff_e, diff_n)

            if diff_e > UTM_TOL or diff_n > UTM_TOL:
                raise AuditAbortError(
                    f"Row {r} UTM vs pyproj deviation exceeds UTM_TOL={UTM_TOL} m: diff_e={diff_e}, diff_n={diff_n}"
                )

            de_val = g_utm_e - e0_val
            dn_val = h_utm_n - n0_val
            x_val = de_val * k_val
            z_val = dn_val * k_val

            calc_by_col = {"I": de_val, "J": dn_val, "K": x_val, "L": z_val}
            for col_letter in ("I", "J", "K", "L"):
                coord = f"{col_letter}{r}"
                raw_f = ws_f[coord].value
                if not isinstance(raw_f, str) or not raw_f.startswith("="):
                    raise AuditAbortError(f"Missing formula in openpyxl at {coord}: {raw_f!r}")
                exp_f = expected_formula_for_cell(col_letter, r)
                if raw_f.strip() != exp_f:
                    raise AuditAbortError(
                        f"Formula mismatch at {coord}: got {raw_f!r}, expected {exp_f!r}"
                    )
                formulas_220[coord] = exp_f
                expected_cached_220[coord] = calc_by_col[col_letter]

        if len(formulas_220) != EXPECTED_FORMULA_CELLS or len(expected_cached_220) != EXPECTED_FORMULA_CELLS:
            raise AuditAbortError(
                f"Checked formula count={len(formulas_220)}, required strictly {EXPECTED_FORMULA_CELLS}"
            )

        csv_max_diff: float | None = None
        if csv_path is not None:
            csv_records = validate_csv_strict(csv_path, xlsx_keys_ordered)
            csv_max_diff = 0.0
            for idx_zero, key in enumerate(xlsx_keys_ordered):
                excel_r = DATA_START_ROW + idx_zero
                c_vals = csv_records[key]
                for col_letter, col_title in zip(("I", "J", "K", "L"), REQUIRED_CSV_CALC_COLS):
                    c_num = c_vals[col_title]
                    e_num = expected_cached_220[f"{col_letter}{excel_r}"]
                    diff_c = abs(c_num - e_num)
                    csv_max_diff = max(csv_max_diff, diff_c)
                    if diff_c > LOCAL_TOL:
                        raise AuditAbortError(
                            f"CSV vs Excel formula value mismatch at {key} ({col_letter}{excel_r}): diff={diff_c} > LOCAL_TOL={LOCAL_TOL}"
                        )

        summary_snapshot, summary_cache_status = capture_summary_rows(ws_f, ws_v)
        non_target_cells_snapshot: dict[str, dict[str, Any]] = {}
        for r in range(1, ws_f.max_row + 1):
            for c in range(1, ws_f.max_column + 1):
                coord = ws_f.cell(r, c).coordinate
                if coord in formulas_220 or r in SUMMARY_ROWS:
                    continue
                cf = ws_f.cell(r, c)
                cv = ws_v.cell(r, c)
                non_target_cells_snapshot[coord] = {
                    "val_f": cf.value,
                    "val_v": cv.value,
                    "style": cell_style_dict(cf),
                }

        other_sheets_snapshot: dict[str, dict[str, dict[str, Any]]] = {}
        for s_name in EXPECTED_SHEETS:
            if s_name == TARGET_SHEET:
                continue
            other_sheets_snapshot[s_name] = capture_sheet_snapshot(wb_f[s_name], wb_v[s_name])

        xml_style_map = verify_xml_220_formulas_and_cache(
            xlsx_path,
            formulas_220,
            require_cached_v=False,
        )

        return PreFlightSnapshot(
            target_xlsx=xlsx_path,
            initial_sha256=initial_sha256,
            sheet_names=op_sheets,
            e0_ref=e0_ref,
            n0_ref=n0_ref,
            k_ref=k_ref,
            e0_val=e0_val,
            n0_val=n0_val,
            k_val=k_val,
            formulas_220=formulas_220,
            expected_cached_220=expected_cached_220,
            max_utm_diff_vs_pyproj=max_utm_diff,
            csv_max_diff=csv_max_diff,
            summary_snapshot=summary_snapshot,
            summary_cache_status=summary_cache_status,
            non_target_cells_snapshot=non_target_cells_snapshot,
            other_sheets_snapshot=other_sheets_snapshot,
            worksheet_xml_style_map=xml_style_map,
            extra_data={"overview_b10_b12_v": (ws_ov_v["B10"].value, ws_ov_v["B11"].value, ws_ov_v["B12"].value)},
        )

    except AuditAbortError:
        raise
    except Exception as exc:
        raise AuditAbortError(f"Unexpected error during preflight audit: {exc}") from exc
    finally:
        if wb_f is not None:
            wb_f.close()
        if wb_v is not None:
            wb_v.close()


def build_staging_xlsx_surgically(
    src_xlsx: Path,
    staging_xlsx: Path,
    snapshot: PreFlightSnapshot,
) -> str:
    verify_zip_integrity(src_xlsx)
    try:
        with zipfile.ZipFile(src_xlsx, "r") as zin:
            target_xml_path = resolve_sheet_xml_target(zin, TARGET_SHEET)
            orig_xml_text = zin.read(target_xml_path).decode("utf-8")
            patched_xml_text = patch_worksheet_xml_cached_values_surgical(
                orig_xml_text,
                snapshot.formulas_220,
                snapshot.expected_cached_220,
            )
            patched_xml_bytes = patched_xml_text.encode("utf-8")

            with zipfile.ZipFile(staging_xlsx, "w", compression=zipfile.ZIP_DEFLATED) as zout:
                for item in zin.infolist():
                    if item.filename == target_xml_path:
                        zout.writestr(item, patched_xml_bytes)
                    else:
                        zout.writestr(item, zin.read(item.filename))

        return sha256_file(staging_xlsx)
    except AuditAbortError:
        raise
    except (zipfile.BadZipFile, UnicodeDecodeError, OSError, KeyError) as exc:
        raise AuditAbortError(f"Failed building staging XLSX {staging_xlsx}: {exc}") from exc


def verify_xlsx_after_cache_injection(xlsx_path: Path, snapshot: PreFlightSnapshot) -> None:
    verify_zip_integrity(xlsx_path)
    post_xml_styles = verify_xml_220_formulas_and_cache(
        xlsx_path,
        snapshot.formulas_220,
        require_cached_v=True,
        expected_cached_values=snapshot.expected_cached_220,
    )

    if post_xml_styles != snapshot.worksheet_xml_style_map:
        raise AuditAbortError("XML cell style attributes ('s') changed on worksheet after cache injection.")

    wb_f = None
    wb_v = None
    try:
        wb_f = openpyxl.load_workbook(xlsx_path, data_only=False)
        wb_v = openpyxl.load_workbook(xlsx_path, data_only=True)

        if list(wb_f.sheetnames) != EXPECTED_SHEETS:
            raise AuditAbortError(
                f"Workbook sheets mismatch: got {list(wb_f.sheetnames)}, expected {EXPECTED_SHEETS}"
            )

        ws_f = wb_f[TARGET_SHEET]
        ws_v = wb_v[TARGET_SHEET]

        for coord, exp_formula in snapshot.formulas_220.items():
            actual_f = ws_f[coord].value
            if not isinstance(actual_f, str) or actual_f.strip() != exp_formula:
                raise AuditAbortError(
                    f"Formula check failed at {coord}: got {actual_f!r}, expected {exp_formula!r}"
                )
            cached_raw = ws_v[coord].value
            if isinstance(cached_raw, str) and cached_raw.startswith("#"):
                raise AuditAbortError(f"Formula error token at {coord}: {cached_raw!r}")
            cached_num = parse_float_strict(cached_raw, f"cached:{coord}")
            exp_num = snapshot.expected_cached_220[coord]
            if abs(cached_num - exp_num) > LOCAL_TOL:
                raise AuditAbortError(
                    f"Cached value out of tolerance at {coord}: got {cached_num}, expected {exp_num}"
                )

        post_summary, post_summary_cache = capture_summary_rows(ws_f, ws_v)
        for r_idx, orig_items in snapshot.summary_snapshot.items():
            cur_items = post_summary[r_idx]
            if len(orig_items) != len(cur_items):
                raise AuditAbortError(f"Summary row {r_idx} column count changed")
            for o_item, c_item in zip(orig_items, cur_items):
                if o_item["formula_or_val"] != c_item["formula_or_val"]:
                    raise AuditAbortError(
                        f"Summary row {r_idx} cell {o_item['coord']} modified: got {c_item['formula_or_val']!r}, expected {o_item['formula_or_val']!r}"
                    )
                if o_item["cached_val"] != c_item["cached_val"]:
                    raise AuditAbortError(
                        f"Summary row {r_idx} cell {o_item['coord']} cached value changed unexpectedly: got {c_item['cached_val']!r}, expected {o_item['cached_val']!r}"
                    )
                if o_item["style"] != c_item["style"]:
                    raise AuditAbortError(f"Summary row {r_idx} cell {o_item['coord']} style modified")
            if post_summary_cache[r_idx] != snapshot.summary_cache_status[r_idx]:
                raise AuditAbortError(f"Summary row {r_idx} cache status changed unexpectedly")

        for coord, orig_info in snapshot.non_target_cells_snapshot.items():
            cf = ws_f[coord]
            cv = ws_v[coord]
            if cf.value != orig_info["val_f"] or cv.value != orig_info["val_v"]:
                raise AuditAbortError(f"Non-target cell {coord} value changed unexpectedly")
            if cell_style_dict(cf) != orig_info["style"]:
                raise AuditAbortError(f"Non-target cell {coord} style changed unexpectedly")

        for s_name, orig_cells in snapshot.other_sheets_snapshot.items():
            cur_cells = capture_sheet_snapshot(wb_f[s_name], wb_v[s_name])
            if cur_cells.keys() != orig_cells.keys():
                raise AuditAbortError(f"Cell grid changed on sheet {s_name}")
            for coord, o_c in orig_cells.items():
                c_c = cur_cells[coord]
                if c_c["val_f"] != o_c["val_f"] or c_c["val_v"] != o_c["val_v"]:
                    raise AuditAbortError(f"Sheet {s_name} cell {coord} modified")
                if c_c["style"] != o_c["style"]:
                    raise AuditAbortError(f"Sheet {s_name} cell {coord} style modified")

    except AuditAbortError:
        raise
    except Exception as exc:
        raise AuditAbortError(f"Post-injection verification failed: {exc}") from exc
    finally:
        if wb_f is not None:
            wb_f.close()
        if wb_v is not None:
            wb_v.close()


def prepare_safe_backup(abs_xlsx: Path, abs_backup_dir: Path, expected_sha256: str) -> Path:
    try:
        abs_backup_dir.mkdir(parents=True, exist_ok=True)
    except OSError as exc:
        raise AuditAbortError(f"Cannot create backup directory {abs_backup_dir}: {exc}") from exc

    backup_file = abs_backup_dir / f"{abs_xlsx.stem}_backup_{expected_sha256}.xlsx"
    if backup_file.exists():
        existing_sha = sha256_file(backup_file)
        if existing_sha != expected_sha256:
            raise AuditAbortError(
                f"Existing backup file {backup_file} SHA-256={existing_sha} does not match expected original SHA-256={expected_sha256}; aborting without overwrite."
            )
        verify_zip_integrity(backup_file)
        return backup_file

    try:
        shutil.copy2(abs_xlsx, backup_file)
    except OSError as exc:
        raise AuditAbortError(f"Failed copying target XLSX to backup {backup_file}: {exc}") from exc

    copied_sha = sha256_file(backup_file)
    if copied_sha != expected_sha256:
        raise AuditAbortError(
            f"Backup verification SHA-256 mismatch: backup={copied_sha} != expected={expected_sha256}"
        )
    verify_zip_integrity(backup_file)
    return backup_file


def rollback_from_backup(backup_file: Path, abs_xlsx: Path, expected_sha256: str) -> None:
    rollback_tmp: Path | None = None
    try:
        if not backup_file.is_file():
            raise AuditAbortError(f"Rollback failed: backup file missing at {backup_file}")
        bak_sha = sha256_file(backup_file)
        if bak_sha != expected_sha256:
            raise AuditAbortError(
                f"Rollback refused: backup SHA-256={bak_sha} != expected original SHA-256={expected_sha256}"
            )
        verify_zip_integrity(backup_file)
        rollback_tmp = abs_xlsx.parent / f".{abs_xlsx.name}.rollback.{os.getpid()}.tmp"
        shutil.copy2(backup_file, rollback_tmp)
        os.replace(str(rollback_tmp), str(abs_xlsx))
        rollback_tmp = None
        restored_sha = sha256_file(abs_xlsx)
        if restored_sha != expected_sha256:
            raise AuditAbortError(
                f"Rollback SHA-256 mismatch after restore: got {restored_sha}, expected {expected_sha256}"
            )
        verify_zip_integrity(abs_xlsx)
    except AuditAbortError:
        raise
    except (OSError, shutil.Error) as exc:
        raise AuditAbortError(f"Rollback file/OS error: {exc}") from exc
    finally:
        cleanup_file_quietly(rollback_tmp)


def cleanup_file_quietly(path: Path | None) -> None:
    if path is not None and path.exists():
        try:
            path.unlink()
        except OSError:
            pass


def _print_summary_cache_report(summary_cache_status: dict[int, SummaryCacheStatus]) -> None:
    print("Summary rows (58-60) cache status (NOT modified by this tool):")
    for r_idx in SUMMARY_ROWS:
        st = summary_cache_status[r_idx]
        print(
            f"  Row {r_idx}: formula/val cells={st.cells_with_formula_or_val}, "
            f"cached={st.cells_with_cached_val}, missing_or_stale_cached={st.cells_missing_cached_val}"
        )


def main() -> int:
    parser = argparse.ArgumentParser(
        description="Safe surgical XML formula-cache populator for Usivka3D_coordinates_v2.xlsx"
    )
    parser.add_argument("--xlsx", type=Path, required=True, help="Explicit absolute path to target XLSX")
    parser.add_argument("--csv", type=Path, default=None, help="Explicit absolute path to CSV for cross-check")
    parser.add_argument(
        "--backup-dir",
        type=Path,
        default=None,
        help="Explicit absolute backup directory outside target XLSX dir and outside Unity/Assets (required for --apply)",
    )
    mode_group = parser.add_mutually_exclusive_group(required=True)
    mode_group.add_argument("--dry-run", action="store_true", help="Audit and calculate only; zero disk writes")
    mode_group.add_argument("--apply", action="store_true", help="Backup externally, stage, verify, replace, and verify post-replace")
    args = parser.parse_args()

    staging_path: Path | None = None
    backup_file: Path | None = None
    replaced_target = False
    initial_sha: str | None = None
    abs_xlsx: Path | None = None

    try:
        abs_xlsx, abs_backup, abs_csv = validate_paths_strict(
            xlsx_arg=args.xlsx,
            backup_dir_arg=args.backup_dir,
            csv_arg=args.csv,
            require_backup_dir=args.apply,
        )

        snapshot = preflight_audit_and_calculate(abs_xlsx, abs_csv)
        initial_sha = snapshot.initial_sha256

        print("=== CACHE_XLSX_FORMULAS AUDIT SUMMARY ===")
        print(f"Mode             : {'--dry-run' if args.dry_run else '--apply'}")
        print(f"Target XLSX      : {abs_xlsx}")
        print(f"Initial SHA-256  : {initial_sha}")
        print(f"Worksheets       : {snapshot.sheet_names}")
        print(f"Params           : {snapshot.e0_ref}={snapshot.e0_val}, {snapshot.n0_ref}={snapshot.n0_val}, {snapshot.k_ref}={snapshot.k_val}")
        print(f"Formulas checked : {len(snapshot.formulas_220)}/{EXPECTED_FORMULA_CELLS} (I2:L56)")
        print(f"Max UTM diff     : {snapshot.max_utm_diff_vs_pyproj:.3e} m (tol={UTM_TOL} m)")
        if snapshot.csv_max_diff is not None:
            print(f"Max diff vs CSV  : {snapshot.csv_max_diff:.3e} m (tol={LOCAL_TOL} m)")
        _print_summary_cache_report(snapshot.summary_cache_status)
        print("Scope notice     : Only I2:L56 cache values on Coordinates_All_Vertices are updated; summary rows 58-60 and other sheets are NOT guaranteed refreshed.")
        print("Cache method     : Surgical XML (<v>) cache population; NOT native Microsoft Excel or LibreOffice calculation.")

        if args.dry_run:
            print("Result           : DRY-RUN PASSED (no files created, modified, or deleted).")
            return 0

        assert abs_backup is not None
        backup_file = prepare_safe_backup(abs_xlsx, abs_backup, initial_sha)

        # Re-verify target XLSX SHA-256 after backup creation
        post_backup_sha = sha256_file(abs_xlsx)
        if post_backup_sha != initial_sha:
            raise AuditAbortError(
                f"Target XLSX changed after backup creation: current={post_backup_sha} != initial={initial_sha}"
            )

        # Create staging file in the SAME directory as target XLSX for atomic os.replace()
        staging_path = abs_xlsx.parent / f".{abs_xlsx.stem}.staging.{os.getpid()}.xlsx"
        staging_sha = build_staging_xlsx_surgically(abs_xlsx, staging_path, snapshot)
        verify_xlsx_after_cache_injection(staging_path, snapshot)

        # Re-verify target XLSX SHA-256 immediately before atomic replacement
        pre_replace_sha = sha256_file(abs_xlsx)
        if pre_replace_sha != initial_sha:
            raise AuditAbortError(
                f"Target XLSX modified before atomic replacement (cache from prior version rejected): current={pre_replace_sha} != initial={initial_sha}"
            )

        try:
            os.replace(str(staging_path), str(abs_xlsx))
            replaced_target = True
        except OSError as exc:
            raise AuditAbortError(f"Atomic os.replace() failed: {exc}") from exc

        staging_path = None

        # Post-replace verification: SHA-256 against staging SHA-256 + full ZIP/sheets/formulas/cached values/styles check
        final_sha = sha256_file(abs_xlsx)
        if final_sha != staging_sha:
            raise AuditAbortError(
                f"Post-replace SHA-256 mismatch: final={final_sha} != verified_staging={staging_sha}"
            )
        verify_xlsx_after_cache_injection(abs_xlsx, snapshot)

        print(f"Backup file      : {backup_file} (SHA-256={initial_sha})")
        print(f"Final XLSX SHA256: {final_sha}")
        print("Result           : APPLY PASSED (I2:L56 XML cache populated; summary rows 58-60 untouched; NOT native Excel/LibreOffice calculation).")
        return 0

    except AuditAbortError as exc:
        cleanup_file_quietly(staging_path)
        if replaced_target and backup_file is not None and abs_xlsx is not None and initial_sha is not None:
            try:
                rollback_from_backup(backup_file, abs_xlsx, initial_sha)
                print(f"ABORTED & ROLLED BACK (SHA-256 & ZIP VERIFIED): {exc}", file=sys.stderr)
            except AuditAbortError as rb_exc:
                print(f"ABORTED & ROLLBACK FAILED: {exc} | Rollback error: {rb_exc}", file=sys.stderr)
        else:
            print(f"ABORTED (NO SUCCESS): {exc}", file=sys.stderr)
        return 2
    except Exception as exc:
        cleanup_file_quietly(staging_path)
        if replaced_target and backup_file is not None and abs_xlsx is not None and initial_sha is not None:
            try:
                rollback_from_backup(backup_file, abs_xlsx, initial_sha)
                print(f"ABORTED UNEXPECTED ERROR & ROLLED BACK (SHA-256 & ZIP VERIFIED): {exc}", file=sys.stderr)
            except AuditAbortError as rb_exc:
                print(f"ABORTED UNEXPECTED ERROR & ROLLBACK FAILED: {exc} | Rollback error: {rb_exc}", file=sys.stderr)
        else:
            print(f"ABORTED UNEXPECTED ERROR (NO SUCCESS): {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    raise SystemExit(main())
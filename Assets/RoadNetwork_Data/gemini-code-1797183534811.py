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

        if len(v_pairs) == 1:
            new_inner = v_pair_pattern.sub(v_replacement, inner_xml, count=1)
        elif len(v_selfs) == 1:
            new_inner = v_self_pattern.sub(v_replacement, inner_xml, count=1)
        else:
            f_end_pos = f_matches[0].end()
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
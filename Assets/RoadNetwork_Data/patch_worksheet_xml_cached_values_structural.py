def decode_strict_utf8_xml(raw_bytes: bytes, label: str = "XML") -> str:
    if not isinstance(raw_bytes, (bytes, bytearray)):
        raise AuditAbortError(f"{label} must be bytes, got {type(raw_bytes).__name__}")
    b = bytes(raw_bytes)
    head = b[:512]
    m_decl = re.match(rb"^\s*<\?xml\b([^\?>]*)\?>", head)
    if m_decl:
        m_enc = re.search(rb"""\bencoding\s*=\s*(?:"([^"]*)"|'([^']*)')""", m_decl.group(1))
        if m_enc:
            enc_val = (m_enc.group(1) if m_enc.group(1) is not None else m_enc.group(2)).decode("latin-1").strip().lower()
            if enc_val not in ("utf-8", "utf8"):
                raise AuditAbortError(
                    f"Unsupported XML declaration encoding {enc_val!r} in {label}; only UTF-8 is supported"
                )
    try:
        return b.decode("utf-8", errors="strict")
    except UnicodeDecodeError as exc:
        raise AuditAbortError(f"Invalid UTF-8 bytes in {label}: {exc}") from exc


def _split_expat_name(expat_name: str) -> tuple[str | None, str]:
    if NS_SEP in expat_name:
        u, l = expat_name.split(NS_SEP, 1)
        return (u or None), l
    return None, expat_name


def _split_qname(tag: str) -> tuple[str | None, str]:
    if tag.startswith("{"):
        u, l = tag[1:].split("}", 1)
        return u, l
    return None, tag


def _find_exact_open_tag_span(
    xml_bytes: bytes,
    start_b: int,
    expected_local: str,
    expected_ns: str | None,
    active_bindings: dict[str | None, str],
) -> tuple[int, int]:
    """
    Requires `start_b` (Expat `CurrentByteIndex` in `StartElementHandler`) to point
    directly to `<` of the opening tag without backward scanning, verifies the opening
    tag's QName/namespace against `active_bindings`, and finds the closing `>` honoring quotes.
    """
    n = len(xml_bytes)
    if start_b < 0 or start_b >= n:
        raise AuditAbortError(f"Opening tag byte offset {start_b} out of bounds [0:{n})")
    if xml_bytes[start_b : start_b + 1] != b"<":
        raise AuditAbortError(
            f"Expected '<' at exact Expat start offset {start_b}, got {xml_bytes[start_b : start_b + 8]!r}"
        )

    quote: int | None = None
    idx = start_b + 1
    open_end_b: int | None = None
    while idx < n:
        b = xml_bytes[idx]
        if quote is not None:
            if b == quote:
                quote = None
        else:
            if b in (ord('"'), ord("'")):
                quote = b
            elif b == ord(">"):
                open_end_b = idx + 1
                break
        idx += 1

    if open_end_b is None:
        raise AuditAbortError(f"Unterminated opening tag starting at byte {start_b}")

    inner_tag = xml_bytes[start_b + 1 : open_end_b - 1]
    if inner_tag.endswith(b"/"):
        inner_tag = inner_tag[:-1]

    # Extract tag name before first whitespace
    m_name = re.match(rb"^\s*([^\s/]+)", inner_tag)
    if not m_name:
        raise AuditAbortError(f"Missing element QName in opening tag at byte {start_b}")
    raw_qname = decode_strict_utf8_xml(m_name.group(1), "opening_qname").strip()
    if ":" in raw_qname:
        op_pfx, op_local = raw_qname.split(":", 1)
        open_pfx: str | None = op_pfx.strip()
        open_local = op_local.strip()
    else:
        open_pfx = None
        open_local = raw_qname

    if open_local != expected_local:
        raise AuditAbortError(
            f"Opening tag local name {open_local!r} != expected {expected_local!r} at byte {start_b}"
        )
    resolved_open_ns = active_bindings.get(open_pfx)
    if resolved_open_ns != expected_ns:
        raise AuditAbortError(
            f"Opening tag namespace mismatch for <{raw_qname}> at byte {start_b}: "
            f"resolved={resolved_open_ns!r}, expected={expected_ns!r}"
        )

    return start_b, open_end_b


def _resolve_exact_closing_tag_span(
    xml_bytes: bytes,
    start_b: int,
    open_end_b: int,
    expat_end_b: int,
    expected_local: str,
    expected_ns: str | None,
    active_bindings: dict[str | None, str],
    min_child_end_b: int,
) -> tuple[int, int]:
    """
    Determines exact `(close_start_b, end_b)` directly from Expat's `CurrentByteIndex`
    in `EndElementHandler` without searching arbitrary `</` forward or backward.
    """
    n = len(xml_bytes)
    if not (0 <= start_b < open_end_b <= n):
        raise AuditAbortError(f"Invalid start/open_end bounds [{start_b}:{open_end_b}] for <{expected_local}>")
    if min_child_end_b < open_end_b or min_child_end_b > n:
        raise AuditAbortError(f"Invalid min_child_end_b={min_child_end_b} for <{expected_local}>")

    is_self_closing = open_end_b >= 2 and xml_bytes[open_end_b - 2 : open_end_b] == b"/>"
    if is_self_closing:
        if expat_end_b != open_end_b:
            raise AuditAbortError(
                f"Self-closing <{expected_local}> Expat end offset {expat_end_b} != open_end_b {open_end_b}"
            )
        if min_child_end_b > open_end_b:
            raise AuditAbortError(f"Self-closing <{expected_local}> cannot have child content")
        return open_end_b, open_end_b

    if expat_end_b < 0 or expat_end_b + 2 > n:
        raise AuditAbortError(f"Expat end offset {expat_end_b} out of bounds for <{expected_local}>")
    if expat_end_b < min_child_end_b:
        raise AuditAbortError(
            f"Expat closing offset {expat_end_b} for <{expected_local}> precedes child end {min_child_end_b}"
        )
    if xml_bytes[expat_end_b : expat_end_b + 2] != b"</":
        raise AuditAbortError(
            f"Expat CurrentByteIndex={expat_end_b} does not point to '</' for <{expected_local}>; "
            f"found {xml_bytes[expat_end_b : expat_end_b + 10]!r}"
        )

    close_start_b = expat_end_b
    gt_idx = xml_bytes.find(b">", close_start_b + 2)
    if gt_idx == -1:
        raise AuditAbortError(f"Unterminated closing tag at byte {close_start_b} for <{expected_local}>")

    end_b = gt_idx + 1
    raw_qname = decode_strict_utf8_xml(xml_bytes[close_start_b + 2 : gt_idx], "closing_qname").strip()
    if ":" in raw_qname:
        cpfx, clocal = raw_qname.split(":", 1)
        close_pfx: str | None = cpfx.strip()
        close_local = clocal.strip()
    else:
        close_pfx = None
        close_local = raw_qname

    if close_local != expected_local:
        raise AuditAbortError(f"Closing tag local {close_local!r} != expected {expected_local!r}")
    resolved_ns = active_bindings.get(close_pfx)
    if resolved_ns != expected_ns:
        raise AuditAbortError(
            f"Closing tag namespace mismatch for </{raw_qname}>: resolved={resolved_ns!r}, expected={expected_ns!r}"
        )

    return close_start_b, end_b


def _bindings_from_ns_stack(ns_stack: list[tuple[str | None, str, int]]) -> dict[str | None, str]:
    effective: dict[str | None, str] = {}
    for pfx, uri, _uid in ns_stack:
        effective[pfx] = uri
    return effective


def _select_main_ns_prefix(bindings: dict[str | None, str], ctx: str) -> str | None:
    active_main = [pfx for pfx, uri in bindings.items() if uri == MAIN_NS]
    if not active_main:
        raise AuditAbortError(f"MAIN_NS is not active or is shadowed at {ctx}")
    named = [p for p in active_main if p is not None]
    return named[-1] if named else None


def patch_worksheet_xml_cached_values_structural(raw_xml_text: str, expected_formulas, cached_values_by_coord) -> str:
    """
    XML-aware structural patcher using `xml.parsers.expat` (`namespace_separator=NS_SEP`).
    Each namespace declaration gets a unique `decl_id` and is recorded on the owning element's
    `owned_decl_ids` list:
    - `on_start_ns()` appends `(prefix, uri, decl_id)` to `pending_ns` and registers `decl_id`.
    - `on_start_el()` attaches `pending_ns` to `rec["owned_decl_ids"]` and pushes onto `ns_stack`.
    - `on_end_ns(prefix)` removes ONLY the innermost binding whose `decl_id` belongs to the
      currently closing top-of-stack element (or pending unconsumed declarations), never a parent's binding.
    - `on_end_el()` resolves the exact closing span from `CurrentByteIndex`, pops `rec`, and removes
      only bindings in `rec["owned_decl_ids"]` if any remained unpopped.
    """
    if set(expected_formulas.keys()) != set(cached_values_by_coord.keys()):
        raise AuditAbortError("Key mismatch between expected_formulas and cached_values_by_coord")
    if len(expected_formulas) != EXPECTED_FORMULA_CELLS:
        raise AuditAbortError(f"Expected {EXPECTED_FORMULA_CELLS} formulas, got {len(expected_formulas)}")

    xml_bytes = raw_xml_text.encode("utf-8", errors="strict")
    decoded = decode_strict_utf8_xml(xml_bytes, "worksheet_xml")
    if decoded != raw_xml_text:
        raise AuditAbortError("Non-canonical UTF-8 round-trip in worksheet XML")
    n_bytes = len(xml_bytes)

    parser = expat.ParserCreate(namespace_separator=NS_SEP)

    # ns_stack items: (prefix, uri, decl_id, owner_uid)
    ns_stack: list[tuple[str | None, str, int, int]] = []
    # pending_ns items: (prefix, uri, decl_id)
    pending_ns: list[tuple[str | None, str, int]] = []
    elem_stack: list[dict[str, Any]] = []
    all_records: list[dict[str, Any]] = []
    target_cells: dict[str, list[dict[str, Any]]] = {k: [] for k in expected_formulas}
    next_uid = 0
    next_decl_id = 0
    last_closed_uid: list[int | None] = [None]
    popped_decl_ids: set[int] = set()

    def on_start_ns(prefix: str | None, uri: str | None) -> None:
        nonlocal next_decl_id
        next_decl_id += 1
        pending_ns.append((prefix, uri or "", next_decl_id))

    def on_end_ns(prefix: str | None) -> None:
        still_open_uids = {el["uid"] for el in elem_stack}
        target_owner = last_closed_uid[0]
        for idx in range(len(ns_stack) - 1, -1, -1):
            pfx, _uri, did, owner_uid = ns_stack[idx]
            if (
                pfx == prefix
                and did not in popped_decl_ids
                and owner_uid not in still_open_uids
                and (target_owner is None or owner_uid == target_owner)
            ):
                popped_decl_ids.add(did)
                ns_stack.pop(idx)
                return

    def on_start_el(name: str, attrs: dict[str, str]) -> None:
        nonlocal next_uid
        next_uid += 1
        uid = next_uid
        ns, loc = _split_expat_name(name)

        pre_bindings = _bindings_from_ns_stack(
            [(p, u, d) for p, u, d, _ou in ns_stack]
        )
        owned_decl_ids: list[int] = []
        for pfx, uri, did in pending_ns:
            ns_stack.append((pfx, uri, did, uid))
            owned_decl_ids.append(did)
        pending_ns.clear()

        bindings_here = _bindings_from_ns_stack(
            [(p, u, d) for p, u, d, _ou in ns_stack]
        )
        start_b, open_end_b = _find_exact_open_tag_span(
            xml_bytes=xml_bytes,
            start_b=parser.CurrentByteIndex,
            expected_local=loc,
            expected_ns=ns,
            active_bindings=bindings_here,
        )
        scoped_pfx = (
            _select_main_ns_prefix(bindings_here, f"<{loc}>@{start_b}")
            if ns == MAIN_NS
            else None
        )

        rec: dict[str, Any] = {
            "uid": uid,
            "ns": ns,
            "local": loc,
            "start_b": start_b,
            "open_end_b": open_end_b,
            "close_start_b": None,
            "end_b": None,
            "attrs": dict(attrs),
            "children": [],
            "text_chunks": [],
            "owned_decl_ids": owned_decl_ids,
            "scoped_pfx": scoped_pfx,
            "bindings_at_open": bindings_here,
            "pre_bindings": pre_bindings,
        }
        elem_stack.append(rec)
        all_records.append(rec)

    def on_char(d: str) -> None:
        if elem_stack:
            elem_stack[-1]["text_chunks"].append(d)

    def on_end_el(name: str) -> None:
        if not elem_stack:
            raise AuditAbortError("Empty element stack on EndElementHandler")
        rec = elem_stack.pop()
        ns, loc = _split_expat_name(name)
        if rec["ns"] != ns or rec["local"] != loc:
            raise AuditAbortError("Element QName mismatch on close")

        bindings_here = _bindings_from_ns_stack(
            [(p, u, d) for p, u, d, _ou in ns_stack]
        )
        min_child_end = max([ch["end_b"] for ch in rec["children"]], default=rec["open_end_b"])
        close_start_b, end_b = _resolve_exact_closing_tag_span(
            xml_bytes=xml_bytes,
            start_b=rec["start_b"],
            open_end_b=rec["open_end_b"],
            expat_end_b=parser.CurrentByteIndex,
            expected_local=loc,
            expected_ns=ns,
            active_bindings=bindings_here,
            min_child_end_b=min_child_end,
        )

        last_closed_uid[0] = rec["uid"]
        owned_set = set(rec["owned_decl_ids"])
        if owned_set:
            popped_decl_ids.update(owned_set)
            ns_stack[:] = [item for item in ns_stack if item[2] not in owned_set]

        if not (0 <= rec["start_b"] < rec["open_end_b"] <= close_start_b <= end_b <= n_bytes):
            raise AuditAbortError("Invalid element byte bounds")

        rec["close_start_b"] = close_start_b
        rec["end_b"] = end_b

        if elem_stack:
            parent = elem_stack[-1]
            if not (parent["open_end_b"] <= rec["start_b"] and rec["end_b"] <= n_bytes):
                raise AuditAbortError("Child bounds exceed parent")
            parent["children"].append(rec)

        if loc == "c" and ns == MAIN_NS:
            r = rec["attrs"].get("r")
            if r in target_cells:
                target_cells[r].append(rec)

    parser.StartNamespaceDeclHandler = on_start_ns
    parser.EndNamespaceDeclHandler = on_end_ns
    parser.StartElementHandler = on_start_el
    parser.EndElementHandler = on_end_el
    parser.CharacterDataHandler = on_char
    parser.CommentHandler = lambda _d: None
    parser.StartCdataSectionHandler = lambda: None
    parser.EndCdataSectionHandler = lambda: None
    parser.ProcessingInstructionHandler = lambda _t, _d: None

    try:
        parser.Parse(xml_bytes, True)
    except expat.ExpatError as exc:
        raise AuditAbortError(f"Expat XML parse error: {exc}") from exc

    if elem_stack:
        raise AuditAbortError("Unclosed XML elements remained after Expat parse")

    for rec in all_records:
        s_b, o_b, cs_b, e_b = rec["start_b"], rec["open_end_b"], rec["close_start_b"], rec["end_b"]
        if not (isinstance(s_b, int) and isinstance(o_b, int) and isinstance(cs_b, int) and isinstance(e_b, int)):
            raise AuditAbortError("Missing integer bounds")
        if not (0 <= s_b < o_b <= cs_b <= e_b <= n_bytes):
            raise AuditAbortError("Element bounds out of XML range")
        prev_c_end = o_b
        for ch in rec["children"]:
            if not (o_b <= ch["start_b"] < ch["end_b"] <= cs_b):
                raise AuditAbortError("Child element outside parent interior")
            if ch["start_b"] < prev_c_end:
                raise AuditAbortError("Overlapping child elements")
            prev_c_end = ch["end_b"]

    repls: list[tuple[int, int, bytes]] = []
    for coord, exp_f in expected_formulas.items():
        c_list = target_cells.get(coord, [])
        if len(c_list) != 1:
            raise AuditAbortError(f"Expected strictly 1 <c> at {coord}, got {len(c_list)}")
        c_rec = c_list[0]
        if c_rec["ns"] != MAIN_NS:
            raise AuditAbortError(f"Target cell {coord} has non-MAIN_NS namespace {c_rec['ns']!r}")
        if c_rec["attrs"].get("t") not in (None, "n"):
            raise AuditAbortError(f"Disallowed cell type t={c_rec['attrs'].get('t')!r} at {coord}")

        def _has_nested_c(node: dict[str, Any]) -> bool:
            for ch in node["children"]:
                if ch["local"] == "c" or _has_nested_c(ch):
                    return True
            return False

        if _has_nested_c(c_rec):
            raise AuditAbortError(f"Nested <c> inside {coord}")

        f_list = [ch for ch in c_rec["children"] if ch["local"] == "f"]
        v_list = [ch for ch in c_rec["children"] if ch["local"] == "v"]
        other_list = [ch for ch in c_rec["children"] if ch["local"] not in ("f", "v")]
        if other_list:
            raise AuditAbortError(f"Ambiguous child elements at {coord}: {[o['local'] for o in other_list]}")
        if len(f_list) != 1:
            raise AuditAbortError(f"Expected strictly 1 <f> at {coord}, got {len(f_list)}")
        if len(v_list) > 1:
            raise AuditAbortError(f"Multiple <v> elements at {coord}")

        f_rec = f_list[0]
        if f_rec["ns"] != MAIN_NS:
            raise AuditAbortError(f"Formula <f> ns mismatch at {coord}")
        if f_rec["children"]:
            raise AuditAbortError(f"Nested child elements inside <f> at {coord} are not supported")
        if f_rec["attrs"]:
            raise AuditAbortError(f"Unexpected attributes on <f> at {coord}: {f_rec['attrs']}")

        f_txt = "".join(f_rec["text_chunks"]).strip()
        if not f_txt.startswith("="):
            f_txt = "=" + f_txt
        if f_txt != exp_f:
            raise AuditAbortError(f"Formula mismatch at {coord}: got {f_txt!r}, expected {exp_f!r}")

        val_txt = repr(float(parse_float_strict(cached_values_by_coord[coord], coord)))
        pfx = c_rec["scoped_pfx"]
        if pfx is not None and c_rec["bindings_at_open"].get(pfx) != MAIN_NS:
            raise AuditAbortError(f"Prefix {pfx!r} shadowed at {coord}")
        if pfx is None and c_rec["bindings_at_open"].get(None) != MAIN_NS:
            raise AuditAbortError(f"Default ns shadowed at {coord}")

        v_tag = f"<{pfx}:v>{val_txt}</{pfx}:v>" if pfx else f"<v>{val_txt}</v>"
        v_bytes = v_tag.encode("utf-8", errors="strict")

        if v_list:
            v_rec = v_list[0]
            if v_rec["ns"] != MAIN_NS:
                raise AuditAbortError(f"Existing <v> ns mismatch at {coord}")
            if v_rec["children"]:
                raise AuditAbortError(f"Nested child elements inside existing <v> at {coord} are not supported")
            if v_rec["attrs"]:
                raise AuditAbortError(f"Unexpected attributes on existing <v> at {coord}: {v_rec['attrs']}")
            repls.append((v_rec["start_b"], v_rec["end_b"], v_bytes))
        else:
            ins_pos = f_rec["end_b"]
            assert isinstance(ins_pos, int)
            repls.append((ins_pos, ins_pos, v_bytes))

    if len(repls) != EXPECTED_FORMULA_CELLS:
        raise AuditAbortError(f"Expected {EXPECTED_FORMULA_CELLS} replacements, got {len(repls)}")

    sorted_repls = sorted(repls, key=lambda item: (item[0], item[1]))
    prev_end = 0
    for s, e, _ in sorted_repls:
        if not (0 <= s <= e <= n_bytes):
            raise AuditAbortError("Replacement span out of bounds")
        if s < prev_end:
            raise AuditAbortError("Overlapping byte replacement ranges detected")
        prev_end = e

    parts: list[bytes] = []
    cursor = n_bytes
    for s, e, rb in reversed(sorted_repls):
        parts.append(xml_bytes[e:cursor])
        parts.append(rb)
        cursor = s
    parts.append(xml_bytes[:cursor])
    parts.reverse()
    out = decode_strict_utf8_xml(b"".join(parts), "patched_worksheet_xml")
    ET.fromstring(out)
    return out
"""Surgical MiniWord tagging helpers that preserve OOXML markup.

ElementTree.tostring() strips Word namespaces / drawings / VML shapes and is
what caused Word "repair" dialogs and missing logos/signature/bank images.
These helpers edit only <w:t> text nodes inside the original XML bytes.

Matches never start on empty <w:t> runs and never cross </w:tc> / </w:tr>
boundaries — otherwise a cleared trailing run from a previous replacement
(e.g. odometer) would swallow the next cell's value (door → "5165165 KM3").
"""
from __future__ import annotations

import re
from dataclasses import dataclass


_WT_RE = re.compile(
    r"(<w:t(?:\s[^>]*)?>)(.*?)(</w:t>)",
    re.DOTALL,
)


@dataclass
class _WtMatch:
    start: int
    end: int
    open_tag: str
    text: str
    close_tag: str


def _find_wt(xml: str) -> list[_WtMatch]:
    out: list[_WtMatch] = []
    for m in _WT_RE.finditer(xml):
        out.append(
            _WtMatch(
                start=m.start(),
                end=m.end(),
                open_tag=m.group(1),
                text=m.group(2),
                close_tag=m.group(3),
            )
        )
    return out


def _escape(text: str) -> str:
    return (
        text.replace("&", "&amp;")
        .replace("<", "&lt;")
        .replace(">", "&gt;")
    )


def _with_preserve(open_tag: str, text: str) -> str:
    """Ensure xml:space=preserve when leading/trailing whitespace matters."""
    if text[:1].isspace() or text[-1:].isspace():
        if "xml:space" not in open_tag:
            open_tag = open_tag[:-1] + ' xml:space="preserve">'
    return open_tag


def _crosses_cell_boundary(xml: str, left: _WtMatch, right: _WtMatch) -> bool:
    """True when joining these two runs would cross a table cell/row boundary."""
    between = xml[left.end : right.start]
    return "</w:tc>" in between or "</w:tr>" in between or "<w:tc" in between


def replace_text(xml: str, old: str, new: str, *, count: int = 1) -> tuple[str, int]:
    """Replace plain text that may be split across adjacent <w:t> runs.

    Finds sequences of <w:t> whose concatenated text equals ``old`` (exact),
    writes ``new`` into the first run, and clears the following runs in the
    match. Does not touch drawings, namespaces, or non-text markup.
    """
    if not old:
        raise ValueError("old text must be non-empty")
    if count < 1:
        raise ValueError("count must be >= 1")

    replaced = 0
    while replaced < count:
        wts = _find_wt(xml)
        texts = [w.text for w in wts]
        found: tuple[int, int] | None = None
        for i in range(len(texts)):
            # Never start on an empty run — those are leftovers from earlier
            # multi-run replacements and would pull the next cell's value in.
            if texts[i] == "":
                continue
            acc = ""
            for j in range(i, len(texts)):
                if j > i and _crosses_cell_boundary(xml, wts[j - 1], wts[j]):
                    break
                acc += texts[j]
                if acc == old:
                    found = (i, j)
                    break
                if not old.startswith(acc):
                    break
            if found:
                break

        if found is None:
            break

        i, j = found
        pieces: list[str] = []
        cursor = 0
        for idx, wt in enumerate(wts):
            pieces.append(xml[cursor : wt.start])
            if idx == i:
                open_tag = _with_preserve(wt.open_tag, new)
                pieces.append(f"{open_tag}{_escape(new)}{wt.close_tag}")
            elif i < idx <= j:
                pieces.append(f"{wt.open_tag}{wt.close_tag}")
            else:
                pieces.append(xml[wt.start : wt.end])
            cursor = wt.end
        pieces.append(xml[cursor:])
        xml = "".join(pieces)
        replaced += 1

    return xml, replaced


def replace_all(xml: str, mapping: list[tuple[str, str, int]]) -> str:
    """Apply (old, new, count) replacements in order. Raises if any miss."""
    missing: list[str] = []
    for old, new, count in mapping:
        xml, n = replace_text(xml, old, new, count=count)
        if n < count:
            missing.append(f"{old!r} -> {new!r} (wanted {count}, got {n})")
    if missing:
        raise SystemExit("Failed replacements:\n  " + "\n  ".join(missing))
    return xml


def assert_contains(xml: str, required: list[str]) -> None:
    missing = [t for t in required if t not in xml]
    if missing:
        raise SystemExit(f"Missing required tags/fragments: {missing}")

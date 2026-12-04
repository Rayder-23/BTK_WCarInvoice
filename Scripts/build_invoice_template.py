"""Build MiniWord DefaultInvoiceTemplate.docx from a filled MDK invoice sample.

Preserves the original OOXML (logos, signature/bank images, namespaces).
Do NOT re-serialize document.xml with ElementTree — that strips drawings/VML
and triggers Word repair dialogs.
"""
from __future__ import annotations

import os
import shutil
import sys
import zipfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from docx_tag_replace import assert_contains, replace_all  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "Samples", "Invoices", "VM4-033002-INV-COR.docx")
OUT = os.path.join(ROOT, "CarInvoice.Desktop", "Templates", "DefaultInvoiceTemplate.docx")


def main() -> None:
    if not os.path.isfile(SRC):
        raise SystemExit(f"Missing sample invoice: {SRC}")

    with zipfile.ZipFile(SRC) as zin:
        xml = zin.read("word/document.xml").decode("utf-8")

    # Sample values → MiniWord tags. count=2 where customer/consignee share text.
    # Fragmented runs (e.g. date 09-NOV-26, odometer 114000 KM, totals) are
    # handled by docx_tag_replace.replace_text across adjacent <w:t> nodes.
    mapping: list[tuple[str, str, int]] = [
        ("761644", "{{InvoiceNo}}", 1),
        ("09-NOV-26", "{{InvoiceDate}}", 1),
        ("KINGSTON", "{{Port}}", 1),
        ("JAMAICA", "{{Country}}", 1),
        ("SAVVY AUTO", "{{CustomerName}}", 1),
        ("SAVVY AUTO", "{{ConsigneeName}}", 1),
        # Address w:t runs include a whitespace-only run between the two lines.
        ("LOT 37 MINERAL HEIGHTS, MAY PEN, CLARENDON, JAMAICA.", "{{CustomerAddress}}", 1),
        ("LOT 37 MINERAL HEIGHTS, MAY PEN, CLARENDON, JAMAICA.", "{{ConsigneeAddress}}", 1),
        ("355143", "{{StockNo}}", 1),
        ("HONDA – VEZEL", "{{Maker}}", 1),
        ("RU3-1115610", "{{Chassis}}", 1),
        ("1500", "{{CC}}", 1),
        ("WHITE", "{{Color}}", 1),
        ("2016", "{{Year}}", 1),
        ("114000 KM", "{{Odometer}}", 1),
        # Door then Seat — both sample value "5"
        ("5", "{{Door}}", 1),
        ("5", "{{Seat}}", 1),
        ("USED", "{{Condition}}", 1),
        ("RHD", "{{Steering}}", 1),
        ("-", "{{EngineNo}}", 1),
        ("S/WAGON", "{{Body}}", 1),
        ("PETROL(Hybrid)", "{{Fuel}}", 1),
        ("1315 KG", "{{UnladenWeight}}", 1),
        ("6,500", "{{CandF}}", 1),
        # Keep TOTAL run structure for underline alignment.
        # "$" becomes {{MoneyPrefix}} (currency-aware: $, Rs, €, …).
        ("USD", "{{Currency}}", 1),
        ("$", "{{MoneyPrefix}}", 1),
        ("6,500", "{{TotalAmount}}", 1),
    ]

    xml = replace_all(xml, mapping)

    assert_contains(
        xml,
        [
            "{{InvoiceNo}}",
            "{{InvoiceDate}}",
            "{{Port}}",
            "{{Country}}",
            "{{CustomerName}}",
            "{{CustomerAddress}}",
            "{{ConsigneeName}}",
            "{{ConsigneeAddress}}",
            "{{StockNo}}",
            "{{Maker}}",
            "{{Chassis}}",
            "{{CC}}",
            "{{Color}}",
            "{{Year}}",
            "{{Odometer}}",
            "{{Door}}",
            "{{Condition}}",
            "{{Steering}}",
            "{{EngineNo}}",
            "{{Seat}}",
            "{{Body}}",
            "{{Fuel}}",
            "{{UnladenWeight}}",
            "{{CandF}}",
            "{{Currency}}",
            "{{MoneyPrefix}}",
            "{{TotalAmount}}",
            "TOTAL",
            ">{{Currency}}<",
            ">{{MoneyPrefix}}<",
            ">{{TotalAmount}}<",
            "w:drawing",
            "w:pict",
            "r:embed",
        ],
    )

    leftovers = [
        "761644",
        "KINGSTON",
        "SAVVY AUTO",
        "RU3-1115610",
        "114000 KM",
        "6,500",
    ]
    still = [v for v in leftovers if v in xml]
    if still:
        raise SystemExit(f"Sample literals still present: {still}")

    # Guard against cross-cell tag merges (the bug that produced "5165165 KM3").
    from xml.etree import ElementTree as ET

    W = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
    root = ET.fromstring(xml.encode("utf-8"))
    bad_cells: list[str] = []
    for ti, tbl in enumerate(root.findall(f".//{W}tbl")):
        for ri, tr in enumerate(tbl.findall(f"{W}tr")):
            for ci, tc in enumerate(tr.findall(f"{W}tc")):
                text = "".join((t.text or "") for t in tc.findall(f".//{W}t"))
                if text.count("{{") > 1 and "TOTAL" not in text:
                    bad_cells.append(f"T{ti}R{ri}C{ci}:{text}")
                if "{{Odometer}}{{Door}}" in text or "{{Fuel}}{{UnladenWeight}}" in text:
                    bad_cells.append(f"T{ti}R{ri}C{ci}:{text}")
                if "{{CandF}}TOTAL" in text:
                    bad_cells.append(f"T{ti}R{ri}C{ci}:{text}")
    if bad_cells:
        raise SystemExit(f"Tags merged into same cell: {bad_cells}")

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    tmp = OUT + ".tmp"
    if os.path.exists(tmp):
        os.remove(tmp)
    with zipfile.ZipFile(SRC, "r") as zin, zipfile.ZipFile(tmp, "w", compression=zipfile.ZIP_DEFLATED) as zout:
        for item in zin.infolist():
            data = zin.read(item.filename)
            if item.filename == "word/document.xml":
                data = xml.encode("utf-8")
            # Preserve original compression per-entry when possible
            zout.writestr(item, data)
    shutil.move(tmp, OUT)
    print(f"wrote {OUT} ({os.path.getsize(OUT)} bytes)")
    print("drawings/pict preserved:", "w:drawing" in xml, "w:pict" in xml)


if __name__ == "__main__":
    main()

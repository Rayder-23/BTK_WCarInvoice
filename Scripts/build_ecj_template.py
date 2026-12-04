"""Build MiniWord EcjCertificateTemplate.docx from the ZRR80 English sample.

Preserves original OOXML namespaces and table markup. Do NOT re-serialize
document.xml with ElementTree — that strips namespaces and triggers Word repair.
"""
from __future__ import annotations

import os
import shutil
import sys
import zipfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from docx_tag_replace import assert_contains, replace_all, replace_text  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "Samples", "ECJ", "ZRR80-03223377-ENGLISH.docx")
OUT = os.path.join(ROOT, "CarInvoice.Desktop", "Templates", "EcjCertificateTemplate.docx")


def main() -> None:
    if not os.path.isfile(SRC):
        raise SystemExit(f"Missing sample ECJ: {SRC}")

    with zipfile.ZipFile(SRC) as zin:
        xml = zin.read("word/document.xml").decode("utf-8")

    # Header lines (Certificate No / Arrangement No keep their labels)
    xml, n = replace_text(xml, "Certificate No 00335", "Certificate No {{CertificateNo}}")
    if n != 1:
        # Split as 'Certificate No ' + '00335'
        xml, n1 = replace_text(xml, "00335", "{{CertificateNo}}")
        if n1 != 1:
            raise SystemExit("Could not tag CertificateNo")

    xml, n = replace_text(xml, "Arrangement No 3513045032152821", "Arrangement No {{ArrangementNo}}")
    if n != 1:
        xml, n1 = replace_text(xml, "3513045032152821", "{{ArrangementNo}}")
        if n1 != 1:
            raise SystemExit("Could not tag ArrangementNo")

    # DATE line + authority
    xml, n = replace_text(
        xml,
        "DATE: 18/09/2026                              Director-General of the District Transport Bureau or",
        "DATE: {{IssueDate}}                              {{AuthorityLine}}",
    )
    if n != 1:
        # Try shorter date-only then director line separately
        xml, n1 = replace_text(xml, "18/09/2026", "{{IssueDate}}")
        xml, n2 = replace_text(
            xml,
            "Director-General of the District Transport Bureau or",
            "{{AuthorityLine}}",
        )
        if n1 != 1 or n2 != 1:
            raise SystemExit(f"Could not tag IssueDate/AuthorityLine ({n1},{n2})")

    xml, n = replace_text(
        xml,
        "Director-General of the Transport Branch of the District Transport Bureau,",
        "{{TransportBranchDirector}}",
    )
    if n != 1:
        raise SystemExit("Could not tag TransportBranchDirector")

    mapping: list[tuple[str, str, int]] = [
        ("Owari komaki 503  So 5282", "{{RegistrationNo}}", 1),
        ("Owari komaki 503 So 5282", "{{RegistrationNo}}", 1),  # alt spacing; one will hit
        ("8/9/2026", "{{DateOfRegistration}}", 1),
        ("04/2017", "{{FirstRegDate}}", 1),
        ("ZRR80-032237", "{{ChassisNo}}", 1),
        ("TOYOTA [194]", "{{MakerTrademark}}", 1),
        ("DBA-ZRR80G", "{{Model}}", 1),
        ("3ZR", "{{EngineModel}}", 1),
        ("Wakuwaku Co., Ltd. [37214]", "{{NameOfUser}}", 1),
        ("524 Takadaji yashiki, kitanagoya city, Aichi Prefecture", "{{AddressOfUser}}", 1),
        ("***", "{{NameOfOwner}}", 1),
        ("***", "{{AddressOfOwner}}", 1),
        ("3-13-14 Yoyasu, Chuo-ku, Kumamoto-shi, Kumamoto [43001 1130]", "{{LocalityOfPrincipalAbode}}", 1),
        ("Small", "{{ClassificationOfVehicle}}", 1),
        ("Passenger", "{{Use}}", 1),
        ("Private", "{{Purpose}}", 1),
        ("Station Wagon [003]", "{{TypeOfBody}}", 1),
        ("8 persons", "{{FixedNumber}}", 1),
        ("- kg", "{{MaximCarry}}", 1),
        ("1,570 kg", "{{Weight}}", 1),
        ("2,010 kg", "{{GrossWeight}}", 1),
        ("1.98 L", "{{EngineCapacity}}", 1),
        ("Petrol", "{{ClassificationOfFuel}}", 1),
        ("17697", "{{SpecificationNo}}", 1),
        ("0034", "{{ClassificationNo}}", 1),
        ("469 cm", "{{Length}}", 1),
        ("169 cm", "{{Width}}", 1),
        ("182 cm", "{{Height}}", 1),
        ("910 kg", "{{FfWeight}}", 1),
        ("- kg", "{{FrWeight}}", 1),
        ("- kg", "{{RfWeight}}", 1),
        ("660 kg", "{{RrWeight}}", 1),
        ("17/03/2027", "{{ExportScheduledDay}}", 1),
    ]

    # Apply one-by-one so optional alt RegistrationNo does not fail the batch
    failed: list[str] = []
    for old, new, count in mapping:
        xml, n = replace_text(xml, old, new, count=count)
        if n < count:
            # Only the first RegistrationNo variant is required to succeed once
            if old.startswith("Owari") and "{{RegistrationNo}}" in xml:
                continue
            failed.append(f"{old!r} -> {new!r} (got {n})")
    if failed:
        raise SystemExit("Failed replacements:\n  " + "\n  ".join(failed))

    # NOTE cell — long text starting with NOTE...
    xml, n = replace_text(
        xml,
        "NOTE[TOYAMA], EXPORT CERTIFICATEThe owner who applied this export certificate must return it within 15 days to the nearest transport Bureau if vehicle has not been exported and export certificate has not been expired",
        "NOTE {{Note}}",
    )
    if n != 1:
        # Try with space after NOTE
        xml, n = replace_text(
            xml,
            "NOTE[TOYAMA], EXPORT CERTIFICATE",
            "NOTE {{Note}}",
            count=1,
        )
        if n != 1:
            raise SystemExit("Could not tag Note")

    assert_contains(
        xml,
        [
            "{{CertificateNo}}",
            "{{ArrangementNo}}",
            "{{RegistrationNo}}",
            "{{ChassisNo}}",
            "{{ExportScheduledDay}}",
            "{{Note}}",
            "{{IssueDate}}",
            "{{AuthorityLine}}",
            "{{TransportBranchDirector}}",
            "{{Weight}}",
            "{{NameOfOwner}}",
            "w:tbl",
        ],
    )

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    tmp = OUT + ".tmp"
    if os.path.exists(tmp):
        os.remove(tmp)
    with zipfile.ZipFile(SRC, "r") as zin, zipfile.ZipFile(tmp, "w", compression=zipfile.ZIP_DEFLATED) as zout:
        for item in zin.infolist():
            data = zin.read(item.filename)
            if item.filename == "word/document.xml":
                data = xml.encode("utf-8")
            zout.writestr(item, data)
    shutil.move(tmp, OUT)
    print(f"wrote {OUT} ({os.path.getsize(OUT)} bytes)")


if __name__ == "__main__":
    main()

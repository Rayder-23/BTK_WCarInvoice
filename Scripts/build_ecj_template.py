"""Build MiniWord EcjCertificateTemplate.docx from the ZRR80 English sample."""
from __future__ import annotations

import os
import re
import shutil
import zipfile
from copy import deepcopy
from xml.etree import ElementTree as ET

NS_W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
W = f"{{{NS_W}}}"

for pref, uri in [
    ("w", NS_W),
    ("r", "http://schemas.openxmlformats.org/officeDocument/2006/relationships"),
    ("wp", "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing"),
    ("a", "http://schemas.openxmlformats.org/drawingml/2006/main"),
    ("pic", "http://schemas.openxmlformats.org/drawingml/2006/picture"),
    ("w14", "http://schemas.microsoft.com/office/word/2010/wordml"),
    ("w15", "http://schemas.microsoft.com/office/word/2012/wordml"),
    ("mc", "http://schemas.openxmlformats.org/markup-compatibility/2006"),
]:
    ET.register_namespace(pref, uri)

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "ECJ", "ZRR80-03223377-ENGLISH.docx")
OUT = os.path.join(ROOT, "CarInvoice.Desktop", "Templates", "EcjCertificateTemplate.docx")


def para_text(p: ET.Element) -> str:
    return "".join((t.text or "") for t in p.findall(f".//{W}t"))


def set_para_text(p: ET.Element, new_text: str) -> None:
    runs = p.findall(f"{W}r")
    r_pr = None
    if runs:
        r_pr_el = runs[0].find(f"{W}rPr")
        if r_pr_el is not None:
            r_pr = deepcopy(r_pr_el)
    for r in list(runs):
        p.remove(r)
    r = ET.SubElement(p, f"{W}r")
    if r_pr is not None:
        r.insert(0, r_pr)
    t = ET.SubElement(r, f"{W}t")
    if new_text[:1].isspace() or new_text[-1:].isspace():
        t.set("{http://www.w3.org/XML/1998/namespace}space", "preserve")
    t.text = new_text


def cell_flat(tc: ET.Element) -> tuple[str, list[ET.Element]]:
    paras = tc.findall(f"{W}p")
    full = "\n".join(para_text(p) for p in paras).strip()
    flat = re.sub(r"\s+", " ", full).strip()
    return flat, paras


def replace_cell(paras: list[ET.Element], tc: ET.Element, mapped: str) -> None:
    if not paras:
        return
    for p in paras[1:]:
        tc.remove(p)
    set_para_text(paras[0], mapped)


def main() -> None:
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with zipfile.ZipFile(SRC) as zin:
        xml = zin.read("word/document.xml")

    root = ET.fromstring(xml)

    for p in root.findall(f".//{W}p"):
        txt = para_text(p).strip()
        if txt == "Certificate No 00335":
            set_para_text(p, "Certificate No {{CertificateNo}}")
        elif txt == "Arrangement No 3513045032152821":
            set_para_text(p, "Arrangement No {{ArrangementNo}}")
        elif txt.startswith("DATE: 18/09/2026"):
            rest = txt[len("DATE: 18/09/2026") :].strip()
            # Keep the sample authority wording as default AuthorityLine content
            # is injected by the generator; still expose the tag for overrides.
            if rest:
                set_para_text(p, f"DATE: {{{{IssueDate}}}}                              {{{{AuthorityLine}}}}")
            else:
                set_para_text(p, "DATE: {{IssueDate}}                              {{AuthorityLine}}")

    exact = {
        "Owari komaki 503 So 5282": "{{RegistrationNo}}",
        "Owari komaki 503  So 5282": "{{RegistrationNo}}",
        "8/9/2026": "{{DateOfRegistration}}",
        "04/2017": "{{FirstRegDate}}",
        "ZRR80-032237": "{{ChassisNo}}",
        "TOYOTA [194]": "{{MakerTrademark}}",
        "DBA-ZRR80G": "{{Model}}",
        "3ZR": "{{EngineModel}}",
        "Wakuwaku Co., Ltd. [37214]": "{{NameOfUser}}",
        "524 Takadaji yashiki, kitanagoya city, Aichi Prefecture": "{{AddressOfUser}}",
        "3-13-14 Yoyasu, Chuo-ku, Kumamoto-shi, Kumamoto [43001 1130]": "{{LocalityOfPrincipalAbode}}",
        "Small": "{{ClassificationOfVehicle}}",
        "Passenger": "{{Use}}",
        "Private": "{{Purpose}}",
        "Station Wagon [003]": "{{TypeOfBody}}",
        "8 persons": "{{FixedNumber}}",
        "1,570 kg": "{{Weight}}",
        "2,010 kg": "{{GrossWeight}}",
        "1.98 L": "{{EngineCapacity}}",
        "Petrol": "{{ClassificationOfFuel}}",
        "17697": "{{SpecificationNo}}",
        "0034": "{{ClassificationNo}}",
        "469 cm": "{{Length}}",
        "169 cm": "{{Width}}",
        "182 cm": "{{Height}}",
        "910 kg": "{{FfWeight}}",
        "660 kg": "{{RrWeight}}",
        "17/03/2027": "{{ExportScheduledDay}}",
    }

    for tc in root.findall(f".//{W}tc"):
        flat, paras = cell_flat(tc)
        if flat.startswith("NOTE") and "EXPORT CERTIFICATE" in flat:
            replace_cell(paras, tc, "NOTE {{Note}}")
            continue
        mapped = exact.get(flat)
        if mapped:
            replace_cell(paras, tc, mapped)

    for tbl in root.findall(f".//{W}tbl"):
        for tr in tbl.findall(f"{W}tr"):
            cells = tr.findall(f"{W}tc")
            info = [(tc, *cell_flat(tc)) for tc in cells]
            labels = [flat for _, flat, _ in info]

            if len(info) >= 2 and labels[0] == "Name of Owner":
                replace_cell(info[1][2], info[1][0], "{{NameOfOwner}}")
            if len(info) >= 2 and labels[0] == "Address of Owner":
                replace_cell(info[1][2], info[1][0], "{{AddressOfOwner}}")

            if len(info) == 8 and labels[0] in ("Small", "{{ClassificationOfVehicle}}"):
                if labels[5] == "- kg":
                    replace_cell(info[5][2], info[5][0], "{{MaximCarry}}")

            if len(info) == 11 and labels[0] in ("1.98 L", "{{EngineCapacity}}"):
                if labels[8] == "- kg":
                    replace_cell(info[8][2], info[8][0], "{{FrWeight}}")
                if labels[9] == "- kg":
                    replace_cell(info[9][2], info[9][0], "{{RfWeight}}")

    out_xml = ET.tostring(root, encoding="utf-8", xml_declaration=True)
    required = [
        "{{CertificateNo}}",
        "{{ChassisNo}}",
        "{{ExportScheduledDay}}",
        "{{RegistrationNo}}",
        "{{Weight}}",
        "{{Note}}",
        "{{MaximCarry}}",
        "{{FrWeight}}",
        "{{RfWeight}}",
        "{{NameOfOwner}}",
        "{{AuthorityLine}}",
        "{{IssueDate}}",
    ]
    decoded = out_xml.decode("utf-8")
    missing = [t for t in required if t not in decoded]
    if missing:
        raise SystemExit(f"Missing tags: {missing}")

    tmp = OUT + ".tmp"
    if os.path.exists(tmp):
        os.remove(tmp)
    with zipfile.ZipFile(SRC, "r") as zin, zipfile.ZipFile(tmp, "w", compression=zipfile.ZIP_DEFLATED) as zout:
        for item in zin.infolist():
            data = zin.read(item.filename)
            if item.filename == "word/document.xml":
                data = out_xml
            zout.writestr(item, data)
    shutil.move(tmp, OUT)
    print(f"wrote {OUT} ({os.path.getsize(OUT)} bytes)")

    with zipfile.ZipFile(OUT) as z:
        root2 = ET.fromstring(z.read("word/document.xml"))
    for ti, tbl in enumerate(root2.findall(f".//{W}tbl")):
        print(f"=== TABLE {ti} ===")
        for ri, tr in enumerate(tbl.findall(f"{W}tr")):
            cells = []
            for tc in tr.findall(f"{W}tc"):
                texts = [t.text or "" for t in tc.findall(f".//{W}t")]
                cells.append("".join(texts).strip()[:55])
            print(f"  R{ri}: " + " | ".join(cells))


if __name__ == "__main__":
    main()

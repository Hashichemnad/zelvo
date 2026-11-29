"""Reference documentation of the .NET SDK's own layer (task X2): Markdown from the XML
documentation file the build writes (the generated client's members are listed by the IDE).

    python3 sdk/xmldoc-to-markdown.py <Zelvo.Sdk.xml> <out.md>
"""

import re
import sys
import xml.etree.ElementTree as ET


def text(element):
    if element is None:
        return ""
    parts = [element.text or ""]
    for child in element:
        if child.tag in ("see", "seealso"):
            ref = child.get("cref") or child.get("langword") or child.get("href") or ""
            parts.append(f"`{ref.split(':')[-1].split('.')[-1]}`")
        elif child.tag in ("c", "code"):
            parts.append(f"`{(child.text or '').strip()}`" if child.tag == "c" else f"\n\n```csharp\n{(child.text or '').strip()}\n```\n")
        elif child.tag == "paramref":
            parts.append(f"`{child.get('name')}`")
        else:
            parts.append(text(child))
        parts.append(child.tail or "")
    return re.sub(r"[ \t]*\n[ \t]*", "\n", "".join(parts)).strip()


def main():
    tree = ET.parse(sys.argv[1])
    members = [m for m in tree.iter("member") if not m.get("name", "").split(":", 1)[1].startswith("Zelvo.Sdk.Generated")]
    lines = ["# Zelvo .NET SDK: reference", "", "The hand-written layer of `Zelvo.Sdk` (the generated client mirrors the REST API's OpenAPI document).", ""]
    for member in members:
        kind, name = member.get("name").split(":", 1)
        title = {"T": "Type", "M": "Method", "P": "Property", "F": "Field", "E": "Event"}.get(kind, kind)
        lines.append(f"{'##' if kind == 'T' else '###'} {title} `{name.replace('Zelvo.Sdk.', '')}`")
        lines.append("")
        summary = text(member.find("summary"))
        if summary:
            lines += [summary, ""]
        for param in member.findall("param"):
            lines.append(f"- `{param.get('name')}`: {text(param)}")
        if member.findall("param"):
            lines.append("")
        example = member.find("example")
        if example is not None:
            lines += [text(example), ""]
    open(sys.argv[2], "w").write("\n".join(lines) + "\n")


if __name__ == "__main__":
    main()

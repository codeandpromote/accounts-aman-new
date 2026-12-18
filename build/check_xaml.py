#!/usr/bin/env python3
"""
Static checks on the WPF project that the C# compiler reports late or not at all.

Added after the first CI run, which failed on two classes of problem that a
pre-build check can catch in a second:

  * an x:Name that shadows a type name, so Enum.Value resolves against a
    control instead of the enum (DEF-011)
  * a file using System.IO types without importing the namespace, which the
    WPF project does not get from implicit usings (DEF-010)

Run:  python3 build/check_xaml.py
Exit code 0 = clean.
"""

import os
import re
import sys
import glob

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DESKTOP = os.path.join(ROOT, "src", "Accounting.Desktop")

IO_TYPES = ["Directory", "DirectoryInfo", "File", "FileInfo", "Path", "IOException",
            "FileNotFoundException", "MemoryStream", "StreamWriter", "StreamReader",
            "DriveInfo"]

# Types from WPF that an x:Name must not shadow, because code in the same file
# may legitimately need them as types.
WPF_TYPES = {"Grid", "Canvas", "Border", "Panel", "Button", "Window", "Page",
             "Path", "Line", "Rectangle", "Image", "Label", "Menu", "Popup",
             "Frame", "Span", "Run", "Style", "Binding", "Application"}


def solution_types():
    found = set()
    for path in glob.glob(os.path.join(ROOT, "src", "**", "*.cs"), recursive=True):
        with open(path, encoding="utf-8") as handle:
            found |= set(re.findall(
                r"\b(?:public|internal)\s+(?:sealed\s+|static\s+|abstract\s+|partial\s+)*"
                r"(?:class|enum|record|struct|interface)\s+(\w+)",
                handle.read()))
    return found


def check_shadowing(types):
    """An x:Name equal to a type name shadows that type inside the partial class."""
    problems = []
    for path in glob.glob(os.path.join(DESKTOP, "**", "*.xaml"), recursive=True):
        with open(path, encoding="utf-8") as handle:
            content = handle.read()
        code_behind = path + ".cs"
        uses = ""
        if os.path.exists(code_behind):
            with open(code_behind, encoding="utf-8") as handle:
                uses = handle.read()

        for name in re.findall(r'x:Name="(\w+)"', content):
            if name in types:
                problems.append(
                    "%s: x:Name=\"%s\" shadows the type %s"
                    % (os.path.basename(path), name, name))
            elif name in WPF_TYPES and re.search(r"\b%s\s*\.\s*[A-Z]" % name, uses):
                # Only a problem if the code-behind also uses it like a type.
                problems.append(
                    "%s: x:Name=\"%s\" shadows the WPF type %s and the code-behind "
                    "uses that name" % (os.path.basename(path), name, name))
    return problems


def check_missing_io_using():
    """The WPF project does not get System.IO from implicit usings."""
    problems = []
    for path in glob.glob(os.path.join(DESKTOP, "**", "*.cs"), recursive=True):
        if path.endswith(".g.cs") or path.endswith(".g.i.cs"):
            continue
        with open(path, encoding="utf-8") as handle:
            content = handle.read()
        if "using System.IO;" in content:
            continue

        body = re.sub(r"^\s*using .*$", "", content, flags=re.M)
        used = sorted({t for t in IO_TYPES
                       if re.search(r"\b%s\s*[\.\(]" % t, body)
                       or re.search(r"\b(?:is|or)\s+%s\b" % t, body)})
        if used:
            problems.append("%s: uses %s but does not import System.IO"
                            % (os.path.basename(path), ", ".join(used)))
    return problems


def check_io_path_ambiguity():
    """System.IO.Path and System.Windows.Shapes.Path cannot both be imported
    in a file that uses a bare Path."""
    problems = []
    for path in glob.glob(os.path.join(DESKTOP, "**", "*.cs"), recursive=True):
        with open(path, encoding="utf-8") as handle:
            content = handle.read()
        if ("using System.IO;" in content
                and "using System.Windows.Shapes;" in content
                and re.search(r"\bPath\s*\.", content)):
            problems.append("%s: bare 'Path' is ambiguous between System.IO and "
                            "System.Windows.Shapes" % os.path.basename(path))
    return problems


def check_handlers():
    """Every event handler named in XAML must exist in the code-behind."""
    problems = []
    pattern = (r'\b(Click|SelectionChanged|SelectedDateChanged|TextChanged|'
               r'CellEditEnding|MouseDoubleClick|Checked|Unchecked|Loaded)="([A-Za-z_]\w*)"')
    for path in glob.glob(os.path.join(DESKTOP, "**", "*.xaml"), recursive=True):
        code_behind = path + ".cs"
        if not os.path.exists(code_behind):
            continue
        with open(path, encoding="utf-8") as handle:
            content = handle.read()
        with open(code_behind, encoding="utf-8") as handle:
            uses = handle.read()
        for _, handler in re.findall(pattern, content):
            if not re.search(r"\b(?:private|public|protected|internal)[^;{]*\b%s\s*\("
                             % re.escape(handler), uses):
                problems.append("%s: handler %s is not defined in the code-behind"
                                % (os.path.basename(path), handler))
    return problems


def check_xaml_wellformed():
    import xml.etree.ElementTree as ET
    problems = []
    for path in glob.glob(os.path.join(DESKTOP, "**", "*.xaml"), recursive=True):
        try:
            ET.parse(path)
        except ET.ParseError as error:
            problems.append("%s: malformed XML - %s" % (os.path.basename(path), error))
    return problems


def check_colours():
    problems = []
    valid = re.compile(r"^#([0-9A-Fa-f]{3}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")
    for path in glob.glob(os.path.join(DESKTOP, "**", "*.xaml"), recursive=True):
        with open(path, encoding="utf-8") as handle:
            for value in re.findall(r'"(#[^"]*)"', handle.read()):
                if not valid.match(value):
                    problems.append("%s: '%s' is not a valid colour"
                                    % (os.path.basename(path), value))
    return problems


def main():
    types = solution_types()
    checks = [
        ("XAML is well-formed", check_xaml_wellformed()),
        ("No x:Name shadows a type", check_shadowing(types)),
        ("System.IO imported where needed", check_missing_io_using()),
        ("No System.IO / Shapes Path ambiguity", check_io_path_ambiguity()),
        ("Event handlers exist", check_handlers()),
        ("Colour literals are valid", check_colours()),
    ]

    failed = 0
    for name, problems in checks:
        if problems:
            failed += len(problems)
            print("FAIL  %s" % name)
            for problem in problems:
                print("        %s" % problem)
        else:
            print("ok    %s" % name)

    print()
    if failed:
        print("%d problem(s) found." % failed)
        return 1
    print("All WPF static checks passed (%d types known)." % len(types))
    return 0


if __name__ == "__main__":
    sys.exit(main())

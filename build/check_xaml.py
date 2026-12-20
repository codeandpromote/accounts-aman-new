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


def check_implicit_textblock_foreground():
    """
    An implicit TextBlock style must not set Foreground.

    ContentPresenter renders a control's string content as a TextBlock, which
    picks up the implicit style. A style setter beats an inherited value, so a
    Foreground here silently overrides the colour set on every templated button
    and navigation item. Cost us white-on-navy turning black-on-navy.
    """
    problems = []
    for path in glob.glob(os.path.join(DESKTOP, "**", "*.xaml"), recursive=True):
        with open(path, encoding="utf-8") as handle:
            content = handle.read()
        for match in re.finditer(
                r'<Style\s+TargetType="(?:\{x:Type\s+)?TextBlock\}?"\s*>(.*?)</Style>',
                content, re.S):
            if 'Property="Foreground"' in match.group(1):
                problems.append(
                    "%s: the implicit TextBlock style sets Foreground, which will "
                    "override button and nav text colours" % os.path.basename(path))
    return problems


def check_party_ledger_ordering():
    """
    ledger.party_id references party(id), so a sub-ledger must never be written
    before its party. Screens must go through SavePartyWithLedgers.
    """
    problems = []
    path = os.path.join(DESKTOP, "Views", "MastersPage.xaml.cs")
    if not os.path.exists(path):
        return problems
    with open(path, encoding="utf-8") as handle:
        content = handle.read()

    save_party = content.find("OnSaveParty")
    if save_party < 0:
        return problems
    body = content[save_party:content.find("private void OnEditParty")]
    if "SaveLedger(" in body:
        problems.append(
            "MastersPage.OnSaveParty calls SaveLedger directly; a party sub-ledger "
            "written before its party violates the foreign key. Use SavePartyWithLedgers.")
    return problems


def _method_body(source, name):
    """Crude but adequate brace matcher for a method body."""
    match = re.search(r"\b(?:private|public|protected|internal)[^\n;]*\b%s\s*\([^)]*\)\s*\{"
                      % re.escape(name), source)
    if not match:
        return ""
    depth, start = 0, match.end() - 1
    for index in range(start, len(source)):
        if source[index] == "{":
            depth += 1
        elif source[index] == "}":
            depth -= 1
            if depth == 0:
                return source[start:index]
    return ""


def check_refresh_recursion():
    """
    A control rebuilt inside Refresh raises its own SelectionChanged, which calls
    Refresh again. That recursion overflows the stack, and a StackOverflowException
    cannot be caught - the application dies with no error at all.

    Cost us the Bank Book crash (DEF-017). Flags any page where Refresh's call
    graph writes to a control whose XAML handler leads back to Refresh, unless the
    page carries a re-entrancy guard.
    """
    problems = []
    # "=" but not "==": SelectedIndex == 1 is a comparison, not a write.
    writes = re.compile(r"(\w+)\s*\.\s*(ItemsSource|SelectedValue|SelectedIndex|SelectedItem)\s*=(?!=)")

    for xaml in glob.glob(os.path.join(DESKTOP, "Views", "*.xaml")):
        code_behind = xaml + ".cs"
        if not os.path.exists(code_behind):
            continue
        with open(xaml, encoding="utf-8") as handle:
            markup = handle.read()
        with open(code_behind, encoding="utf-8") as handle:
            source = handle.read()

        # Controls whose handler leads back to Refresh.
        looping = set()
        for block in re.findall(r"<[^>]*x:Name=\"\w+\"[^>]*>", markup, re.S):
            name = re.search(r'x:Name="(\w+)"', block)
            event = re.search(r'\b(?:SelectionChanged|TextChanged|SelectedDateChanged)="(\w+)"', block)
            if not (name and event):
                continue
            handler = event.group(1)
            if re.search(r"\b%s\s*\([^)]*\)\s*=>\s*Refresh" % re.escape(handler), source) \
               or "Refresh()" in _method_body(source, handler):
                looping.add(name.group(1))
        if not looping:
            continue

        # A declared guard field makes the recursion safe.
        if re.search(r"\bbool\s+_refreshing\b", source):
            continue

        # Follow Refresh one level into the methods it calls.
        reachable = _method_body(source, "Refresh") + _method_body(source, "RefreshCore")
        for callee in set(re.findall(r"\b(Load\w+|Build\w+|Populate\w+)\s*\(", reachable)):
            reachable += _method_body(source, callee)

        for match in writes.finditer(reachable):
            if match.group(1) in looping:
                problems.append(
                    "%s: Refresh writes %s.%s, whose handler calls Refresh - "
                    "infinite recursion. Add a re-entrancy guard (bool _refreshing)."
                    % (os.path.basename(code_behind), match.group(1), match.group(2)))
                break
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
        ("No implicit TextBlock Foreground", check_implicit_textblock_foreground()),
        ("Party saved before its sub-ledgers", check_party_ledger_ordering()),
        ("No Refresh/handler recursion", check_refresh_recursion()),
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

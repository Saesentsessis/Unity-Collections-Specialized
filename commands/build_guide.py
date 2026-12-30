"""Checks the README and the manual (Documentation~) and builds the package's PDF guide from the same pages.

Usage:
    python commands/build_guide.py [--editor <Unity Editor folder>] [--chrome <chrome.exe>] [--project <Unity project>]
                                   [--skip-compile] [--skip-pdf]

Steps:
1. Checks that both READMEs are the same and that every link to a page, heading or file of this repository has a target.
2. Compiles every C# block of the README and the manual against the package as built in the development project's
   Library/ScriptAssemblies, with Unity's own Roslyn compiler. Each page is a file of its own with only the usings that it
   shows, so a reader can compile what they copy. Open the development project in Unity once after changing the package so
   its assemblies are fresh, or name another project that has compiled the current package.
3. Prints the pages to Unity-Collections-Specialized/Assets/root/Documentation.pdf with headless Chrome: cover and styles
   from docs/guide/guide.html, the version from package.json.

In front of every ```csharp block stands an HTML comment, which says how to compile it:
    <!-- cs: types -->                                   type declarations
    <!-- cs: body group=<name> prelude="int id = 0;" --> statements; blocks of one group run in order in one method, the
                                                         prelude declares what they need
    <!-- cs: usings -->                                  only using directives (they may also begin any other block)
    <!-- cs: none -->                                    not compiled
Text between <!-- web-only --> and <!-- /web-only --> isn't in the PDF.
"""
import argparse
import glob
import html
import json
import os
import re
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PROJECT = os.path.join(ROOT, "Unity-Collections-Specialized")
PACKAGE = os.path.join(PROJECT, "Assets", "root")
MANUAL = os.path.join(PACKAGE, "Documentation~")
GUIDE = os.path.join(ROOT, "docs", "guide")
OUTPUT = os.path.join(PACKAGE, "Documentation.pdf")
READMES = [os.path.join(ROOT, "README.md"), os.path.join(PACKAGE, "README.md")]
REPOSITORY = "https://github.com/Saesentsessis/Unity-Collections-Specialized"

# The chapters of the PDF: file, and a title if it isn't the page's own.
CHAPTERS = [
    (os.path.join(MANUAL, "index.md"), "What it is for"),
    (os.path.join(GUIDE, "Installation.md"), None),
    (os.path.join(MANUAL, "StableIndexLists.md"), None),
    (os.path.join(MANUAL, "SegmentAllocator.md"), None),
    (os.path.join(MANUAL, "SlotAllocator.md"), None),
    (os.path.join(MANUAL, "RecordingChanges.md"), None),
    (os.path.join(MANUAL, "Benchmarks.md"), None),
    (os.path.join(GUIDE, "Support.md"), None),
]

CODE = re.compile(r"(?:<!-- cs: (\w+)([^\n]*?) -->\n)?```csharp\n(.*?)\n```", re.S)
OPTION = re.compile(r'(\w+)=(?:"([^"]*)"|(\S+))')
USING = re.compile(r"^using [\w.]+;$")
LINK = re.compile(r"(?<!!)\[([^\]]+)\]\(([^)\s]+)\)")
LONG_CODE = 40  # lines; longer blocks may break across pages


def read(path):
    return open(path, encoding="utf-8-sig").read().replace("\r\n", "\n")


def name_of(path):
    return os.path.splitext(os.path.basename(path))[0]


def slug(title):
    """The anchor GitHub gives a heading."""
    return re.sub(r"[^\w\- ]", "", title.replace("`", "").lower()).replace(" ", "-")


def without_code(text):
    return re.sub(r"^```.*?^```$", "", text, flags=re.S | re.M)


def anchors(path):
    return {slug(title) for title in re.findall(r"^#+ (.+)$", without_code(read(path)), re.M)}


# Links

def check_links(pages):
    errors = []
    if open(READMES[0], "rb").read() != open(READMES[1], "rb").read():
        errors.append("README.md and the package's README.md differ")

    for page in pages:
        for _, target in LINK.findall(without_code(read(page))):
            file, _, anchor = target.partition("#")
            if file.startswith(f"{REPOSITORY}/blob/main/"):
                path = os.path.join(ROOT, file[len(f"{REPOSITORY}/blob/main/"):])
            elif target.startswith(f"{REPOSITORY}#"):
                path = READMES[0]
            elif re.match(r"\w+:", target):
                continue
            else:
                path = os.path.join(os.path.dirname(page), file) if file else page

            if os.path.exists(path) == False:
                errors.append(f"{os.path.basename(page)}: no file for {target}")
            elif anchor and anchor not in anchors(path):
                errors.append(f"{os.path.basename(page)}: no heading for {target}")
    if errors:
        sys.exit("\n".join(errors))
    print(f"Checked the links of {len(pages)} pages")


# Code

def page_source(page):
    """One page's C# blocks as a file, and how many there are."""
    usings, types, groups, preludes = [], [], {}, {}
    for match in CODE.finditer(read(page)):
        kind, options, code = match.group(1), match.group(2) or "", match.group(3)
        options = {key: quoted or plain for key, quoted, plain in OPTION.findall(options)}
        if kind == "none":
            continue

        lines = code.split("\n")
        usings += [line for line in lines if USING.match(line) and line not in usings]
        code = "\n".join(line for line in lines if USING.match(line) is None).strip("\n")
        if kind == "types":
            types.append(code)
        elif kind == "body":
            group = options.get("group", f"block{len(groups)}")
            groups.setdefault(group, []).append(code)
            preludes.setdefault(group, options.get("prelude", ""))
        elif kind != "usings" or code:
            sys.exit(f"{os.path.basename(page)}: a C# block without a valid '<!-- cs: ... -->' in front:\n{match.group(3)}")

    lines = usings + ["", f"namespace {name_of(page)}Page", "{"]
    lines += [line for code in types for line in code.split("\n") + [""]]
    lines += ["public static class Snippets", "{"]
    for group, codes in groups.items():
        lines += [f"public static unsafe void {group.capitalize()}()", "{", preludes[group]]
        lines += [line for code in codes for line in code.split("\n")] + ["}", ""]
    return "\n".join(lines + ["}", "}"]), len(types) + sum(len(codes) for codes in groups.values())


def compile_snippets(pages, project, editor, work):
    sources, count = [], 0
    for page in pages:
        source, blocks = page_source(page)
        if blocks == 0:
            continue
        count += blocks
        sources.append(os.path.join(work, f"{name_of(page)}.cs"))
        open(sources[-1], "w", encoding="utf-8").write(source)

    data = os.path.join(editor, "Data")
    assemblies = os.path.join(project, "Library", "ScriptAssemblies")
    references = [os.path.join(assemblies, name) for name in
                  ("Saesentsessis.Collections.dll", "Unity.Collections.dll", "Unity.Burst.dll", "Unity.Mathematics.dll")]
    references += glob.glob(os.path.join(data, "Managed", "UnityEngine", "*.dll"))
    references.append(os.path.join(data, "NetStandard", "ref", "2.1.0", "netstandard.dll"))
    missing = [path for path in references if os.path.exists(path) == False]
    if missing:
        sys.exit("Missing references (open the development project in Unity once):\n  " + "\n  ".join(missing))

    response = [f'-out:"{os.path.join(work, "Snippets.dll")}"', "-target:library", "-unsafe", "-nologo",
                "-langversion:9.0", "-nostdlib", "-define:ENABLE_UNITY_COLLECTIONS_CHECKS"]
    response += [f'-r:"{path}"' for path in references] + [f'"{path}"' for path in sources]
    response_path = os.path.join(work, "snippets.rsp")
    open(response_path, "w", encoding="utf-8").write("\n".join(response))

    result = subprocess.run([os.path.join(data, "NetCoreRuntime", "dotnet.exe"),
                             os.path.join(data, "DotNetSdkRoslyn", "csc.dll"), f"@{response_path}"],
                            capture_output=True, text=True)
    if result.returncode != 0:
        sys.exit(f"The documentation's code doesn't compile:\n{result.stdout}{result.stderr}")
    print(f"Compiled {count} code blocks of {len(sources)} pages")


def default_editor(project):
    version = re.search(r"m_EditorVersion: (\S+)", read(os.path.join(project, "ProjectSettings", "ProjectVersion.txt"))).group(1)
    return f"C:/Program Files/Unity/Hub/Editor/{version}/Editor"


# PDF. Knows just the Markdown that the pages use: headings, paragraphs, lists, tables, code, notes, bold, links.

def link_target(target, page):
    file, _, anchor = target.partition("#")
    if re.match(r"\w+:", target):
        return target
    page = name_of(file) if file else page
    return f"#{page}-{anchor}" if anchor else f"#{page}"


def inline(text, page):
    parts = re.split(r"(`[^`]+`)", re.sub(r"\s*\n\s*", " ", text.strip()))
    codes = [html.escape(part[1:-1]) for part in parts[1::2]]
    text = "".join(part if k % 2 == 0 else f"\0{k // 2}\0" for k, part in enumerate(parts))
    text = html.escape(text, quote=False)
    text = LINK.sub(lambda m: f'<a href="{html.escape(link_target(html.unescape(m.group(2)), page))}">{m.group(1)}</a>', text)
    text = re.sub(r"\*\*(.+?)\*\*", r"<b>\1</b>", text)
    return re.sub("\0(\\d+)\0", lambda m: f"<code>{codes[int(m.group(1))]}</code>", text)


def table(block, page):
    # Not at the bars inside `code`.
    rows = [[cell.strip() for cell in re.findall(r"((?:`[^`]*`|[^|`])+)\|", line[1:])] for line in block.split("\n")]
    head = "".join(f"<th>{inline(cell, page)}</th>" for cell in rows[0])
    body = "".join("<tr>" + "".join(f"<td>{inline(cell, page)}</td>" for cell in row) + "</tr>" for row in rows[2:])
    return f"<table><tr>{head}</tr>{body}</table>"


def items(block, page):
    tag = "ul" if block.startswith("- ") else "ol"
    entries = re.split(r"\n(?=- |\d+\. )", block)
    return f"<{tag}>" + "".join(f"<li>{inline(re.sub(r'^(- |[0-9]+[.] )', '', entry), page)}</li>" for entry in entries) + f"</{tag}>"


def chapter(path, title, number):
    """A page as a chapter, and its entry in the contents."""
    page = name_of(path)
    text = re.sub(r"<!-- web-only -->.*?<!-- /web-only -->", "", read(path), flags=re.S)
    codes = []

    def keep_code(match):
        long = ' class="long"' if match.group(3).count("\n") >= LONG_CODE else ""
        codes.append(f"<pre{long}><code>{html.escape(match.group(3), quote=False)}</code></pre>")
        return f"\n\n\1{len(codes) - 1}\n\n"

    out, sections = [], []
    for block in re.split(r"\n{2,}", CODE.sub(keep_code, text).strip()):
        heading = re.match(r"(#+) (.+)$", block)
        if block.startswith("\1"):
            out.append(codes[int(block[1:])])
        elif heading and len(heading.group(1)) == 1:
            title = title or heading.group(2)
            out.append(f'<h2 id="{page}"><span class="n">{number}</span>{inline(title, page)}</h2>')
        elif heading:
            label, level = "", len(heading.group(1)) + 1
            if level == 3:
                sections.append((slug(heading.group(2)), heading.group(2)))
                label = f'<span class="n">{number}.{len(sections)}</span>'
            out.append(f'<h{level} id="{page}-{slug(heading.group(2))}">{label}{inline(heading.group(2), page)}</h{level}>')
        elif block.startswith("|"):
            out.append(table(block, page))
        elif re.match(r"- |\d+\. ", block):
            out.append(items(block, page))
        elif block.startswith("> [!NOTE]"):
            note = re.sub(r"^> ?", "", block.split("\n", 1)[1], flags=re.M)
            out.append(f'<div class="note"><p>{inline(note, page)}</p></div>')
        elif re.match(r"[<>#]|```", block):
            sys.exit(f"{page}: the PDF doesn't support this Markdown:\n{block}")
        else:
            out.append(f"<p>{inline(block, page)}</p>")

    entries = "".join(f'<li><span class="n">{number}.{k}</span><a href="#{page}-{anchor}">{inline(name, page)}</a></li>'
                      for k, (anchor, name) in enumerate(sections, 1))
    entry = f'<li><span class="n">{number}</span><a href="#{page}">{inline(title, page)}</a>' + (f"<ol>{entries}</ol>" if entries else "") + "</li>"
    return "\n".join(out), entry


def print_pdf(chrome, work):
    version = json.loads(read(os.path.join(PACKAGE, "package.json")))["version"]
    chapters = [chapter(path, title, number) for number, (path, title) in enumerate(CHAPTERS, 1)]
    page = read(os.path.join(GUIDE, "guide.html")).replace("{{VERSION}}", version)
    page = page.replace("{{CONTENTS}}", "\n".join(entry for _, entry in chapters))
    page = page.replace("{{CHAPTERS}}", "\n\n".join(body for body, _ in chapters))

    page_path = os.path.join(work, "guide.html")
    open(page_path, "w", encoding="utf-8").write(page)
    url = "file:///" + page_path.replace("\\", "/")
    subprocess.run([chrome, "--headless=new", "--disable-gpu", "--no-pdf-header-footer", "--no-first-run",
                    f"--user-data-dir={os.path.join(work, 'chrome')}", f"--print-to-pdf={OUTPUT}", url],
                   check=True, capture_output=True)
    print(f"Wrote {OUTPUT} ({os.path.getsize(OUTPUT) // 1024} KB, version {version})")


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--editor", default=None, help="Unity Editor folder (default: the project's version in the Hub)")
    parser.add_argument("--project", default=PROJECT, help="Unity project with the compiled package (default: the development project)")
    parser.add_argument("--chrome", default="C:/Program Files/Google/Chrome/Application/chrome.exe")
    parser.add_argument("--skip-compile", action="store_true")
    parser.add_argument("--skip-pdf", action="store_true")
    args = parser.parse_args()

    pages = [READMES[0]] + sorted(glob.glob(os.path.join(MANUAL, "*.md"))) + sorted(glob.glob(os.path.join(GUIDE, "*.md")))
    check_links(pages)
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as work:
        if args.skip_compile == False:
            compile_snippets(pages, args.project, args.editor or default_editor(args.project), work)
        if args.skip_pdf == False:
            print_pdf(args.chrome, work)


if __name__ == "__main__":
    main()

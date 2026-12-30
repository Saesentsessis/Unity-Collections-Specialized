"""Builds the package's PDF guide from docs/guide/guide.html.

Usage:
    python commands/build_guide.py [--editor <Unity Editor folder>] [--chrome <chrome.exe>] [--project <Unity project>] [--skip-compile]

Steps:
1. Compiles every C# block of the guide (class="cs", data-kind "types" or "body") against the package as built in the
   development project's Library/ScriptAssemblies, with Unity's own Roslyn compiler, so the guide never shows code that
   doesn't compile. Open the development project in Unity once after changing the package so its assemblies are fresh, or
   name another project that has compiled the current package.
2. Prints the page to Unity-Collections-Specialized/Assets/root/Documentation.pdf with headless Chrome, the version
   taken from package.json.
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
SOURCE = os.path.join(ROOT, "docs", "guide", "guide.html")
OUTPUT = os.path.join(PACKAGE, "Documentation.pdf")
BLOCK = re.compile(r'<code class="cs"([^>]*)>(.*?)</code>', re.S)
ATTRIBUTE = re.compile(r'data-(\w+)="([^"]*)"')
USINGS = ["System", "Saesentsessis.Collections", "Unity.Burst", "Unity.Collections",
          "Unity.Collections.LowLevel.Unsafe", "Unity.Jobs", "Unity.Mathematics"]


def default_editor(project):
    version_file = os.path.join(project, "ProjectSettings", "ProjectVersion.txt")
    version = re.search(r"m_EditorVersion: (\S+)", open(version_file, encoding="utf-8").read()).group(1)
    return f"C:/Program Files/Unity/Hub/Editor/{version}/Editor"


def snippet_source(page):
    types, groups, preludes = [], {}, {}
    for match in BLOCK.finditer(page):
        attributes = dict(ATTRIBUTE.findall(match.group(1)))
        code = html.unescape(match.group(2))
        kind = attributes.get("kind", "none")
        if kind == "types":
            types.append(code)
        elif kind == "body":
            group = attributes.get("group", f"block{len(groups)}")
            groups.setdefault(group, []).append(code)
            if "prelude" in attributes:
                preludes[group] = html.unescape(attributes["prelude"])
        elif kind != "none":
            sys.exit(f"Unknown data-kind '{kind}' in a code block")

    lines = [f"using {name};" for name in USINGS] + ["", "namespace GuideSnippets", "{"]
    for code in types:
        lines += ["    " + line for line in code.split("\n")] + [""]
    lines += ["    public static class Snippets", "    {"]
    for group, codes in groups.items():
        lines += [f"        public static unsafe void {group.capitalize()}()", "        {"]
        if group in preludes:
            lines.append("            " + preludes[group])
        for code in codes:
            lines += ["            " + line for line in code.split("\n")]
        lines += ["        }", ""]
    lines += ["    }", "}"]
    return "\n".join(lines), len(types) + sum(len(c) for c in groups.values())


def compile_snippets(page, project, editor, work):
    source, count = snippet_source(page)
    source_path = os.path.join(work, "GuideSnippets.cs")
    open(source_path, "w", encoding="utf-8").write(source)

    data = os.path.join(editor, "Data")
    assemblies = os.path.join(project, "Library", "ScriptAssemblies")
    references = [os.path.join(assemblies, name) for name in
                  ("Saesentsessis.Collections.dll", "Unity.Collections.dll", "Unity.Burst.dll", "Unity.Mathematics.dll")]
    references += glob.glob(os.path.join(data, "Managed", "UnityEngine", "*.dll"))
    references.append(os.path.join(data, "NetStandard", "ref", "2.1.0", "netstandard.dll"))
    missing = [path for path in references if os.path.exists(path) == False]
    if missing:
        sys.exit("Missing references (open the development project in Unity once):\n  " + "\n  ".join(missing))

    response = [f'-out:"{os.path.join(work, "GuideSnippets.dll")}"', "-target:library", "-unsafe", "-nologo",
                "-langversion:9.0", "-nostdlib", "-define:ENABLE_UNITY_COLLECTIONS_CHECKS"]
    response += [f'-r:"{path}"' for path in references] + [f'"{source_path}"']
    response_path = os.path.join(work, "snippets.rsp")
    open(response_path, "w", encoding="utf-8").write("\n".join(response))

    result = subprocess.run([os.path.join(data, "NetCoreRuntime", "dotnet.exe"),
                             os.path.join(data, "DotNetSdkRoslyn", "csc.dll"), f"@{response_path}"],
                            capture_output=True, text=True)
    if result.returncode != 0:
        sys.exit(f"The guide's code doesn't compile ({source_path}):\n{result.stdout}{result.stderr}")
    print(f"Compiled {count} code blocks")


def print_pdf(page, chrome, work):
    version = json.load(open(os.path.join(PACKAGE, "package.json"), encoding="utf-8"))["version"]
    page_path = os.path.join(work, "guide.html")
    open(page_path, "w", encoding="utf-8").write(page.replace("{{VERSION}}", version))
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
    args = parser.parse_args()

    page = open(SOURCE, encoding="utf-8").read()
    with tempfile.TemporaryDirectory() as work:
        if args.skip_compile == False:
            compile_snippets(page, args.project, args.editor or default_editor(args.project), work)
        print_pdf(page, args.chrome, work)


if __name__ == "__main__":
    main()

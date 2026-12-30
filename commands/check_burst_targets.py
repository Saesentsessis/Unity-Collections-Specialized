"""Compiles the test jobs with Burst for phones and PCs and looks for code that always aborts.

Usage:
    python commands/check_burst_targets.py [--project <Unity project>] [--editor <Unity Editor folder>] [--targets ARMV8A_AARCH64,...]

Why: the Editor runs x86 code only. A check of the instruction set that Burst misunderstands leaves "burst_abort" in place
of everything behind it, on one kind of CPU: `if (IsSse2Supported == false) Thread.MemoryBarrier();` did that to
WriterGates.TryEnter on ARM while every test passed. Correct jobs contain no abort here, because safety checks are off.

Also checked: on ARM the jobs that lock a WriterGates gate have the memory barrier it needs.

What counts is what the jobs in Tests/Runtime call: give new Burst code a job there. The project must have compiled its scripts
after the last change (a test run does it) and needs the package's tests ("testables"). Works with Burst 2.0, which comes with
the Editor (6000.7 on). Exit code 1 if anything is wrong. Takes about 20 seconds.
"""
import argparse
import concurrent.futures
import glob
import os
import re
import shutil
import subprocess
import sys
import tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ASSEMBLY = "Saesentsessis.Collections.Tests"
PLATFORMS = {"ARMV8A_AARCH64": "Android", "ARMV9A": "Android", "ARMV7A_NEON32": "Android", "X64_SSE2": "Windows", "AVX2": "Windows"}
BARRIER_JOBS = ("CountJob", "OwnJob")

# Not a job's code: Burst's set-up, and the addresses of Unity's functions ("..._Ptr"), which lie next to that of the abort.
SETUP = re.compile(r"^burst[._]|_Ptr$")
LABEL = re.compile(r'^"?([^\s"][^"]*?)"?:\s*(?:(?://|#|@).*)?$')


def default_editor(project):
    text = open(os.path.join(project, "ProjectSettings", "ProjectVersion.txt"), encoding="utf-8").read()
    return f"C:/Program Files/Unity/Hub/Editor/{re.search(r'm_EditorVersion: (.+)', text).group(1).strip()}/Editor"


def dump(target, assemblies, editor, work):
    """The assembly text of every job for one target."""
    data = os.path.join(editor, "Data")
    folder = os.path.join(work, target)
    os.makedirs(os.path.join(folder, "tmp"))
    mono = os.path.join(data, "MonoBleedingEdge", "lib", "mono", "unityjit-win32")
    options = [f"--platform={PLATFORMS[target]}", f"--target={target}", f"--root-assembly={assemblies}/{ASSEMBLY}.dll"]
    options += [f"--assembly-folder={path}" for path in (assemblies, os.path.join(data, "Managed", "UnityEngine"), os.path.join(data, "Managed"),
                                                        mono, os.path.join(mono, "Facades"))]
    options += ["--global-safety-checks-setting=Off", "--opt-level=2", "--float-mode=Fast", "--debug=LineOnly", "--dump=Asm",
                f"--output={folder}/lib_burst_generated", f"--temp-folder={folder}/tmp", f"--cache-directory={folder}/cache"]
    response = os.path.join(folder, "bcl.rsp")
    open(response, "w", encoding="utf-8").write("\n".join(option.replace("\\", "/") for option in options))
    environment = dict(os.environ)
    environment.setdefault("ANDROID_NDK_ROOT", os.path.join(data, "PlaybackEngines", "AndroidPlayer", "NDK"))

    # Runs in its own folder: Burst may write a cache into the current one.
    result = subprocess.run([os.path.join(data, "DotNetSdk", "dotnet.exe"), os.path.join(data, "Tools", "Burst", "Client", "bcl", "bcl.dll"),
                             "@" + response], cwd=folder, env=environment, capture_output=True, text=True, encoding="utf-8", errors="replace")
    return result.stdout + result.stderr


def functions(text):
    """Name and lines of every function."""
    name, lines = None, []
    for line in text.split("\n"):
        match = None if line[:1] in ("", "\t", " ") or line.startswith(".L") else LABEL.match(line)
        if match:
            if name:
                yield name, lines
            name, lines = match.group(1), []
        elif name:
            lines.append(line)
    if name:
        yield name, lines


def problems(target, text, expected):
    found = sorted({line.strip()[:200] for line in text.split("\n") if re.search(r"\berror\b.*BC\d{4}|\bBC\d{4}\b.*error", line)})
    jobs = set()
    has_barrier = set()
    for name, lines in functions(text):
        if SETUP.search(name):
            continue

        job = next((job for job in expected if re.search(rf"\b{job}\b", name)), None)
        if job:
            jobs.add(job)
            if any(re.match(r"\s+dmb\b", line) for line in lines):
                has_barrier.add(job)

        if any("burst_abort" in line for line in lines):
            found.append(f"burst_abort in {name[:160]}")

    if expected - jobs:
        found.append(f"Not compiled, so not checked: {', '.join(sorted(expected - jobs))}")
    if target.startswith("ARM"):
        found += [f"No memory barrier in {job}" for job in BARRIER_JOBS if job in jobs and job not in has_barrier]
    return found, len(jobs)


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--project", default=os.path.join(ROOT, "Unity-Collections-Specialized"))
    parser.add_argument("--editor", default=None, help="Unity Editor folder (default: the project's version in the Hub)")
    parser.add_argument("--targets", default=",".join(PLATFORMS))
    args = parser.parse_args()
    editor = args.editor or default_editor(args.project)
    scripts = os.path.join(args.project, "Library", "ScriptAssemblies")
    if not os.path.exists(os.path.join(scripts, ASSEMBLY + ".dll")):
        sys.exit(f"{scripts} has no {ASSEMBLY}.dll: run the tests in this project once.")

    # Every job of the tests, by its attribute; a dump without one of them must not pass.
    tests = os.path.join(ROOT, "Unity-Collections-Specialized", "Assets", "root", "Tests", "Runtime", "*.cs")
    expected = set()
    for path in glob.glob(tests):
        expected |= set(re.findall(r"\[BurstCompile[^\]]*\]\s+(?:private|internal|public) (?:unsafe )?struct (\w+)", open(path, encoding="utf-8-sig").read()))

    failed = False
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as work:
        assemblies = os.path.join(work, "assemblies").replace("\\", "/")
        shutil.copytree(scripts, assemblies, ignore=lambda _, names: [name for name in names if not name.endswith(".dll")])
        packages = os.path.join(args.project, "Library", "PackageCache")
        for pattern in ("com.unity.collections@*/**/Unity.Collections.LowLevel.ILSupport.dll", "com.unity.ext.nunit@*/**/nunit.framework.dll"):
            matches = glob.glob(os.path.join(packages, pattern), recursive=True)
            if not matches:
                sys.exit(f"{packages} has no {pattern}")
            shutil.copy(matches[0], assemblies)

        targets = args.targets.split(",")
        with concurrent.futures.ThreadPoolExecutor(3) as pool:
            for target, text in zip(targets, pool.map(lambda target: dump(target, assemblies, editor, work), targets)):
                found, count = problems(target, text, expected)
                failed |= bool(found)
                print(f"{target}: {count} jobs, " + ("ok" if not found else "WRONG"))
                for line in found:
                    print("    " + line)
                if count == 0:
                    print("    " + text[-600:])
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()

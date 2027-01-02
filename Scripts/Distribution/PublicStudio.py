# SPDX-License-Identifier: GPL-3.0-or-later
"""Build a runtime for the public Studio from existing local dependencies, without modifying them."""
import argparse
import ast
import shutil
from pathlib import Path

ENGINE = "Engine/resources/app"
MODULES = {
    "service.py", "worker.py", "native_dds.py", "epreuve.py",
    "lot002/moteur.py", "lot002/projection.py", "lot002/protection.py",
    "lot003a/scene.py", "lot003a/engine.py", "lot003a/opencl.py",
    "lot003a/cpu.dll", "lot003a/projection.cl", "lot003b/build/perspective.dll",
    "lot003b/document.py", "lot003b/graphics.py", "lot003b/studio.py", "lot003b/projectors.py",
    "outils/LICENSE", "outils/src/acgltf/__init__.py", "outils/src/acgltf/convert.py", "outils/src/acgltf/kn5.py"
}
EMPTY = ("Parc-local/profiles.json", ENGINE+"/profiles.json", ENGINE+"/catalogue.json")
EXCLUDE = {"__pycache__", "tests", "test", "testing-data", "benchmarks", "examples-data", "turtledemo", "__phello__"}


def keep_dependency(name):
    return not (EXCLUDE.intersection(name.parts) or name.suffix.lower() in {".pdb",".pyc"} or
                (name.suffix.lower()==".lib" and name.name.lower()!="copying.lib") or
                name.name.startswith(("_test", "_ctypes_test.")) or "_tests.cp312-" in name.name or
                name.name in ("conftest.py", "__hello__.py"))


def public_code(name, text):
    # Keep the original module bodies and comments. Only omit standalone laboratory entry points.
    tree = ast.parse(text)
    lines = text.splitlines(keepends=True)
    if name == "epreuve.py":
        fn, = [node for node in tree.body if isinstance(node, ast.FunctionDef) and node.name == "occupancy"]
        text = "import numpy as np\nfrom engine import affine\n\n" + "".join(lines[fn.lineno-1:fn.end_lineno])
    elif name == "service.py":
        nodes = []
        for node in tree.body:
            if isinstance(node, ast.FunctionDef) and node.name == "command":
                break
            if isinstance(node, ast.ImportFrom) and node.module in {"http.server", "threading"}:
                continue
            if isinstance(node, ast.Assign) and ast.unparse(node.targets[0]) == "command_lock":
                continue
            if not nodes or node.lineno > nodes[-1].end_lineno:
                nodes.append(node)
        text = "".join("".join(lines[n.lineno-1:n.end_lineno]) for n in nodes)
    elif name == "worker.py":
        for node in ast.walk(tree):
            if isinstance(node, ast.FunctionDef) and node.name == "prepare" or (
                    isinstance(node, ast.If) and ast.unparse(node.test) == "q['op'] == 'reference'"):
                lines[node.lineno-1:node.end_lineno] = [""] * (node.end_lineno-node.lineno+1)
        if isinstance(tree.body[-1], ast.If) and tree.body[-1].orelse:
            entry = tree.body[-1]
            if ast.unparse(entry.test) != "sys.argv[1] == 'prepare'":
                raise ValueError("Unexpected worker entry point")
            lines[entry.lineno-1:entry.orelse[0].lineno-1] = ["if __name__ == '__main__':\n"]
        text = "".join(lines)
    elif name == "lot003a/scene.py":
        for node in ast.walk(tree):
            if isinstance(node, ast.ImportFrom) and node.module == "essais":
                lines[node.lineno-1] = ""
            if isinstance(node, ast.If) and ast.unparse(node.test) == "synthetic":
                replacement = ["    s,others,digest=load_gt(path)\n"] if node.orelse else [""]
                lines[node.lineno-1:node.end_lineno] = replacement + [""] * (node.end_lineno-node.lineno)
        text = "".join(lines).replace("def model(synthetic=False, edits=None, path=GLB):", "def model(edits=None, path=GLB):")
    compile(text, name, "exec")
    if any(token in text for token in ("import P, UV", "temoins.json", "class Handler(", "def prepare():")) and name in {
            "service.py","worker.py","lot003a/scene.py"}:
        raise ValueError(name)
    return text


def stage(source, output):
    output.mkdir(parents=True, exist_ok=False)
    def copy(rel):
        target = output/rel
        target.parent.mkdir(parents=True, exist_ok=True)
        origin = source/rel
        if not origin.resolve(strict=True).is_relative_to(source):
            raise ValueError(str(origin))
        if rel.startswith(ENGINE+"/") and rel[len(ENGINE)+1:] in MODULES and origin.suffix == ".py":
            code = public_code(rel[len(ENGINE)+1:], origin.read_text("utf-8-sig"))
            target.write_text(code, encoding="utf-8", newline="\n")
        else:
            shutil.copyfile(origin, target)
    for sub in ("Notices", "Parc-local/three", ENGINE+"/licences", ENGINE+"/python"):
        for path in (source/sub).rglob("*"):
            if not path.is_file() or not keep_dependency(path.relative_to(source)):
                continue
            if path.name == "Studio007C.md":
                continue
            copy(path.relative_to(source).as_posix())
    for name in sorted(MODULES):
        copy(ENGINE+"/"+name)
    for name in ("license.txt", "materiaux.js", "courtyard.exr", "studio.exr"):
        copy("Parc-local/"+name)
    for rel in EMPTY:
        (output/rel).write_bytes(b"{}\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    stage(args.source.resolve(), args.output.resolve())

"""Convert .DocGOST, .sGOST or .ddGOST using the adjacent DocGOST2 executable."""
import argparse, os, subprocess
from pathlib import Path
p = argparse.ArgumentParser()
p.add_argument("source", type=Path)
p.add_argument("target", nargs="?", type=Path)
a = p.parse_args()
target = a.target
if a.source.suffix.lower() in (".docgost", ".docgost2"):
    if target is None:
        target = a.source.with_suffix(".DocGOST2")
    elif target.suffix.lower() == ".docgost":
        target = target.with_suffix(".DocGOST2")
    elif target.suffix.lower() != ".docgost2":
        target = Path(str(target) + ".DocGOST2")
elif target is None:
    target = a.source.with_suffix(".xml")

exe = Path(__file__).resolve().with_name("DocGOST2.exe" if os.name=="nt" else "DocGOST2")
if not exe.exists() and exe.parent.name == "Data":
    exe = exe.parent.parent / exe.name
subprocess.run([exe, "convert", a.source, target], check=True)
print(target)

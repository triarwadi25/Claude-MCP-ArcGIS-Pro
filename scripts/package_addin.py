#!/usr/bin/env python3
"""Mengemas add-in ArcGIS Pro menjadi file .esriAddinX (ZIP: Config.daml, Images/, install/*.dll)."""
import argparse, os, re, sys, zipfile

p = argparse.ArgumentParser()
p.add_argument("--dll", required=True)
p.add_argument("--daml", required=True)
p.add_argument("--images", required=True)
p.add_argument("--version", required=True)
p.add_argument("--out", required=True)
a = p.parse_args()

for f in (a.dll, a.daml):
    if not os.path.isfile(f):
        sys.exit(f"File tidak ditemukan: {f}")

daml = open(a.daml, encoding="utf-8").read()
daml, n = re.subn(r'(<AddInInfo\b[^>]*?\sversion=")[^"]*(")', r'\g<1>' + a.version + r'\g<2>', daml, count=1)
if n != 1:
    sys.exit("Atribut version pada <AddInInfo> tidak ditemukan di Config.daml")

os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
if os.path.exists(a.out):
    os.remove(a.out)

with zipfile.ZipFile(a.out, "w", zipfile.ZIP_DEFLATED) as z:
    z.writestr("Config.daml", daml.encode("utf-8"))
    for name in sorted(os.listdir(a.images)):
        if name.lower().endswith(".png"):
            z.write(os.path.join(a.images, name), "Images/" + name)
    z.write(a.dll, "install/" + os.path.basename(a.dll))

with zipfile.ZipFile(a.out) as z:
    print("Isi", a.out)
    for i in z.infolist():
        print(f"  {i.filename}  ({i.file_size:,} bytes)")
print("Versi add-in:", a.version)

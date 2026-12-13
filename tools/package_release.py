"""python -I tools/package_release.py
Builds the mod in Release, checks the DLL has no test code, then makes the Thunderstore-format package
release/Silver_Bars-<version>.zip. It never posts anything. With --check it stops after the build and the test-code check."""
import glob, json, os, re, struct, subprocess, sys, zipfile

R = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
at = lambda *p: os.path.join(R, *p)
src = at("src", "SilverBars")
version = re.search(r"<Version>([0-9.]+)</Version>", open(os.path.join(src, "SilverBars.csproj"), encoding="utf-8").read()).group(1)
assert f'Version = "{version}"' in open(os.path.join(src, "Plugin.cs"), encoding="utf-8").read(), "Plugin.cs has another version"
assert re.search(rf"^## {re.escape(version)}$", open(at("release", "CHANGELOG.md"), encoding="utf-8").read(), re.M), "no changelog entry for " + version
# A mod has to do something when it's installed
assert 'Config.Bind("General", "Enabled", true,' in open(os.path.join(src, "Plugin.cs"), encoding="utf-8").read(), "it's off by default"

manifest = {
    "name": "Silver_Bars",
    "version_number": version,
    "website_url": "https://github.com/9-7-8/LC_SilverBars",
    "description": "Silver bars worth $1 to $10,000 that always keep their value. Mods pay out in bars instead of editing credits (API: spawn bars, or have them delivered at the Company), and the store sells them at face value.",
    "dependencies": ["BepInEx-BepInExPack-5.4.2305"],
}
assert len(manifest["description"]) <= 250, len(manifest["description"])

with open(at("release", "icon.png"), "rb") as f:
    assert struct.unpack(">II", f.read(24)[16:24]) == (256, 256), "the icon must be 256x256"

dll = os.path.join(src, "bin", "Release", "netstandard2.1", "SilverBars.dll")
subprocess.run(["dotnet", "build", "-c", "Release", src, "-v", "q", "-nologo"], check=True)
for s in glob.glob(os.path.join(src, "*.cs")) + [os.path.join(src, "SilverBars.csproj")]:
    assert os.path.getmtime(dll) >= os.path.getmtime(s), "build again: " + os.path.basename(s) + " is newer than the DLL"

# No test harness in a release build (Thunderstore's rule).
TEST_WORDS = ("Compare", "SelfTest", "TestLog", "Smoke", "DeliveryTest")
ilspy = os.path.join(os.path.expanduser("~"), ".dotnet", "tools", "ilspycmd")
listing = subprocess.run([ilspy, "-l", "c", dll], capture_output=True, text=True, check=True).stdout
classes = [l.split(None, 1)[1] for l in listing.splitlines() if l.startswith("Class ")]
assert "SilverBars.Plugin" in classes, "ilspycmd listed no classes: " + listing
test_code = [c for c in classes if any(w in c for w in TEST_WORDS)]
assert not test_code, "the release DLL has test code: " + ", ".join(test_code)
# and in the decompiled code: no test flags
code = subprocess.run([ilspy, dll], capture_output=True, text=True, encoding="utf-8")
assert code.returncode == 0 and "class Plugin" in code.stdout, "ilspycmd could not decompile the DLL: " + code.stderr[-300:]
found = sorted(set(re.findall(r"--sb-delivery-test|DeliveryTest|SelfTest|SVB ", code.stdout)))
assert not found, "the release DLL has test code in it: " + ", ".join(found)
print("no test code in the release DLL (" + str(len(classes)) + " classes)")
if "--check" in sys.argv: sys.exit(0)

out = at("release", f"Silver_Bars-{version}.zip")
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    z.writestr("manifest.json", json.dumps(manifest, indent=2))
    for name in ("icon.png", "README.md", "CHANGELOG.md"): z.write(at("release", name), name)
    z.write(at("LICENSE"), "LICENSE")
    z.write(dll, "BepInEx/plugins/SilverBars/SilverBars.dll")
    z.write(dll[:-4] + ".xml", "BepInEx/plugins/SilverBars/SilverBars.xml")   # the API's docs, for modders' editors
print("PACKAGE", out, os.path.getsize(out) // 1024, "KB; description", len(manifest["description"]), "characters")
expected = {"manifest.json", "icon.png", "README.md", "CHANGELOG.md", "LICENSE", "BepInEx/plugins/SilverBars/SilverBars.dll", "BepInEx/plugins/SilverBars/SilverBars.xml"}
with zipfile.ZipFile(out) as z:
    assert set(z.namelist()) == expected, z.namelist()   # nothing from the game or other mods
    for i in z.infolist():
        print("  ", i.filename, i.file_size)
        data = z.read(i).lower()
        for word in (b"is" + b"abe", b"ix" + b"ora", b"herr" + b"ick"):
            assert word not in data and word.decode().encode("utf-16-le") not in data, (i.filename, "contains a private name")
print("no private names in the package")

#!/usr/bin/env python3
"""Sets the version of Carry-on Editor everywhere it appears.
Usage: python3 tools/make-version.py 3.0.1
Then commit and push: GitHub builds the setup program and publishes the release, and
installed copies pick it up within a few hours."""
import os, re, sys

if len(sys.argv) != 2 or not re.fullmatch(r'\d+\.\d+\.\d+', sys.argv[1]):
    sys.exit('The version must look like 3.0.1')
v = sys.argv[1]
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
edits = [
    ('src/CarryOnEditor/CarryOnEditor.csproj', r'<Version>[0-9.]+</Version>', '<Version>%s</Version>' % v),
    ('src/CarryOnEditor/app.manifest', r'version="[0-9.]+" name="CarryOnEditor.app"', 'version="%s.0" name="CarryOnEditor.app"' % v),
    ('installer/CarryOnEditorSetup.nsi', r'!define APPVER "[0-9.]+"', '!define APPVER "%s"' % v),
]
for rel, pat, rep in edits:
    p = os.path.join(root, rel)
    t = open(p, encoding='utf-8').read()
    t2, n = re.subn(pat, rep, t)
    if n != 1:
        sys.exit("Couldn't find the version in " + rel)
    open(p, 'w', encoding='utf-8', newline='').write(t2)
print('Version set to', v)

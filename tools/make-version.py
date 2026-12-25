#!/usr/bin/env python3
"""Writes version.json, the list the app's updater reads.

Run it from the repo folder after changing the program, then commit and push:
    python3 tools/make-version.py 2.0.1

Every laptop with an older version installs the new one within a few hours (when the app
is closed). Only the files listed here are ever updated. Articles, settings and voice.txt
on the laptop are never touched.
"""
import hashlib, json, os, sys

FILES = ['Common.ps1', 'ChatGPTEditor.ps1', 'Background.ps1', 'instructions.txt']

def main():
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    if len(sys.argv) != 2:
        sys.exit('Usage: python3 tools/make-version.py <new version, e.g. 2.0.1>')
    version = sys.argv[1]
    parts = version.split('.')
    if not (2 <= len(parts) <= 4 and all(p.isdigit() for p in parts)):
        sys.exit('The version must look like 2.0.1')
    # Keep the version in Common.ps1 the same as the one in version.json.
    common = os.path.join(root, 'Common.ps1')
    text = open(common, encoding='utf-8').read()
    import re
    text, n = re.subn(r"\$ProgramVersion = '[0-9.]+'", "$ProgramVersion = '%s'" % version, text)
    if n != 1:
        sys.exit("Couldn't find $ProgramVersion in Common.ps1")
    with open(common, 'w', encoding='utf-8', newline='') as f:
        f.write(text)
    nsi = os.path.join(root, 'installer', 'CarryOnEditorSetup.nsi')
    if os.path.exists(nsi):
        t = open(nsi, encoding='utf-8').read()
        t = re.sub(r'!define APPVER "[0-9.]+"', '!define APPVER "%s"' % version, t)
        with open(nsi, 'w', encoding='utf-8', newline='') as f:
            f.write(t)
    files = []
    for name in FILES:
        with open(os.path.join(root, name), 'rb') as f:
            files.append({'path': name, 'sha256': hashlib.sha256(f.read()).hexdigest()})
    with open(os.path.join(root, 'version.json'), 'w', encoding='utf-8', newline='\n') as f:
        json.dump({'version': version, 'files': files}, f, indent=2)
        f.write('\n')
    print('version.json written for', version)

if __name__ == '__main__':
    main()

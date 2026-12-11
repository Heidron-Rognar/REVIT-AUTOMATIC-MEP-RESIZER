"""Tests MepResizerUpdate.ps1 against a local stand-in for the GitHub releases API.

Usage: python .github/test/updater_test.py <case> [--shell pwsh|powershell]

The cases build on each other and are meant to run in this order:

    install      fresh install into an empty add-ins folder
    uptodate     a second run finds nothing to do
    decline      a newer release, the answer is n
    accept       a newer release, the answer is y
    selfupdate   a newer updater in the release replaces the one that is running

The packages are the zips built by the workflow (artifacts/MepResizer-R<version>.zip).
"""

import argparse
import http.server
import json
import os
import pathlib
import re
import shutil
import subprocess
import sys
import tempfile
import threading
import zipfile

ROOT = pathlib.Path(__file__).resolve().parents[2]
REPOSITORY = 'Heidron-Rognar/REVIT-AUTOMATIC-MEP-RESIZER'
PORT = 8765
BASE = f'http://127.0.0.1:{PORT}'

WORK = pathlib.Path(tempfile.gettempdir()) / 'mep-resizer-updater-test'
ADDINS = WORK / 'Addins'
USER_FOLDER = WORK / 'updater'
UPDATER = ROOT / 'MepResizerUpdate.ps1'

TAG = ''
FILES = {}
NEXT_FILES = {}
BASE_VERSION = ''
NEXT_VERSION = ''


class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):  # noqa: N802 - the name is fixed by http.server
        if self.path == f'/repos/{REPOSITORY}/releases/latest':
            body = json.dumps({
                'tag_name': TAG,
                'assets': [
                    {
                        'name': name,
                        'browser_download_url': f'{BASE}/files/{name}',
                        'url': f'{BASE}/files/{name}',
                        'size': path.stat().st_size,
                    }
                    for name, path in FILES.items()
                ],
            }).encode('utf-8')
            self.respond(body, 'application/json')
            return

        match = re.fullmatch(r'/files/(.+)', self.path)
        if match and match.group(1) in FILES:
            self.respond(FILES[match.group(1)].read_bytes(), 'application/octet-stream')
            return

        self.send_error(404)

    def respond(self, body, content_type):
        self.send_response(200)
        self.send_header('Content-Type', content_type)
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *args):
        pass


def fail(title, body=''):
    """Reports the failure; on GitHub Actions as an annotation, so it shows on the run."""
    body = str(body)
    if os.environ.get('GITHUB_ACTIONS'):
        # Newlines have to be escaped, or the annotation keeps only the first line.
        body = body.replace('%', '%25').replace('\r', '%0D').replace('\n', '%0A')
        for start in range(0, max(len(body), 1), 6000):
            print(f'::error title={title}::{body[start:start + 6000]}')
    else:
        print(f'{title}: {body}')
    sys.exit(1)


def describe(process):
    return (f'exit code {process.returncode}\n'
            f'--- stdout ---\n{process.stdout}\n'
            f'--- stderr ---\n{process.stderr}')


def run_updater(shell, script, arguments, answer=None):
    command = [shell, '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', str(script)] + arguments
    try:
        return subprocess.run(command, input=answer, capture_output=True, text=True,
                              encoding='utf-8', errors='replace', timeout=600)
    except subprocess.TimeoutExpired:
        fail('Updater timed out', ' '.join(command))


def expect_success(process, what):
    if process.returncode != 0:
        fail(f'{what}: unexpected exit code', describe(process))


def installed_version(revit):
    file = ADDINS / revit / 'MepResizer.version.txt'
    return file.read_text(encoding='utf-8-sig').strip() if file.exists() else None


def expect_installed(revit, version):
    folder = ADDINS / revit
    for name in ('MepResizer.addin', 'MepResizer.Revit.dll', 'MepResizer.Core.dll',
                 'Resources/SizePipes32.png', 'Resources/SizeDucts32.png', 'Resources/RuleSets32.png'):
        if not (folder / name).exists():
            fail(f'Revit {revit}: {name} was not installed')
    if installed_version(revit) != version:
        fail(f'Revit {revit}: wrong version', f'expected {version}, found {installed_version(revit)}')


def check_updater_package():
    """The zip the workflow packs has to be named like the one the updater looks for."""
    packages = sorted((ROOT / 'artifacts').glob('MepResizerUpdate-*.zip'))
    if len(packages) != 1:
        fail('updater package: expected one artifacts/MepResizerUpdate-*.zip, found '
             + ', '.join(package.name for package in packages))

    name = packages[0].name
    match = re.fullmatch(r'MepResizerUpdate-v?(\d+)\.zip', name)
    if not match:
        fail(f'updater package: {name} is not named MepResizerUpdate-v<number>.zip')

    script = UPDATER.read_text(encoding='utf-8-sig')
    current = re.search(r'^\$UpdaterVersion = (\d+)', script, re.M)
    if not current or int(current.group(1)) != int(match.group(1)):
        fail(f'updater package: {name} does not match the $UpdaterVersion of the script')

    with zipfile.ZipFile(packages[0]) as archive:
        names = set(archive.namelist())
    for required in ('MepResizerUpdate.ps1', 'update.cmd'):
        if required not in names:
            fail(f'updater package: {name} does not contain {required}')


def read_package_version(path):
    with zipfile.ZipFile(path) as archive:
        return archive.read('MepResizer.version.txt').decode('utf-8-sig').strip()


def repack(source, target, version):
    """Copies a package with another version in MepResizer.version.txt."""
    with zipfile.ZipFile(source) as old, zipfile.ZipFile(target, 'w', zipfile.ZIP_DEFLATED) as new:
        for item in old.infolist():
            data = old.read(item.filename)
            if item.filename == 'MepResizer.version.txt':
                data = version.encode('ascii')
            new.writestr(item, data)


def make_updater_zip(path, version):
    script = UPDATER.read_text(encoding='utf-8-sig')
    patched, count = re.subn(r'^\$UpdaterVersion = \d+', f'$UpdaterVersion = {version}', script,
                             count=1, flags=re.M)
    if count != 1:
        fail('The updater has no $UpdaterVersion line')

    with zipfile.ZipFile(path, 'w', zipfile.ZIP_DEFLATED) as archive:
        archive.writestr('MepResizerUpdate.ps1', patched)
        archive.write(ROOT / 'update.cmd', 'update.cmd')


def case_install(shell):
    shutil.rmtree(ADDINS, ignore_errors=True)
    process = run_updater(shell, UPDATER, ['-ApiUrl', BASE, '-AddinsRoot', str(ADDINS),
                                           '-Versions', '2024,2026', '-Yes'])
    expect_success(process, 'install')
    expect_installed('2024', BASE_VERSION)
    expect_installed('2026', BASE_VERSION)
    if (ADDINS / '2022').exists():
        fail('install: a version that was not asked for was installed')


def case_uptodate(shell):
    process = run_updater(shell, UPDATER, ['-ApiUrl', BASE, '-AddinsRoot', str(ADDINS), '-Yes'])
    expect_success(process, 'up to date')
    if 'already installed' not in process.stdout:
        fail('up to date: the updater did not report that it is up to date', describe(process))
    expect_installed('2024', BASE_VERSION)


def case_decline(shell):
    global TAG
    TAG = 'v' + NEXT_VERSION
    FILES.update(NEXT_FILES)

    process = run_updater(shell, UPDATER, ['-ApiUrl', BASE, '-AddinsRoot', str(ADDINS)], answer='n\n')
    expect_success(process, 'decline')
    if 'Nothing was changed.' not in process.stdout:
        fail('decline: the updater did not report that nothing was changed', describe(process))
    expect_installed('2024', BASE_VERSION)
    expect_installed('2026', BASE_VERSION)


def case_accept(shell):
    global TAG
    TAG = 'v' + NEXT_VERSION
    FILES.update(NEXT_FILES)

    backup_root = pathlib.Path(os.environ.get('LOCALAPPDATA', str(WORK))) / 'MepResizer' / 'backup'
    before = set(backup_root.iterdir()) if backup_root.exists() else set()

    process = run_updater(shell, UPDATER, ['-ApiUrl', BASE, '-AddinsRoot', str(ADDINS)], answer='y\n')
    expect_success(process, 'accept')
    expect_installed('2024', NEXT_VERSION)
    expect_installed('2026', NEXT_VERSION)

    if not backup_root.exists() or not set(backup_root.iterdir()) - before:
        fail('accept: the previous installation was not backed up', describe(process))


def case_selfupdate(shell):
    shutil.rmtree(ADDINS, ignore_errors=True)
    shutil.rmtree(USER_FOLDER, ignore_errors=True)
    USER_FOLDER.mkdir(parents=True)
    shutil.copy(UPDATER, USER_FOLDER / 'MepResizerUpdate.ps1')
    shutil.copy(ROOT / 'update.cmd', USER_FOLDER / 'update.cmd')

    newer = WORK / 'MepResizerUpdate-v2.zip'
    make_updater_zip(newer, 2)
    FILES[newer.name] = newer

    process = run_updater(shell, USER_FOLDER / 'MepResizerUpdate.ps1',
                          ['-ApiUrl', BASE, '-AddinsRoot', str(ADDINS), '-Versions', '2026', '-Yes'])
    expect_success(process, 'self-update')
    expect_installed('2026', BASE_VERSION)

    replaced = (USER_FOLDER / 'MepResizerUpdate.ps1').read_text(encoding='utf-8-sig')
    if not re.search(r'^\$UpdaterVersion = 2\s*$', replaced, re.M):
        fail('self-update: the updater in the user folder was not replaced', describe(process))
    if (USER_FOLDER / 'MepResizerUpdate-v2.zip').exists():
        fail('self-update: the downloaded zip was left next to the updater', describe(process))


def main():
    global TAG, BASE_VERSION, NEXT_VERSION

    parser = argparse.ArgumentParser()
    parser.add_argument('case', choices=['install', 'uptodate', 'decline', 'accept', 'selfupdate'])
    parser.add_argument('--shell', default='pwsh')
    options = parser.parse_args()

    if shutil.which(options.shell) is None:
        fail(f'The shell {options.shell} is not available')

    WORK.mkdir(parents=True, exist_ok=True)

    for revit in ('2022', '2023', '2024', '2025', '2026', '2027'):
        package = ROOT / 'artifacts' / f'MepResizer-R{revit}.zip'
        if not package.exists():
            fail(f'The package {package} is missing')
        FILES[package.name] = package

    check_updater_package()

    BASE_VERSION = read_package_version(FILES['MepResizer-R2026.zip'])
    NEXT_VERSION = BASE_VERSION + '.1'
    TAG = 'v' + BASE_VERSION

    (WORK / 'next').mkdir(exist_ok=True)
    for name, path in FILES.items():
        target = WORK / 'next' / name
        repack(path, target, NEXT_VERSION)
        NEXT_FILES[name] = target

    server = http.server.ThreadingHTTPServer(('127.0.0.1', PORT), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()

    try:
        {
            'install': case_install,
            'uptodate': case_uptodate,
            'decline': case_decline,
            'accept': case_accept,
            'selfupdate': case_selfupdate,
        }[options.case](options.shell)
    finally:
        server.shutdown()

    print(f'{options.case} ({options.shell}): OK')


if __name__ == '__main__':
    main()

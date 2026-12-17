import argparse
import ctypes
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import tarfile
import tempfile
import zipfile


ROOT = Path(__file__).resolve().parents[1]
VIEWER = ROOT / 'RCT3DViewer'
OPENRCT2 = ROOT / 'OpenRCT2'
BUILD_ONLY_SUFFIXES = {'.pdb', '.exp', '.lib'}
FORBIDDEN_NAMES = {'openrct2-data', 'g1.dat', 'csg1.dat', 'csg1i.dat', 'openrct2.exe', 'openrct2',
                   'ui-sprites.png', 'ui-sprites.json'}
RUNTIME_LIBRARIES = {'system.private.corelib.dll'} | {
    filename
    for library in ('coreclr', 'clrjit', 'hostfxr', 'hostpolicy')
    for filename in (f'{library}.dll', f'lib{library}.so')
}
NOTICE_NAME = re.compile(r'^copyright$|license|licence|notice', re.IGNORECASE)


def verify_publish(publish, app, adapter):
    config = publish / 'RCT3D-Viewer.runtimeconfig.json'
    for path in (app, adapter, publish / 'RCT3D-Viewer.dll', config):
        if not path.is_file() or not path.stat().st_size:
            raise ValueError(f'Missing or empty publish file: {path}')
    runtime = json.loads(config.read_text(encoding='utf-8-sig'))['runtimeOptions']
    frameworks = [runtime.get('framework', {}), *runtime.get('frameworks', [])]
    if 'includedFrameworks' in runtime or not any(
        framework.get('name') == 'Microsoft.NETCore.App'
        and re.fullmatch(r'10\.\d+\.\d+', framework.get('version', ''))
        for framework in frameworks
    ):
        raise ValueError(f'Expected an external Microsoft.NETCore.App 10 framework in {config}')
    vehicles = publish / 'Assets' / 'vehicle'
    if not any(path.is_file() and path.stat().st_size for path in vehicles.glob('*/data.json')):
        raise ValueError(f'Expected at least one non-empty vehicle definition matching {vehicles / "*" / "data.json"}')

    shaders = VIEWER / 'Shaders'
    sources = sorted(shaders.rglob('*.slang'))
    if not sources:
        raise ValueError(f'No shader sources found in {shaders}')
    for source in sources:
        text = source.read_text(encoding='utf-8-sig')
        if re.search(r'^\s*(public\s+)?module\s', text, re.MULTILINE):
            continue
        stages = ('comp',) if re.search(r'\[shader\("compute"\s*\)\]', text) else ('vert', 'frag')
        for stage in stages:
            path = publish / 'Shaders' / source.relative_to(shaders).with_suffix(f'.{stage}.spv')
            if not path.is_file():
                raise ValueError(f'Missing compiled shader: {path}')
            with path.open('rb') as binary:
                if binary.read(4) != b'\x03\x02\x23\x07':
                    raise ValueError(f'Invalid SPIR-V: {path}')


def collect_notices(staged, windows):
    licenses = staged / 'licenses'
    licenses.mkdir(exist_ok=True)
    shutil.copy2(ROOT / 'LICENSE.txt', licenses / 'RCT3DViewer-GPL-3.0.txt')
    shutil.copy2(OPENRCT2 / 'licence.txt', licenses / 'OpenRCT2-GPL-3.0.txt')
    shutil.copy2(ROOT / 'packaging' / 'THIRD-PARTY-NOTICES.txt', licenses)

    assets = json.loads((VIEWER / 'obj' / 'project.assets.json').read_text(encoding='utf-8-sig'))
    package_roots = [Path(path) for path in assets['packageFolders']]
    for name, metadata in assets['libraries'].items():
        if metadata['type'] != 'package':
            continue
        package = next((root / metadata['path'] for root in package_roots if (root / metadata['path']).is_dir()), None)
        if package is None:
            raise ValueError(f'Missing restored NuGet package for notice collection: {name}')
        destination = licenses / name.replace('/', '-')
        destination.mkdir(exist_ok=True)
        for path in package.iterdir():
            if path.is_file() and (NOTICE_NAME.search(path.name) or path.suffix.lower() == '.nuspec'):
                shutil.copy2(path, destination)

    if windows:
        native = OPENRCT2 / 'lib' / 'x64'
        share = native / 'share'
        if not share.is_dir():
            raise ValueError(f'Missing Windows native notice directory: {share}')
        for path in share.rglob('*'):
            if path.is_file() and NOTICE_NAME.search(path.name):
                destination = licenses / 'native' / path.relative_to(share)
                destination.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(path, destination)
        shutil.copytree(native / 'licenses', licenses / 'native-extra', dirs_exist_ok=True)


def scan_payload(publish):
    files = {}
    for path in publish.rglob('*'):
        relative = path.relative_to(publish)
        if path.name.lower() in RUNTIME_LIBRARIES:
            raise ValueError(f'Unexpected bundled .NET runtime file: {relative}')
        if (path.is_symlink() or getattr(path.lstat(), 'st_file_attributes', 0) & stat.FILE_ATTRIBUTE_REPARSE_POINT
                or path.name.lower() in FORBIDDEN_NAMES or path.suffix.lower() == '.deb'
                or path.name.lower().endswith('-setup.exe')):
            raise ValueError(f'Unexpected publish content: {relative}')
        if path.is_file():
            files[relative] = path
        elif not path.is_dir():
            raise ValueError(f'Not a regular publish file or directory: {relative}')
    return files


def verify_native(publish, app, adapter, windows):
    if windows:
        for path in (app, adapter):
            with path.open('rb') as binary:
                if binary.read(2) != b'MZ':
                    raise ValueError(f'Not a PE executable: {path}')
                binary.seek(0x3c)
                binary.seek(int.from_bytes(binary.read(4), 'little'))
                if binary.read(6) != b'PE\0\0\x64\x86':
                    raise ValueError(f'Not an x64 PE executable: {path}')
    else:
        if not app.stat().st_mode & stat.S_IXUSR:
            raise ValueError(f'Apphost is not executable: {app}')
        for path in sorted({app, *publish.rglob('*.so'), *publish.rglob('*.so.*')}):
            with path.open('rb') as binary:
                header = binary.read(20)
            if header[:6] != b'\x7fELF\x02\x01' or header[18:20] != b'\x3e\0':
                raise ValueError(f'Not an x64 ELF binary: {path}')
            result = subprocess.run(['ldd', str(path)], text=True, capture_output=True)
            if result.returncode or 'not found' in result.stdout + result.stderr:
                raise ValueError(f'Unresolved native dependencies for {path}:\n{result.stdout}{result.stderr}')

    managed = (VIEWER / 'Interop' / 'LibOpenRCT2.cs').read_text(encoding='utf-8-sig')
    native = (OPENRCT2 / 'src' / 'rct3dviewer' / 'Rct3DViewerAdapter.h').read_text(encoding='utf-8-sig')
    expected = int(re.search(r'ExpectedAbiVersion\s*=\s*(\d+)', managed)[1])
    declared = int(re.search(r'RCT3D_OPENRCT2_ABI_VERSION\s+(\d+)', native)[1])
    library = ctypes.CDLL(str(adapter))
    get_version = library.rct3d_openrct2_get_abi_version
    get_version.argtypes = []
    get_version.restype = ctypes.c_uint32
    actual = get_version()
    if not expected == declared == actual:
        raise ValueError(f'Adapter ABI mismatch: managed {expected}, header {declared}, binary {actual}')


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('publish', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('version')
    parser.add_argument('platform', choices=['windows-x64', 'linux-x64'])
    args = parser.parse_args()
    if not re.fullmatch(r'(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)', args.version):
        parser.error('Expected a three-component numeric version.')

    windows = args.platform == 'windows-x64'
    if windows != (os.name == 'nt'):
        parser.error('Run archive validation on the target operating system.')
    publish = args.publish.resolve()
    output = args.output.resolve()
    if output.is_relative_to(publish):
        parser.error('The output directory must be outside the publish tree.')
    publish_files = scan_payload(publish)
    app = publish / ('RCT3D-Viewer.exe' if windows else 'RCT3D-Viewer')
    adapter = publish / ('libopenrct2.dll' if windows else 'libopenrct2.so')
    verify_publish(publish, app, adapter)
    verify_native(publish, app, adapter, windows)
    folder = f'RCT3DViewer-{args.version}-{args.platform}'

    output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output) as temp:
        staged = Path(temp) / folder
        for relative, source in publish_files.items():
            if source.suffix.lower() not in BUILD_ONLY_SUFFIXES:
                destination = staged / relative
                destination.parent.mkdir(parents=True, exist_ok=True)
                shutil.copy2(source, destination)
        collect_notices(staged, windows)
        expected = {}
        for relative, path in scan_payload(staged).items():
            if path.suffix.lower() in BUILD_ONLY_SUFFIXES:
                raise ValueError(f'Unexpected staged build file: {relative}')
            expected[f'{folder}/{relative.as_posix()}'] = path.stat().st_size
        archive = Path(shutil.make_archive(str(Path(temp) / folder), 'zip' if windows else 'gztar', temp, folder))
        if windows:
            with zipfile.ZipFile(archive) as opened:
                entries = {item.filename: item.file_size for item in opened.infolist() if not item.is_dir()}
                if opened.testzip() is not None:
                    raise ValueError(f'Corrupt ZIP: {archive}')
        else:
            with tarfile.open(archive, 'r:gz') as opened:
                entries = {item.name: item.size for item in opened if item.isfile()}
                if not opened.getmember(f'{folder}/{app.name}').mode & stat.S_IXUSR:
                    raise ValueError('Linux archive lost the apphost executable bit.')
        if entries != expected:
            raise ValueError('Archive contents do not match the publish directory.')
        archive.replace(output / archive.name)
        print(output / archive.name)


if __name__ == '__main__':
    main()
"""Windows x64: build installers and portable packages in a temporary copy.

Run on an interactive Windows desktop with .NET 9 SDK, Python 3.10+ and Pillow.
Only release assets are copied to --out; temporary restore/build files are removed.
"""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory
import xml.etree.ElementTree as ET
import zipfile
from PIL import Image

ROOT = Path(__file__).resolve().parent
FW = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework64/v4.0.30319'
VERSION = ET.parse(ROOT / 'TimeLeaf/TimeLeaf.csproj').findtext('.//Version')


def run(*command):
    subprocess.run(command, check=True)


def publish(project, destination, *extra, self_contained=True, portable=False):
    command = ['dotnet', 'publish', project, '-c', 'Release', '--self-contained', 'true' if self_contained else 'false',
               '-r', 'win-x64', '-p:PublishSingleFile=false', '-o', str(destination), *extra]
    if portable:
        command.append('-p:PortableMode=true')
    run(*command)


def licenses(app):
    assets = json.loads(Path('../TimeLeaf/obj/project.assets.json').read_text('utf-8-sig'))
    runtime = json.loads((app / 'TimeLeaf.runtimeconfig.json').read_text('utf-8'))
    versions = {x['name']: x['version'] for x in runtime['runtimeOptions']['includedFrameworks']}
    for lib, doc, dest in [('NETCore', 'LICENSE.TXT', 'DotNet-LICENSE.txt'),
                           ('NETCore', 'THIRD-PARTY-NOTICES.TXT', 'THIRD-PARTY-NOTICES.txt'),
                           ('WindowsDesktop', 'LICENSE', 'Desktop-LICENSE.txt'),
                           ('AspNetCore', 'THIRD-PARTY-NOTICES.TXT', 'AspNet-Notices.txt'),
                           ('AspNetCore', 'LICENSE.txt', 'AspNet-LICENSE.txt')]:
        version = versions['Microsoft.' + lib + '.App']
        package = f'microsoft.{lib.lower()}.app.runtime.win-x64'
        for folder in assets['packageFolders']:
            file = Path(folder) / package / version / doc
            if file.is_file():
                shutil.copyfile(file, app / dest)
                break
        else:
            if lib != 'AspNetCore':
                raise FileNotFoundError(doc)


def add_assets(app, self_contained, portable=False):
    """Add MCP, browser extension, guides and (when bundled) runtime licenses."""
    if self_contained:
        licenses(app)
    Image.open('../TimeLeaf/leaf.ico').save('Mark.png')
    mcp = Path('mcp-build')
    if mcp.exists():
        shutil.rmtree(mcp)
    publish('../LeafMcp/LeafMcp.csproj', mcp, self_contained=self_contained, portable=portable)
    for file in mcp.rglob('*'):
        if file.is_file():
            relative = file.relative_to(mcp)
            target = app / relative
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(file, target)
    run(sys.executable, 'check_mcp.py', app / 'TimeLeaf.Mcp.exe')
    extension = app / 'BrowserExtension'
    extension.mkdir(exist_ok=True)
    for file in Path('../LeafBrowser').iterdir():
        if file.suffix in ('.json', '.png', '.js', '.html', '.css', '.svg', '.md'):
            shutil.copyfile(file, extension / file.name)
    for file in ('Guide.md', 'openapi.json'):
        shutil.copyfile(file, app / Path(file).name)
    shutil.copyfile(ROOT / 'THIRD-PARTY-NOTICES.md', app / 'THIRD-PARTY-NOTICES.md')
    shutil.copyfile(ROOT / 'SKIN_DEVELOPMENT.md', app / 'SKIN_DEVELOPMENT.md')
    if portable:
        shutil.copyfile('Portable.txt', app / 'Portable-README.txt')


def compile_wizard(name, remove=False, probe=False, no_runtime=False):
    args = ['-nologo', '-optimize+', '-codepage:65001', '-target:winexe', '-platform:x64',
            '-out:' + str(name), r'-win32icon:..\TimeLeaf\leaf.ico', '-r:System.IO.Compression.dll',
            '-r:System.Windows.Forms.dll', '-r:Microsoft.CSharp.dll', '-r:System.Xaml.dll',
            '-resource:Window.xaml,Layout', r'-resource:..\TimeLeaf\Hills.jpg,Scape',
            '-resource:Mark.png,Mark', '-resource:Inventory.txt,Inventory',
            '-resource:Inventory310.txt,OldFiles']
    for lib in ('WindowsBase', 'PresentationCore', 'PresentationFramework'):
        args.append('-r:' + str(FW / 'WPF' / (lib + '.dll')))
    args.append('-define:REMOVE' if remove else '-resource:payload.zip,Bundle')
    if no_runtime:
        args.append('-define:NO_RUNTIME')
    args.append('-define:PROBE' if probe else r'-win32manifest:..\TimeLeaf\app.manifest')
    run(FW / 'csc.exe', *args, 'Engine.cs', 'Setup.cs')
    if probe:
        run(Path(name).resolve())
    elif b'requireAdministrator' not in Path(name).read_bytes():
        raise RuntimeError('Missing elevation manifest: ' + str(name))


def build_installer(output, self_contained):
    app = Path('App')
    for item in (app, Path('payload.zip'), Path('Inventory.txt'), Path('UninstallTest.exe'), Path('SetupTest.exe')):
        if item.is_dir():
            shutil.rmtree(item)
        elif item.exists():
            item.unlink()
    publish('../TimeLeaf/TimeLeaf.csproj', app, self_contained=self_contained)
    run(FW / 'csc.exe', '-nologo', '-target:winexe', '-platform:x64',
        r'-win32icon:..\TimeLeaf\leaf.ico', r'-out:App\TimeLeaf.Start.exe', 'Start.cs')
    add_assets(app, self_contained, portable=False)
    if b'requireAdministrator' not in (app / 'TimeLeaf.exe').read_bytes():
        raise RuntimeError('Installed desktop must request administrator privileges')
    files = sorted(f for f in app.rglob('*') if f.is_file())
    Path('Inventory.txt').write_text('\n'.join(str(f.relative_to(app)) for f in files), encoding='utf8')
    compile_wizard('UninstallTest.exe', True, True)
    compile_wizard(r'App\Uninstall.exe', True)
    with zipfile.ZipFile('payload.zip', 'w', zipfile.ZIP_DEFLATED, compresslevel=5) as archive:
        for file in files + [app / 'Uninstall.exe']:
            archive.write(file, file.relative_to(app))
    compile_wizard('SetupTest.exe', False, True, not self_contained)
    suffix = '' if self_contained else '-NoRuntime'
    installer = f'TimeLeaf-Setup-{VERSION}{suffix}.exe'
    compile_wizard(installer, no_runtime=not self_contained)
    output.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(installer, output / installer)
    print('Built:', output / installer)


def build_portable(output, self_contained):
    folder = Path('portable-build')
    if folder.exists():
        shutil.rmtree(folder)
    app = folder / 'TimeLeaf'
    app.mkdir(parents=True)
    # Command-line ApplicationManifest overrides the project's installed manifest.
    publish('../TimeLeaf/TimeLeaf.csproj', app, '-p:ApplicationManifest=app.portable.manifest',
            self_contained=self_contained, portable=True)
    add_assets(app, self_contained, portable=True)
    executable = (app / 'TimeLeaf.exe').read_bytes()
    if b'requireAdministrator' in executable or b'asInvoker' not in executable:
        raise RuntimeError('Portable desktop must use asInvoker')
    if self_contained and not (app / 'coreclr.dll').is_file():
        raise RuntimeError('Bundled portable runtime missing')
    if not self_contained and (app / 'coreclr.dll').exists():
        raise RuntimeError('No-runtime portable unexpectedly contains runtime')
    suffix = 'Runtime' if self_contained else 'NoRuntime'
    package = f'TimeLeaf-Portable-{VERSION}-{suffix}.zip'
    with zipfile.ZipFile(package, 'w', zipfile.ZIP_DEFLATED, compresslevel=5) as archive:
        for file in sorted(app.rglob('*')):
            if file.is_file():
                archive.write(file, str(Path('TimeLeaf') / file.relative_to(app)))
    output.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(package, output / package)
    print('Built:', output / package)


def test_build(portable=False):
    folder = Path('TestPortable' if portable else 'Test')
    if folder.exists():
        shutil.rmtree(folder)
    extra = ['-p:MenuTest=true']
    if portable:
        extra += ['-p:ApplicationManifest=app.portable.manifest']
    publish('../TimeLeaf/TimeLeaf.csproj', folder, *extra, self_contained=False, portable=portable)
    # Give the smoke build a distinct process name so a running installed TimeLeaf
    # window cannot be mistaken for the test window during capture assertions.
    probe = folder / 'LeafSmoke.exe'
    shutil.copyfile(folder / 'TimeLeaf.exe', probe)
    run(probe.resolve(), '--test')


def build(output, test):
    if test:
        test_build(False)
        test_build(True)
    build_installer(output, True)
    build_installer(output, False)
    build_portable(output, True)
    build_portable(output, False)
    extension = Path('App') / 'BrowserExtension'
    if not extension.exists():
        extension = Path('portable-build/TimeLeaf/BrowserExtension')
    ver = json.loads((extension / 'manifest.json').read_text('utf-8'))['version']
    plugin = f'TimeLeaf-Browser-{ver}.zip'
    with zipfile.ZipFile(plugin, 'w', zipfile.ZIP_DEFLATED) as archive:
        for file in sorted(extension.iterdir()):
            archive.write(file, file.name)
    shutil.copyfile(plugin, output / plugin)
    shutil.copyfile(ROOT / 'SKIN_DEVELOPMENT.md', output / 'SKIN_DEVELOPMENT.md')
    print('Built:', output / plugin)
    export_skin(output, 'bluearchive', True)
    export_skin(output, 'endfield', False)


def export_skin(output, name, with_logo):
    source = ROOT / 'TimeLeaf' / 'Skins' / (name + '.json')
    manifest = json.loads(source.read_text('utf-8'))
    label = 'BlueArchive' if name == 'bluearchive' else 'Endfield'
    package = output / f'TimeLeaf-Skin-{label}-{VERSION}.leafskin'
    with zipfile.ZipFile(package, 'w', zipfile.ZIP_DEFLATED) as archive:
        archive.writestr('skin.json', json.dumps(manifest, ensure_ascii=False, indent=2))
        if with_logo:
            archive.write(ROOT / 'TimeLeaf' / 'BaLogo.png', 'logo.png')
    print('Built:', package)


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--out', type=Path, default=ROOT / 'dist')
    parser.add_argument('--test', action='store_true', help='Run desktop smoke tests on an interactive Windows desktop')
    args = parser.parse_args()
    dest = args.out.resolve()
    with TemporaryDirectory(prefix='.timeleaf-build-', dir=ROOT) as tmp:
        work = Path(tmp)
        for name in ('TimeLeaf', 'LeafMcp', 'LeafBrowser', 'LeafSetup'):
            shutil.copytree(ROOT / name, work / name, ignore=shutil.ignore_patterns('obj', 'bin', '__pycache__', '.vs', '_metadata', '*.log'))
        try:
            os.chdir(work / 'LeafSetup')
            build(dest, args.test)
        finally:
            os.chdir(ROOT)

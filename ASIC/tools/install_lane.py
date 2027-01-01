"""Enable the verified EDA dependency closure inside the dedicated WSL distribution."""
from foundation import *
import shlex

packages=Path('/work/packages')
manifest=packages/'ll-linux.json'
if digest(manifest)!='465303b9149517c2c99818477705d723667bc7b794d8e9c2ac239e7aca16d342':
    raise ValueError('unexpected LibreLane manifest')
release=load(manifest)
for name,entry in [('ll-config.json',release['config']),('ll-nix.tar.gz',release['layers'][0])]:
    if 'sha256:'+digest(packages/name)!=entry['digest']:
        raise ValueError(name+' failed release integrity check')
root=Path('/opt/chiplab')
dest=root/'closure'
store=Path('/nix/store')
if store.exists() and store.resolve()!=dest/'nix/store':
    raise ValueError('existing system store, use the isolated ChipLab-EDA distro')
dest.mkdir(exist_ok=True)
if not (dest/'version').exists():
    subprocess.run(['tar','--no-same-permissions','--no-same-owner','-xzf',packages/'ll-nix.tar.gz','-C',dest],check=True)
    if not (dest/'nix/store').is_dir():raise ValueError('archive has no store')
    (dest/'version').write_text('3.1.1\n')
store.parent.mkdir(exist_ok=True)
if not store.is_symlink():store.symlink_to(dest/'nix/store',target_is_directory=True)
environment=load(packages/'ll-config.json')['config']['Env']
env=dict(item.split('=',1) for item in environment)
path=':'.join(p for p in env['PATH'].split(':') if p.startswith('/nix/store/'))
pp=':'.join(p for p in env['NIX_PYTHONPATH'].split(':') if p.startswith('/nix/store/'))
(root/'tools.sh').write_text(f'''export PATH={shlex.quote(path)}:/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin
export NIX_PYTHONPATH={shlex.quote(pp)}
export LANG=C.UTF-8 LC_ALL=C.UTF-8
export PDK_ROOT=/opt/chiplab/pdk PDK=sky130A STD_CELL_LIBRARY=sky130_fd_sc_hd
export QT_QPA_PLATFORM=offscreen PYTHONDONTWRITEBYTECODE=1
export CL_WORK=/work/chiplab OMP_NUM_THREADS=8
''')
for tool in ['librelane','openroad','sta','magic','netgen','yosys','iverilog','klayout','verilator']:
    p=shutil.which(tool,path=path)
    if not p:raise ValueError(tool+' missing')
    print(tool,p)
print('The pinned EDA closure and local tools.sh are ready.')

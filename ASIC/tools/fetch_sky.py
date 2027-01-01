"""Install Ciel's SKY130A HD views and rules pinned by LibreLane 3.1.1."""
from pathlib import Path
import subprocess
from fetch_lane import fetch

VERSION='18519922fbe66f4bb44388c662ab9bb1daa19f53'
RELEASE='https://github.com/fossi-foundation/ciel-releases/releases/download/sky130-'+VERSION+'/'
ASSETS={
    'common':(6497833,'f2ee3acc6164c1d3957d65bae348e58549310d69be14cd893590ff9ad3ef3afc'),
    'sky130_fd_pr':(13862681,'393ce36f97e82b0be365a51135fd4882f6752dfaca632726e79a2b28a3158fbb'),
    'sky130_fd_sc_hd':(127124295,'fb8761e8cba5bcebde61cf24cac37af0f1c1d169a71ef09f40a678e247708168'),
    'sky130_fd_io':(115828621,'fab78c2e0c457b741b4f6b07f10f721385a2aec0ab9c42794e2237ed767ba88a'),
}
root=Path('/opt/chiplab/pdk')
root.mkdir(parents=True,exist_ok=True)
for tag,(size,sha) in ASSETS.items():
    name=tag+'.tar.zst'
    fetch(name,RELEASE+name,size,sha,jobs=3)
    subprocess.run(['tar','--zstd','--no-same-owner','--no-same-permissions','-xf',name,'-C',root,'sky130A'],check=True)
    print('Installed SKY130A',tag,flush=True)
(root/'source.rev').write_text(VERSION+'\n')

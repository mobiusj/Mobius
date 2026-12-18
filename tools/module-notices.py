"""Collect notices for modules embedded in the distributed workspace engine."""
from pathlib import Path
import os, shutil, base64, hashlib, re, zipfile, subprocess, sys, concurrent.futures
cache = Path('.build/modules')
cache.mkdir(parents=True, exist_ok=True)
modules = {}
for app in ('Mobius.Core.dll',):
    data = Path('.build/engine',app).read_bytes()
    for match in re.finditer(rb'(?:dep|=>)\t([^\s]+)\t(v[^\s]+)\t(h1:[A-Za-z0-9+/=]+)',data):
        name,version,digest = (v.decode() for v in match.groups())
        modules.setdefault((name,version,digest),set()).add(app)

def check(z, expected):
    h=hashlib.sha256()
    for item in sorted(z.namelist()):
        h.update((hashlib.sha256(z.read(item)).hexdigest()+'  '+item+'\n').encode())
    return 'h1:'+base64.b64encode(h.digest()).decode()==expected

def collect(mod):
    name,ver,expected=mod
    key=re.sub('[A-Z]',lambda m:'!'+m.group().lower(),name+'/@v/'+ver+'.zip')
    dest=cache/(hashlib.sha256(key.encode()).hexdigest()+'.zip')
    if not dest.exists() and os.getenv("GOMODCACHE"):
        cached=Path(os.environ["GOMODCACHE"])/"cache"/"download"/key
        if cached.is_file(): shutil.copyfile(cached,dest)
    for base in ('','https://goproxy.cn/','https://proxy.golang.com.cn/','https://proxy.golang.org/'):
        try:
            if base:
                if '--offline' in sys.argv: break
                if subprocess.run(['curl.exe','--silent','--fail','--location','--proto','=https','--max-time','26','--max-filesize','100000000','-o',str(dest),base+key]).returncode:continue
            with zipfile.ZipFile(dest) as z:
                if not check(z,expected):continue
                found=[]
                for p in z.namelist():
                    rel=p.split('@'+ver+'/',1)[-1]
                    if (name=='github.com/mattn/go-localereader' and rel=='README.md') or re.fullmatch(r'(?:LICENSE|COPYING|NOTICE|PATENTS|COPYRIGHT|THIRD[_-]PARTY[_-]NOTICES)(?:[._-][\w.-]+)?',rel,re.I):
                        found.append((rel,z.read(p).decode('utf-8','replace')))
                return found
        except (OSError,ValueError,zipfile.BadZipFile,RuntimeError):pass
    return None

print('modules',len(modules),flush=True)
with concurrent.futures.ThreadPoolExecutor(10) as pool:
    results=dict(zip(sorted(modules),pool.map(collect,sorted(modules))))
if not results or not all(results.values()):
    sys.exit('Missing notices: '+', '.join(k[0] for k,v in results.items() if not v))
with open('licenses/Go-Modules.txt','w',encoding='utf-8') as index, open('licenses/Go-Notices.txt','w',encoding='utf-8') as notices:
    for m,docs in results.items():
        name,ver,digest=m
        status='retrieved' if docs else 'review' if docs==[] else 'unavailable'
        print(','.join(sorted(modules[m])),name,ver,digest,status,sep='\t',file=index)
        for rel,body in docs or []:
            print('\n-----',name,ver,rel,'-----\n'+body,file=notices)
print('collected',sum(bool(r) for r in results.values()),flush=True)

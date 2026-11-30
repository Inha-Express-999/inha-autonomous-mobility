from pathlib import Path
import re, subprocess
root=Path.cwd(); old=root.parent/'inha-map-update-20261114'; bee=old/'Library/Bee/artifacts/1900b0aE.dag'
out=root/'tmp/integration-compile'; out.mkdir(exist_ok=True)
unity=Path('C:/Program Files/Unity/Hub/Editor/6000.3.21f1/Editor/Data')
names=['InhaExpress.Client.MapClient','InhaExpress.Client.Presentation','Assembly-CSharp','InhaExpress.Simulation','InhaExpress.Client.Tests.PlayMode','InhaExpress.Client.Tests.EditMode']
built=set()
for name in names:
    s=(bee/(name+'.rsp')).read_text(encoding='utf-8-sig')
    def relocate(m):
        p=m.group(1)
        if Path(p).is_absolute(): return m.group(0)
        base=Path(p).name
        if base.endswith('.ref.dll') and base[:-8] in built: p=str(out/base)
        elif p.startswith('Library/'): p=str(old/p)
        return '"'+p.replace('\\','/')+'"'
    s=re.sub(r'"([^"]+)"',relocate,s)
    s=re.sub(r'^-out:.*$',f'-out:"{out.as_posix()}/{name}.dll"',s,flags=re.M)
    s=re.sub(r'^-refout:.*$',f'-refout:"{out.as_posix()}/{name}.ref.dll"',s,flags=re.M)
    rsp=out/(name+'.rsp'); rsp.write_text(s,encoding='utf-8')
    result=subprocess.run([str(unity/'NetCoreRuntime/dotnet.exe'),str(unity/'DotNetSdkRoslyn/csc.dll'),'@'+str(rsp)],capture_output=True,text=True)
    (out/(name+'.log')).write_text(result.stdout+result.stderr,encoding='utf-8')
    print(name,result.returncode,flush=True)
    if result.returncode:
        print(result.stdout+result.stderr); raise SystemExit(result.returncode)
    built.add(name)

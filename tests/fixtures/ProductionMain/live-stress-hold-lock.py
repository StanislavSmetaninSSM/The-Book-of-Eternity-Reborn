"""Disposable fixture lock set: wait before acquiring, never mutate game bytes."""
from pathlib import Path
import errno,fcntl,hashlib,json,os,sys,time

out=Path(sys.argv[2])
if sys.argv[1]=='--set':
    targets=[(Path(p),float(d)) for p,d in json.loads(sys.argv[3])]
else:
    targets=[(Path(sys.argv[1]),float(sys.argv[3]))]
assert targets and len({p for p,_ in targets})==len(targets) and all(0<d<=120 for _,d in targets)

def write(name,value):
    tmp=out/(name+'.tmp')
    tmp.write_text(json.dumps(value))
    os.replace(tmp,out/name)

def digest(f):
    f.seek(0);return hashlib.sha256(f.read()).hexdigest()

# Atomic for this fixture: attempt complete set, drop already-acquired locks
# before retrying if any member is held by a game process. No game command is
# issued during this preparation; no acquisition attempt mutates data.
started=time.monotonic();delay=1;attempts=0
while True:
    handles=[]
    try:
        for p,duration in targets:
            f=p.open('r+b')
            try:fcntl.flock(f,fcntl.LOCK_EX|fcntl.LOCK_NB)
            except BaseException:f.close();raise
            handles.append((p,duration,f))
        break
    except BlockingIOError as e:
        for _,_,f in handles:f.close()
        if e.errno not in (errno.EAGAIN,errno.EWOULDBLOCK):raise
        attempts+=1
        remaining=180-(time.monotonic()-started)
        if remaining<=0:raise TimeoutError('Fixture lock set was not acquired within bounded preparation')
        time.sleep(min(delay,remaining));delay=min(delay*2,60)
    except BaseException:
        for _,_,f in handles:f.close()
        raise

held=[]
try:
    for p,duration,f in handles:
        held.append(dict(Path=str(p),Duration=duration,Inode=os.fstat(f.fileno()).st_ino,SHA256=digest(f),Handle=f))
    start=time.monotonic()
    evidence=[{k:v for k,v in h.items() if k!='Handle'} for h in held]
    write('ready.json',dict(Pid=os.getpid(),AcquisitionSeconds=start-started,BusyAttempts=attempts,Targets=evidence))
    results=[]
    for h in sorted(held,key=lambda h:h['Duration']):
        while time.monotonic()-start<h['Duration']:
            time.sleep(min(.25,max(0,h['Duration']-(time.monotonic()-start))))
        f=h['Handle']
        result=dict(Path=h['Path'],HeldSeconds=time.monotonic()-start,SameInode=Path(h['Path']).stat().st_ino==h['Inode'],SameBytes=digest(f)==h['SHA256'])
        f.close()
        results.append(result)
        assert result['SameInode'] and result['SameBytes']
    write('result.json',dict(Targets=results))
finally:
    for _,_,f in handles:
        if not f.closed:f.close()

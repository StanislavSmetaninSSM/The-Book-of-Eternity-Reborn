"""Disposable test-only actual advisory exclusive file holder."""
from pathlib import Path
import fcntl,hashlib,json,os,sys,time
p=Path(sys.argv[1]); out=Path(sys.argv[2]); duration=float(sys.argv[3])
with p.open('r+b') as f:
    fcntl.flock(f,fcntl.LOCK_EX|fcntl.LOCK_NB)
    start=time.monotonic(); inode=os.fstat(f.fileno()).st_ino
    before=hashlib.sha256(f.read()).hexdigest()
    (out/'ready.json').write_text(json.dumps(dict(Pid=os.getpid(),Inode=inode,Path=str(p),SHA256=before,Duration=duration)))
    while time.monotonic()-start<duration:
        time.sleep(min(.25,max(0,duration-(time.monotonic()-start))))
    f.seek(0)
    result=dict(HeldSeconds=time.monotonic()-start,SameInode=p.stat().st_ino==inode,SameBytes=hashlib.sha256(f.read()).hexdigest()==before)
    (out/'result.json').write_text(json.dumps(result))
    assert result['SameInode'] and result['SameBytes']

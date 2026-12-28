"""Manual physical pager capacity probe; no game or relay process is started.

Usage: python3 probe-physical-history-cursor.py <repo/tools/gm-relay> <new destination>
Creates an ordinary allocated 1 GiB+ deterministic fixture. Ensure at least
1.2 GiB free at the destination; retain result.json and remove the synthetic
history.json when no longer required. Never run as part of the default suite.
"""
import os,sys,time,hashlib,json,resource,pathlib,shutil
sys.path.insert(0,sys.argv[1])
from relay_evidence import EvidenceScope, HistoryPager, EvidenceError
root=pathlib.Path(sys.argv[2]); root.mkdir(mode=0o700,parents=False)
source=root/'history.json'
prefix=b'\xef\xbb\xbf{"schemaVersion":2,"entries":['
suffix=b']}'; payload='Русская история леса: '.encode()+b'x'*30000
count=36000
def row(i):
 return b'{"turn":'+str(100000000+i).encode()+b',"sessionId":"long-session","requestId":"'+format(i,'032x').encode()+b'","note":"'+payload+b'"}'
stride=len(row(0))+1;total=len(prefix)+stride*count-1+len(suffix)
assert total>=1024**3 and len(row(count-1))==stride-1
assert shutil.disk_usage(root).free>=total+160*1024**2
h=hashlib.sha256();start=time.monotonic()
with source.open('xb',buffering=65536) as f:
 def append(b):f.write(b);h.update(b)
 append(prefix)
 for i in range(count):append(row(i)+(b',' if i<count-1 else b''))
 append(suffix);f.flush();os.fsync(f.fileno())
write_s=time.monotonic()-start
st=source.stat();assert st.st_size==total and st.st_blocks*512>=total-4096
expected=h.hexdigest()
start=time.monotonic()
with source.open('rb') as f:assert hashlib.file_digest(f,'sha256').hexdigest()==expected
hash_s=time.monotonic()-start
class TrackedFile:
 def __init__(self,p):self.f=p.open('rb',buffering=0);self.bytes=0;self.reads=0;self.max_requested=0
 def tell(self):return self.f.tell()
 def seek(self,p):return self.f.seek(p)
 def close(self):return self.f.close()
 def read(self,n):assert n>=0;self.reads+=1;self.max_requested=max(self.max_requested,n);b=self.f.read(n);self.bytes+=len(b);return b
results=[]
for role,section,attempt in [('gm','history',1),('reviewer','original.history',2),('reviewer','readback.history',2)]:
 f=TrackedFile(source);start=time.monotonic()
 pg=HistoryPager(f,EvidenceScope(role,'a'*32,'b'*32,'physical-1gib',attempt),expected,source_format='canonical-history-v2',section=section)
 bind=time.monotonic()-start; assert f.bytes==total and f.max_requested==65536;cat=pg.catalog();assert cat['sourceBytes']==total and cat['recordCount']==count and cat['sourceSHA256']==expected
 f.bytes=f.reads=f.max_requested=0
 start=time.monotonic()
 first=json.loads(pg.open_at(100000000+count-3,session='long-session',request=format(count-3,'032x')));assert first['firstOrdinal']==count-3 and len(first['records'])==1 and first['next']
 second=json.loads(pg.next(first['next']));assert second['firstOrdinal']==count-2 and len(second['records'])==1
 read_s=time.monotonic()-start
 assert f.reads==2 and f.bytes==2*(stride-1)
 for ord_,data in [(count-3,first),(count-2,second)]:assert data['records'][0]==json.loads(row(ord_))
 results.append(dict(role=role,section=section,bindSeconds=round(bind,3),lateAndNextSeconds=round(read_s,6),pageRawBytesRead=f.bytes,pageReads=f.reads,peakRssKiB=resource.getrusage(resource.RUSAGE_SELF).ru_maxrss))
 cursor=first['next'];pg.close()
 try:pg.next(cursor);raise AssertionError('closed cursor served')
 except EvidenceError:pass
 print(json.dumps(results[-1]),flush=True)
with source.open('rb') as f:assert hashlib.file_digest(f,'sha256').hexdigest()==expected
assert source.stat().st_ino==st.st_ino and source.stat().st_size==st.st_size
result=dict(scope='physical pager DATA only; not C# production capture, transport or complete save/game',sourceBytes=total,allocatedBytes=st.st_blocks*512,records=count,sourceSHA256=expected,writeAndSyncSeconds=round(write_s,3),independentHashSeconds=round(hash_s,3),roles=results,unchanged=True)
(root/'result.json').write_text(json.dumps(result,indent=2)+'\n');print(json.dumps(result),flush=True)

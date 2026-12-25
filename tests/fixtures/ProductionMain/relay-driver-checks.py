"""Inert execution of actual driver receipt/close functions, never a live turn."""
import ast,copy,json,sys,tempfile
from pathlib import Path

# The live driver loads its packaged relay directory; this isolated fixture uses the checkout.
sys.path.insert(0, str(Path(__file__).resolve().parents[3] / "tools/gm-relay"))
from relay_contract import RelayMismatch
source=Path(__file__).with_name('live-game-one-turn.py');tree=ast.parse(source.read_text())
names={'retain_turn_delivery','close_relay_execution','story_suffix_candidates'}
nodes=[n for n in tree.body if isinstance(n,ast.FunctionDef) and n.name in names]
assert {n.name for n in nodes}==names,'Original turn receipt, execution-close gate or bounded story probe are not implemented'
clock=[0.0];ns=dict(json=json,time=type('Clock',(),{'monotonic':lambda self:clock[0]})(),elapsed=lambda:clock[0])
exec(compile(ast.Module(body=copy.deepcopy(nodes),type_ignores=[]),str(source),'exec'),ns)
result={};turn=dict(disposition='submission-observed',inputBindingId='original',operationKind='turn',operationRevision='live',operationId='turn-A')
repair=dict(turn,operationKind='repair',operationRevision='repair-1',operationId='repair-B')
ns['retain_turn_delivery'](result,turn,'original');ns['retain_turn_delivery'](result,repair,'original')
ns['retain_turn_delivery'](result,repair,'original')
assert result['OriginalTurnDelivery']==turn and result['RepairDeliveries']==[repair]
assert ns['retain_turn_delivery'](result,dict(turn,inputBindingId='foreign'),'original') is False
with tempfile.TemporaryDirectory(prefix='own-relay-driver-') as folder:
 queue=Path(folder);rolled_back=[];ns.update(pump=lambda *args:clock.__setitem__(0,clock[0]+.1))
 assert ns['close_relay_execution'](queue,1) is False,'Unknown close enabled rollback'
 assert (queue/'close-request.json').exists()
 (queue/'closed.json').write_text(json.dumps(dict(ExecutionDisabled=True,ChildExited=True,IoDrained=False)))
 try:
    ns['close_relay_execution'](queue,1)
 except RelayMismatch:
    pass # A present but invalid close receipt is a refusal, not a missing receipt.
 else:
    raise AssertionError('Undrained I/O did not refuse rollback')
 (queue/'closed.json').write_text(json.dumps(dict(ExecutionDisabled=True,ChildExited=True,IoDrained=True)))
 assert ns['close_relay_execution'](queue,1) is True
print('Actual driver original/repair receipts and unclosed rollback gate passed;0 model calls')

# Exercise the actual suffix probe with a large logical length and observable
# file operations; a quiet original prefix must not be opened or decoded.
import io
from types import SimpleNamespace
class StoryProbe:
    def __init__(self,prior,tail):
        self.prior=prior;self.tail=tail;self.opens=0;self.seeks=[];self.reads=[]
    def stat(self):return SimpleNamespace(st_size=self.prior+len(self.tail))
    def open(self,mode):
        assert mode=='rb'
        self.opens+=1;owner=self
        class Suffix(io.BytesIO):
            def seek(self,offset,*args):
                owner.seeks.append(offset);assert offset==owner.prior
                return super().seek(0)
            def read(self,*args):
                data=super().read(*args);owner.reads.append(len(data));return data
        return Suffix(self.tail)
prior=145*1024*1024
quiet=StoryProbe(prior,b'')
assert ns['story_suffix_candidates'](quiet,prior)==[] and quiet.opens==0
row={'turn':1,'narrative':'exact new row'}
tail=(json.dumps(row)+'\n').encode()
grown=StoryProbe(prior,tail)
assert ns['story_suffix_candidates'](grown,prior)==[row]
assert grown.opens==1 and grown.seeks==[prior] and grown.reads==[len(tail)]
partial=StoryProbe(prior,tail[:-1])
assert ns['story_suffix_candidates'](partial,prior)==[]
class VanishedBeforeStat(StoryProbe):
    def stat(self):raise FileNotFoundError('observed rename')
class VanishedBeforeOpen(StoryProbe):
    def open(self,mode):raise FileNotFoundError('observed rename')
assert ns['story_suffix_candidates'](VanishedBeforeStat(prior,tail),prior)==[]
assert ns['story_suffix_candidates'](VanishedBeforeOpen(prior,tail),prior)==[]
print('Actual suffix probe: no open for unchanged 145 MiB prefix; reads appended bytes only')

# Execute just the provider loop's real cadence guard against a deterministic
# clock. The fixture may check terminal text more often, but these statements
# cannot dispatch a second status RPC within one second of the previous one.
provider=next(n for n in ast.walk(tree) if isinstance(n,ast.While) and
              'provider_deadline' in ast.unparse(n.test))
guard=next(i for i,n in enumerate(provider.body) if isinstance(n,ast.If) and
           'next_status_at' in ast.unparse(n.test))
end=next(i for i in range(guard+1,len(provider.body)) if
         isinstance(provider.body[i],ast.Assign) and any(
             isinstance(t,ast.Name) and t.id=='next_status_at' for t in provider.body[i].targets))
cadence=copy.deepcopy(provider.body[guard:end+1])
calls=[]
scope={'samples':[i/100 for i in range(500)],'next_status_at':0.0,'result':{}}
scope['time']=type('Clock',(),{'monotonic':lambda _:scope['now']})()
def status_rpc(command):
    assert command=={'command':'status'};calls.append(scope['now'])
    return {'status':{}}
scope['rpc']=status_rpc
loop=ast.For(target=ast.Name(id='now',ctx=ast.Store()),iter=ast.Name(id='samples',ctx=ast.Load()),body=cadence,orelse=[])
exec(compile(ast.fix_missing_locations(ast.Module(body=[loop],type_ignores=[])),str(source),'exec'),scope)
assert calls==[0.0,1.0,2.0,3.0,4.0],calls
print('Actual provider status cadence: 5 requests in 500 fast observation passes')

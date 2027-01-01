"""Explicit synthetic previous-incarnation story fixture, never actual play."""
import argparse, datetime, json
from pathlib import Path
from streamed_live_evidence import prior_fixture_witness

def produce(path,target):
    if type(target) is not int or target<1:raise ValueError('positive fixture size required')
    chunk=16*1024
    record_count=(target+chunk-1)//chunk
    text="Earlier fictional travels through the northern valleys and forests. The traveler noted the roads and the local stories. "
    with Path(path).open('xb') as stream:
        for index in range(record_count):
            turn=min(40,1+index*40//record_count)
            base=dict(turn=turn,timestamp=(datetime.datetime(2020,1,1,tzinfo=datetime.timezone.utc)+datetime.timedelta(minutes=index)).isoformat(),
                       realm="Mortal World", player="[SYNTHETIC PRIOR HISTORY ONLY]",
                       narrative="")
            empty=json.dumps(base,ensure_ascii=False,separators=(',',':')).encode('utf-8')
            stem=f"Synthetic history row {index:08d}. "
            remaining=chunk-len(empty)-1
            base['narrative']=(stem+text*((remaining+len(text)-1)//len(text)))[:remaining]
            raw=json.dumps(base,ensure_ascii=False,separators=(',',':')).encode('utf-8')+b'\n'
            if len(raw)!=chunk:raise ValueError('Fixture row size differs')
            stream.write(raw)
    return prior_fixture_witness(path)

if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('--output',required=True,type=Path)
    p.add_argument('--target-bytes',required=True,type=int)
    args=p.parse_args()
    print(json.dumps(produce(args.output,args.target_bytes),ensure_ascii=False))

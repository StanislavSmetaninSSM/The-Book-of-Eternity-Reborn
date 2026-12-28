"""Generate reproducible synthetic *prior* receipts for a fresh live-test save.

This is only historical fixture DATA, not a GM answer or a qualified game
turn. A real subsequent turn must publish and validate its own receipt.
"""
import argparse
import hashlib
import json
import re
from pathlib import Path


def canonical(value):
    # System.Text.Json canonical writer sorts all keys ordinally and uses
    # uppercase UTF-16 escapes. Generated fixture text uses plain Cyrillic
    # letters/spaces/periods and ASCII identifiers; no special HTML characters.
    return re.sub(r"\\u([0-9a-f]{4})",lambda m:"\\u"+m[1].upper(),
                  json.dumps(value,ensure_ascii=True,sort_keys=True,separators=(",",":")))


def fingerprint(fields):
    data=b"".join(str(len(value.encode("utf8"))).encode()+b":"+value.encode("utf8") for value in fields)
    return "sha256:"+hashlib.sha256(data).hexdigest()


def entry(ordinal,repeat):
    session="fixture-prior-mortal-history"
    request=f"fixture-prior-{ordinal:08d}"
    turn=ordinal+1
    start=ordinal*240
    end=start+240
    snapshot=hashlib.sha256(("fixture-prior-snapshot-"+str(ordinal)).encode()).hexdigest().upper()
    note=("Проверено движение караванов и слухи о лесных дорогах. Значимых изменений нет. "*repeat).strip()
    report=dict(schemaVersion=1,sessionId=session,requestId=request,turn=turn,fromMinute=start,toMinute=end,
                resolution="noSignificantChange",audit=[dict(scope=scope,reason=note)
                    for scope in ("npcs","factions","locations","projects","world")],events=[])
    declaration=fingerprint(["book_of_eternity.mortal_living_world.assessment_declaration.v2",
                             snapshot,session,request,str(turn),str(start),str(end),canonical(report)])
    value=dict(receiptRevision=2,snapshotToken=snapshot,sessionId=session,requestId=request,turn=turn,
               fromMinute=start,toMinute=end,report=report,declarationFingerprint=declaration)
    value["receiptFingerprint"]=fingerprint(["book_of_eternity.mortal_living_world.receipt.v2",canonical(value)])
    return value


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output",required=True,type=Path)
    parser.add_argument("--count",type=int,default=2000)
    parser.add_argument("--reason-repeat",type=int,default=5)
    args=parser.parse_args()
    if args.count<1 or args.reason_repeat<1:parser.error("positive fixture parameters required")
    digest=hashlib.sha256();size=0
    # Never replace an existing save or artifact. The fresh fixture owner
    # explicitly installs the produced file in its own game-session root.
    with args.output.open("xb") as stream:
        def write(data):
            nonlocal size
            stream.write(data);digest.update(data);size+=len(data)
        write(b'{"schemaVersion":2,"entries":[')
        for index in range(args.count):
            if index:write(b",")
            write(json.dumps(entry(index,args.reason_repeat),ensure_ascii=False,separators=(",",":")).encode("utf8"))
        write(b']}\n')
    print(json.dumps(dict(recordCount=args.count,sourceBytes=size,sourceSHA256=digest.hexdigest(),
                          firstRequest="fixture-prior-00000000",
                          lastRequest=f"fixture-prior-{args.count-1:08d}")))


if __name__=="__main__":main()

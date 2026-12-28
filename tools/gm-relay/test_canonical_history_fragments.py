import hashlib,io,json,unittest
from relay_evidence import EvidenceError,EvidenceScope,HistoryPager

def row(n,text):
    return json.dumps(dict(turn=n,sessionId='сессия',requestId=f'запрос-{n}',text=text),ensure_ascii=False,indent=1).encode()
def data(*rows):
    return b'{"schemaVersion":2,"entries":['+b','.join(rows)+b']}'
def pager(source,scope=None,budget=32768):
    stream=io.BytesIO(source)
    return HistoryPager(stream,scope or EvidenceScope("gm","owner",2,"current",1),
        hashlib.sha256(source).hexdigest(),page_bytes=budget,source_format="canonical-history-v2",
        section="original.history"),stream

class CanonicalHistoryFragments(unittest.TestCase):
    def assert_complete_fragment(self,pager,first,record,ordinal,budget=32768):
        page=first;parts=[];position=0;index=0
        while True:
            self.assertLessEqual(len(page),budget)
            decoded=json.loads(page)
            self.assertEqual([],decoded['records'])
            self.assertEqual(ordinal,decoded['firstOrdinal'])
            f=decoded['fragment']
            self.assertEqual((ordinal,position,index,len(record)),(f['ordinal'],f['offset'],f['index'],f['totalBytes']))
            chunk=f['text'].encode()
            self.assertEqual(f['byteCount'],len(chunk));self.assertEqual(f['chunkSHA256'],hashlib.sha256(chunk).hexdigest())
            self.assertEqual(f['recordSHA256'],hashlib.sha256(record).hexdigest())
            self.assertGreater(len(chunk),0);position+=len(chunk);parts.append(chunk);index+=1
            if index==f['count']:
                self.assertEqual(record,b''.join(parts));return decoded['next']
            self.assertIsNotNone(decoded['next'])
            page=pager.next(decoded['next'])

    def test_large_canonical_record_can_be_read_exactly_then_next_normal_record(self):
        first=row(100,'лёд ⛄ \\ "'*11000);second=row(101,'хвост')
        history=data(first,second);p,_=pager(history);self.addCleanup(p.close)
        self.assertEqual(2,p.catalog()['recordCount'])
        nxt=self.assert_complete_fragment(p,p.open_at(100),first,0)
        self.assertEqual(json.loads(second),json.loads(p.next(nxt))['records'][0])

    def test_canonical_record_larger_than_legacy_megabyte_is_not_rejected(self):
        first=row(201,'я🌲'*210000);self.assertGreater(len(first),1024*1024);second=row(202,'следующий')
        p,_=pager(data(first,second));self.addCleanup(p.close)
        self.assertEqual(2,p.catalog()['recordCount'])
        nxt=self.assert_complete_fragment(p,p.open_at(201),first,0)
        self.assertEqual(202,json.loads(p.next(nxt))['records'][0]['turn'])

    def test_plain_unicode_fragment_uses_nearly_full_bounded_frame(self):
        first=row(4,'длинная русская история 🌲 '*5000)
        p,_=pager(data(first));self.addCleanup(p.close)
        wire=p.open_at(4);self.assertGreater(len(wire),30000)
        self.assertLessEqual(len(wire),32768)

    def test_ordinary_page_then_fragment_then_ordinary_page(self):
        a,b,c=row(1,"начало"),row(2,'Лес 🌲'*20000),row(3,"конец")
        p,_=pager(data(a,b,c));self.addCleanup(p.close)
        first=json.loads(p.open_at(1));self.assertEqual([json.loads(a)],first["records"])
        nxt=self.assert_complete_fragment(p,p.next(first["next"]),b,1)
        self.assertEqual([json.loads(c)],json.loads(p.next(nxt))["records"])

    def test_fragment_cursor_cannot_cross_role_and_mutated_fragment_is_refused(self):
        first=row(31,'Ж🌲'*30000);d=data(first,row(32,'other'));p,stream=pager(d);self.addCleanup(p.close)
        old=json.loads(p.open_at(31));f=old['fragment'];cursor=old['next']
        for scope in (EvidenceScope("reviewer","owner",2,"current",1),EvidenceScope("gm","owner",2,"current",2)):
            other,_=pager(d,scope);self.addCleanup(other.close)
            with self.assertRaisesRegex(EvidenceError,'invalid_cursor'):other.next(cursor)
        changed=HistoryPager(io.BytesIO(d),EvidenceScope("gm","owner",2,"current",1),
                             hashlib.sha256(d).hexdigest(),source_format="canonical-history-v2",
                             section="readback.history");self.addCleanup(changed.close)
        with self.assertRaisesRegex(EvidenceError,'invalid_cursor'):changed.next(cursor)
        payload_start=d.index(first)
        stream.seek(payload_start+f['byteCount'])
        b=stream.read(1);stream.seek(payload_start+f['byteCount']);stream.write(b'X' if b!=b'X' else b'Y')
        with self.assertRaisesRegex(EvidenceError,'changed_evidence'):p.next(cursor)

if __name__=='__main__':unittest.main()

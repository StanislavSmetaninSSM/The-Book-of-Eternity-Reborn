import hashlib
import json
import tempfile
import unittest
import zipfile
from pathlib import Path
from streamed_live_evidence import file_witness,story_summary,verify_story_append,verify_archive_members

class StreamedLiveEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory()
        self.root=Path(self.tmp.name)
        self.story=self.root/'story.jsonl'
        self.zip=self.root/'save.zip'
        self.old=(b'\xef\xbb\xbf'+json.dumps(dict(turn=1,realm="Mortal World",narrative="prior"),ensure_ascii=False).encode()+b'\r\n')
        self.request=dict(turnNumber=2,playerAction="Осмотреть дорогу",requestId="request2")
        self.row=dict(turn=2,realm="Mortal World",player=self.request['playerAction'],narrative="Свет.",requestId="request2")
        self.tail=(json.dumps(self.row,ensure_ascii=False)+'\n').encode()
        self.story.write_bytes(self.old)
    def tearDown(self):self.tmp.cleanup()
    def test_exact_append_and_summary(self):
        before=file_witness(self.story)
        summary=story_summary(self.story)
        self.assertEqual(before,summary['Witness'])
        self.assertEqual((1,1),(summary['Count'],summary['MaximumTurn']))
        self.story.write_bytes(self.old+self.tail)
        row,after=verify_story_append(self.story,before,self.request,"Mortal World")
        self.assertEqual(row,self.row)
        self.assertEqual(after.sha256,hashlib.sha256(self.old+self.tail).hexdigest())
        self.assertEqual(after.length,len(self.old+self.tail))
    def test_prefix_and_optional_identity_refused(self):
        before=file_witness(self.story)
        self.story.write_bytes(self.old.replace(b'prior',b'other')+self.tail)
        with self.assertRaisesRegex(ValueError,"Prior story bytes changed"):
            verify_story_append(self.story,before,self.request,"Mortal World")
        wrong=dict(self.row,requestId="different")
        self.story.write_bytes(self.old+(json.dumps(wrong,ensure_ascii=False)+'\n').encode())
        with self.assertRaisesRegex(ValueError,"Conflicting optional story identity"):
            verify_story_append(self.story,before,self.request,"Mortal World")
        self.story.write_bytes(self.old+self.tail+self.tail)
        with self.assertRaisesRegex(ValueError,"exactly one"):
            verify_story_append(self.story,before,self.request,"Mortal World")
    def test_zip_exact_and_changed_member(self):
        expected=file_witness(self.story)
        with zipfile.ZipFile(self.zip,'w') as archive:
            archive.write(self.story,'stories/mortal_life_2.jsonl')
        self.assertEqual(verify_archive_members(self.zip,{'stories/mortal_life_2.jsonl':expected}),file_witness(self.zip))
        with zipfile.ZipFile(self.zip,'w') as archive:
            archive.writestr('stories/mortal_life_2.jsonl',self.old.replace(b'prior',b'other'))
        with self.assertRaisesRegex(ValueError,"bytes differ"):
            verify_archive_members(self.zip,{'stories/mortal_life_2.jsonl':expected})
    def test_zip_alias_and_duplicate_refused(self):
        expected=file_witness(self.story)
        with zipfile.ZipFile(self.zip,'w') as archive:
            archive.write(self.story,'STORIES/mortal_life_2.jsonl')
        with self.assertRaisesRegex(ValueError,"aliased"):
            verify_archive_members(self.zip,{'stories/mortal_life_2.jsonl':expected})
        with zipfile.ZipFile(self.zip,'w') as archive:
            archive.write(self.story,'stories/mortal_life_2.jsonl')
            archive.write(self.story,'stories/MORTAL_LIFE_2.jsonl')
        with self.assertRaisesRegex(ValueError,"Duplicate"):
            verify_archive_members(self.zip,{'stories/mortal_life_2.jsonl':expected})
    def test_absence_and_link_distinct(self):
        absent=self.root/'missing'
        with self.assertRaises(FileNotFoundError):file_witness(absent)
        absent.symlink_to(self.story)
        with self.assertRaisesRegex(ValueError,"Linked/special"):file_witness(absent)

if __name__=='__main__':unittest.main()

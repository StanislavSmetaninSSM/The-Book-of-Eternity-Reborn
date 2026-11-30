"""Archive/readback DATA checks only; no game, load, or relay is launched."""
import io
import json
import unittest
import zipfile

import relay_phase_evidence as evidence


CORE = 'game_state/factions/faction_core.json'
PROJECTS = 'game_state/factions/faction_projects.json'
NEWS = 'game_state/world/world_events.json'


class LivingWorldAutosave(unittest.TestCase):
    def setUp(self):
        self.files = {CORE: b'{"factions":[{"factionId":"guild"}]}',
                      PROJECTS: b'{"activeProjects":[{"projectId":"road","timeSpentMinutes":60}]}',
                      NEWS: b'{"events":[{"eventId":"road-news"}]}'}

    def archive(self, *, turn=42, name='autosave_turn42', missing=None, payload=None, defect=None):
        files = self.files.copy() if payload is None else payload.copy()
        if missing is not None:
            del files[missing]
        rows = [{'path': path, 'length': len(data), 'sha256': evidence.sha(data).upper()}
                for path, data in files.items()]
        if defect == 'digest':
            rows[0]['sha256'] = '0' * 64
        if defect == 'length':
            rows[0]['length'] += 1
        if defect == 'duplicate':
            rows.append(dict(rows[0]))
        if defect == 'alias':
            rows.append(dict(rows[0], path=rows[0]['path'].upper()))
        if defect == 'missing':
            rows.pop()
        target = io.BytesIO()
        with zipfile.ZipFile(target, 'w') as archive:
            archive.writestr('save_metadata.json', json.dumps({'saveName': name, 'turnNumber': turn}))
            archive.writestr('save_manifest.json',
                             json.dumps({'schemaVersion': 1, 'algorithm': 'SHA-256', 'entries': rows}))
            for path, data in files.items():
                archive.writestr(path, data)
        return target.getvalue()

    def verify(self, archive, restored=None):
        return evidence.verify_living_world_autosave(
            archive, self.files, self.files if restored is None else restored, 42, include_news=True)

    def test_three_way_join_including_news(self):
        self.assertEqual(self.verify(self.archive()), {path: evidence.sha(data) for path, data in self.files.items()})

    def test_no_public_news_needs_only_faction_and_project(self):
        pair = {path: self.files[path] for path in (CORE, PROJECTS)}
        self.assertEqual(evidence.verify_living_world_autosave(
            self.archive(payload=pair), pair, pair, 42), {path: evidence.sha(data) for path, data in pair.items()})

    def test_old_turn_wrong_type_or_named_save_fails(self):
        for kwargs in ({'turn': 41}, {'turn': True}, {'name': 's'}):
            with self.subTest(kwargs=kwargs), self.assertRaisesRegex(ValueError, 'turn or name'):
                self.verify(self.archive(**kwargs))

    def test_manifest_must_attest_exact_faction_and_project_bytes(self):
        for defect in ('digest', 'length', 'duplicate', 'alias', 'missing'):
            with self.subTest(defect=defect), self.assertRaisesRegex(ValueError, 'manifest'):
                self.verify(self.archive(defect=defect))

    def test_zip_cannot_omit_news_or_replace_project(self):
        with self.assertRaisesRegex(ValueError, 'archive'):
            self.verify(self.archive(missing=NEWS))
        changed = dict(self.files)
        changed[PROJECTS] = b'{"activeProjects":[]}'
        with self.assertRaisesRegex(ValueError, 'archive'):
            self.verify(self.archive(payload=changed))

    def test_after_load_must_retain_behavioral_data_not_just_files(self):
        for key in (CORE, PROJECTS, NEWS):
            changed = dict(self.files)
            changed[key] = b'{}'
            with self.subTest(key=key), self.assertRaisesRegex(ValueError, 'restored'):
                self.verify(self.archive(), restored=changed)


if __name__ == '__main__':
    unittest.main()

import json
from pathlib import Path
import tempfile
import unittest

from resume_debug import completed_command, cases, NS
import qualify_app as app


class RecoveryEvidenceTests(unittest.TestCase):
    def test_completed_command_rehashes_both_logs(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            out, err = root/'out', root/'err'
            out.write_text('0 Warning(s)\n0 Error(s)\n')
            err.write_text('')
            row = {'name': 'build-Debug', 'exitCode': 0, 'stdout': str(out),
                'stdoutSha256': app.sha(out), 'stderr': str(err), 'stderrSha256': app.sha(err)}
            (root/'build-Debug-exit.json').write_text(json.dumps(row))
            self.assertEqual(row, completed_command(root, 'build-Debug'))
            err.write_text('unexpected')
            with self.assertRaises(AssertionError):
                completed_command(root, 'build-Debug')

    def test_failed_command_is_not_reused(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root/'test-exit.json').write_text(json.dumps({'name': 'test', 'exitCode': 1}))
            with self.assertRaises(AssertionError):
                completed_command(root, 'test')

    def test_case_preservation_checks_trx_counts_and_original_names(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            names = ['Cadoryx.Tests.Original.Test'+str(i) for i in range(708)]

            def trx(file, items, failed=0):
                uri = NS['t']
                import xml.etree.ElementTree as ET
                tree = ET.Element('{'+uri+'}TestRun')
                counts = ET.SubElement(tree, '{'+uri+'}Counters', total=str(len(items)),
                    passed=str(len(items)-failed), failed=str(failed), notExecuted='0')
                for name in items:
                    ET.SubElement(tree, '{'+uri+'}UnitTestResult', testName=name)
                ET.ElementTree(tree).write(file)

            original, current = root/'original.trx', root/'current.trx'
            trx(original, names)
            cfg = {'originalRuntime': {'Debug': [app.ref(original)]}, 'extraRuntimeClasses': ['Added']}
            trx(current, names+['Cadoryx.Tests.Added.Test'])
            self.assertEqual(cases(current, cfg, 'Debug')[1], {'original': 708, 'additional': 1, 'total': 709})
            trx(current, names+['Cadoryx.Tests.Added.Test'], failed=1)
            with self.assertRaises(AssertionError):
                cases(current, cfg, 'Debug')
            trx(current, names[1:]+['Cadoryx.Tests.Added.Test'])
            with self.assertRaises(AssertionError):
                cases(current, cfg, 'Debug')


if __name__ == '__main__':
    unittest.main()

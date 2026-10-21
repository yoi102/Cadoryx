"""Interrupted recovery must reject missing or modified completed evidence."""
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
import resume_debug as recovery


class CompletedCommands(unittest.TestCase):
    def setUp(self):
        self.temp=TemporaryDirectory();self.addCleanup(self.temp.cleanup)
        self.root=Path(self.temp.name)

    def record(self,name,log='0 Warning(s)\n0 Error(s)',code=0):
        out=self.root/(name+'.stdout.log');out.write_text(log)
        err=self.root/(name+'.stderr.log');err.write_text('')
        row={'name':name,'exitCode':code,'stdout':str(out),'stdoutSha256':recovery.app.sha(out),
            'stderr':str(err),'stderrSha256':recovery.app.sha(err)}
        recovery.app.write(self.root/(name+'-exit.json'),row)
        return row

    def test_exact_completed_build_accepted(self):
        row=self.record('build-Debug')
        self.assertEqual(recovery.completed_command(self.root,'build-Debug'),row)

    def test_missing_or_nonzero_exit_not_a_completed_result(self):
        with self.assertRaises(FileNotFoundError):recovery.completed_command(self.root,'test-Debug')
        self.record('test-Debug',code=1)
        with self.assertRaises(AssertionError):recovery.completed_command(self.root,'test-Debug')

    def test_modified_completed_log_rejects(self):
        row=self.record('build-Release');Path(row['stdout']).write_text('changed')
        with self.assertRaises(AssertionError):recovery.completed_command(self.root,'build-Release')

    def test_hash_valid_log_with_build_errors_rejects(self):
        self.record('build-Release','1 Warning(s)\n1 Error(s)')
        with self.assertRaises(AssertionError):recovery.completed_command(self.root,'build-Release')


if __name__=='__main__':unittest.main()

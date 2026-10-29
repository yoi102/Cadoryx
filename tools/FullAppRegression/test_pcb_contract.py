"""Reject partial PCB receipts; these are tool checks, not product acceptance."""
import unittest
import pcb


class PcbContracts(unittest.TestCase):
    def sample(self):
        result=dict(state='ORIGINAL4_HEADLESS_APP_IMPORT_NATIVE_SAVE_REOPEN_VERIFIED',inputSha256=pcb.INPUT_SHA,
                    allSceneValuesPreserved=True,definitions=144,bodies=30,visibleInstances=95,assetsAfterClose=0,
                    desktopAccepted=False,fullFidelity=False,AFComplete=False)
        census=dict(definitions=143,components=142,partDefinitions=30,assemblyDefinitions=113,expandedLeafInstances=95,
                    parts={str(i):{} for i in range(30)},leaves=[{} for _ in range(95)])
        values=[str(i) for i in range(95)]
        scene=dict(definitions=144,bodies=30,visible=95,values=values)
        return result,census,scene,dict(scene,values=list(values))

    def test_exact_counts_and_complete_scene_reopen_required(self):
        pcb.validate_counts(*self.sample())
        for key,value in [('definitions',143),('bodies',29),('visibleInstances',94),('assetsAfterClose',1),('inputSha256','other')]:
            rows=self.sample();rows[0][key]=value
            with self.assertRaises(AssertionError):pcb.validate_counts(*rows)

    def test_source_definition_visits_cannot_replace_expanded_occurrences(self):
        for key,value in [('definitions',197),('components',143),('partDefinitions',89),('assemblyDefinitions',54),('expandedLeafInstances',143)]:
            rows=self.sample();rows[1][key]=value
            with self.assertRaises(AssertionError):pcb.validate_counts(*rows)

    def test_partial_or_changed_reopened_scene_is_rejected(self):
        rows=self.sample();rows[3]['values'].pop()
        with self.assertRaises(AssertionError):pcb.validate_counts(*rows)
        rows=self.sample();rows[3]['values'][0]='changed geometry/style/placement'
        with self.assertRaises(AssertionError):pcb.validate_counts(*rows)

    def test_headless_outcome_does_not_prove_desktop_fidelity_or_af(self):
        for key in ('desktopAccepted','fullFidelity','AFComplete'):
            rows=self.sample();rows[0][key]=True
            with self.assertRaises(AssertionError):pcb.validate_counts(*rows)

    def test_new_owned_pcb_run_cannot_overwrite_parent_or_traverse(self):
        dest,build,source=pcb.locations('af-pcb109-001')
        self.assertEqual(dest.name,build.parent.name)
        self.assertEqual(source.parent.name,dest.name)
        for value in ('af-context-full109-001','../af-pcb109-001','af-pcb109-001/other'):
            with self.assertRaises(AssertionError):pcb.locations(value)


if __name__=='__main__':unittest.main(verbosity=2)

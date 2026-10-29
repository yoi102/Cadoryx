"""Performance source guards only; never opens WPF or invokes native code."""
import unittest
import performance as p


class PerformanceContracts(unittest.TestCase):
    def baseline(self):return dict(originalDirectRuns=2,originalLifecycleCyclesPerRun=20,targetMs=6482,directTimeoutSeconds=1800,
        productionOpenRuns=2,productionOpenTimeoutSeconds=900,expectedInstances=4964,expectedGeometries=1185,expectedSources=1185,
        expectedImage=dict(sha256=p.IMAGE_HASH,size=[788,411]))

    def provider(self):return dict(state='ORIGINAL_PROVIDER109_ACTUAL_OUTCOMES_VERIFIED_NOT_AF_COMPLETE',parent='exact parent',allPassed=True,
        cases=[dict(scenario=s,passed=True,assetsAfterClose=0,requiredTurns=8,completedTurns=8,failure=None) for s in ('drawing','workspace')])

    def test_original_cycles_budgets_counts_and_image_cannot_be_reduced(self):
        p.require_baseline(self.baseline())
        for key,value in [('originalDirectRuns',1),('originalLifecycleCyclesPerRun',2),('targetMs',10000),('directTimeoutSeconds',3600),('productionOpenTimeoutSeconds',1800),('expectedInstances',1000)]:
            row=self.baseline();row[key]=value
            with self.assertRaises(AssertionError):p.require_baseline(row)
        row=self.baseline();row['expectedImage']['size']=[394,205]
        with self.assertRaises(AssertionError):p.require_baseline(row)

    def test_both_model_scenarios_must_belong_to_exact_parent(self):
        p.require_provider(self.provider(),'exact parent')
        row=self.provider();row['cases'].pop()
        with self.assertRaises(AssertionError):p.require_provider(row,'exact parent')
        with self.assertRaises(AssertionError):p.require_provider(self.provider(),'other parent')

    def test_actual_model_failure_stays_failed_but_allows_independent_performance(self):
        row=self.provider();row['cases'][0].update(passed=False,completedTurns=2,failure='Actual missing creation receipt');row['allPassed']=False
        p.require_provider(row,'exact parent')
        row['allPassed']=True
        with self.assertRaises(AssertionError):p.require_provider(row,'exact parent')

    def test_partial_model_cannot_be_a_pass(self):
        row=self.provider();row['cases'][0]['completedTurns']=2
        with self.assertRaises(AssertionError):p.require_provider(row,'exact parent')

    def test_no_desktop_scope_or_missing_notice_prevents_window_benchmark(self):
        lease=dict(state='PERFORMANCE109_WINDOWS_GRANTED',runId='af-performance109-001',rootHeavyAllowed=True,desktopAllowed=True,
            startNoticeDelivered=True,sdkHeavyAllowed=False,modelAllowed=False,preparation='pin')
        p.require_scope(lease,'af-performance109-001','pin')
        for key,value in [('desktopAllowed',False),('startNoticeDelivered',False),('sdkHeavyAllowed',True),('modelAllowed',True)]:
            row=dict(lease);row[key]=value
            with self.assertRaises(AssertionError):p.require_scope(row,'af-performance109-001','pin')

    def test_owned_run_paths_do_not_alias_parent_or_accept_traversal(self):
        for value in ('../af-performance109-001','af-context-full109-001','af-performance109-001/other'):
            with self.assertRaises(AssertionError):p.locations(value)


if __name__=='__main__':unittest.main(verbosity=2)

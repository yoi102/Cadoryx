"""Original model gate contracts only; no model request or native load."""
import unittest
import provider as p

class ProviderTests(unittest.TestCase):
    def parent(self):return dict(state='FULL_MAIN_TESTS_VERIFIED_NOT_AF_COMPLETE',configurations=[dict(configuration=c,discovered=7597,passed=7573,failed=0,skipped=0,original7568Preserved=True,exactDeferredNotPassed=24) for c in ('Release','Debug')])
    def model(self):return [dict(identifier=p.MODEL,selectedVariant=p.VARIANT,contextLength=8192)]
    def test_both_complete_parent_configurations_required(self):
        p.require_parent(self.parent())
        for rows in (self.parent()['configurations'][:1],self.parent()['configurations']*2):
            with self.assertRaises(AssertionError):p.require_parent(dict(state='FULL_MAIN_TESTS_VERIFIED_NOT_AF_COMPLETE',configurations=rows))
    def test_affected946_or_partial_parent_does_not_authorize_requests(self):
        for key,value in [('passed',946),('failed',1),('skipped',1),('exactDeferredNotPassed',25),('original7568Preserved',False)]:
            parent=self.parent();parent['configurations'][0][key]=value
            with self.assertRaises(AssertionError):p.require_parent(parent)
        parent=self.parent();parent['configurations'][0].update(discovered=970,passed=946)
        with self.assertRaises(AssertionError):p.require_parent(parent)
    def test_no_model_variant_context_or_endpoint_substitution(self):
        server=dict(running=True,port=15630);p.exact_model(self.model(),server)
        for key,value in [('identifier','other'),('selectedVariant','other'),('contextLength',16384)]:
            loaded=self.model();loaded[0][key]=value
            with self.assertRaises(AssertionError):p.exact_model(loaded,server)
        with self.assertRaises(AssertionError):p.exact_model(self.model(),dict(running=True,port=1234))
    def test_missing_and_duplicated_selected_model_reject(self):
        for loaded in ([],self.model()*2):
            with self.assertRaises(AssertionError):p.exact_model(loaded,dict(running=True,port=15630))
    def test_original_budget_and_new_owned_run_paths(self):
        self.assertEqual(dict(context=8192,maxOutputTokens=1024,temperature=0,toolRounds=16,perTurnMinutes=4,turnsEach=8),p.BUDGET)
        for name in ('../af-provider109-001','af-fullapp109-001','af-provider109-001/other'):
            with self.assertRaises(AssertionError):p.locations(name)

if __name__=='__main__':unittest.main(verbosity=2)

from collections import Counter
from copy import deepcopy
import unittest
from qualify_app import validate_qualification, VERSION
from runtime_contract import check_cases


class RetirementAppContracts(unittest.TestCase):
    def fixture(self):
        return ({'state':'IMMUTABLE_LOCAL_RETIREMENT109_AFFECTED_SCOPE','version':VERSION,'nativeAbi':'1.134','bridgeVersion':'0.155.0'},
            {'state':'RETIREMENT109_PACKAGE_CONTINUATION_RETURNED','sdkHeavyAllowed':False},
            {'state':'LOCAL_RETIREMENT109_MAIN_COLD_AFFECTED_PASS_NOT_FULLSDK','gates':[{}]*10,'runtimeCasesEach':495,
             'freshNativeCompilation':False,'native25Groups192Races':'REUSED_EXACT108_NOT_RERUN',
             'api':{'managedBefore':60743,'managedAfter':60738,'managedRemoved':5,'nativeExportsUnchanged':41725,'forwarders':4590}})

    def test_exact_retirement_identity_and_reused_native_scope_are_accepted(self):
        validate_qualification(*self.fixture())

    def test_wrong_identity_active_scope_and_incomplete_gates_reject(self):
        for index,field,value in ((0,'version','old'),(1,'sdkHeavyAllowed',True),(2,'gates',[{}]*9),
                (2,'runtimeCasesEach',494),(2,'freshNativeCompilation',True)):
            data=deepcopy(self.fixture());data[index][field]=value
            with self.subTest(field=field),self.assertRaises(AssertionError):validate_qualification(*data)

    def test_other_api_loss_cannot_pass_the_expected_removal_contract(self):
        data=self.fixture();data[2]['api']['managedRemoved']=6
        with self.assertRaises(AssertionError):validate_qualification(*data)

    def test_exact_original946_names_and_multiplicities_are_preserved(self):
        before=Counter({'Original.Case'+str(i):1 for i in range(946)})
        self.assertEqual(check_cases(before,before,[])['total'],946)
        after=Counter(before);after['Original.Case0']-=1;after['Original.Case1']+=1
        with self.assertRaisesRegex(AssertionError,'multiplicity'):check_cases(after,before,[])

    def test_smaller_baseline_or_extra_case_is_not_a_requalification(self):
        before=Counter({'Original.Case'+str(i):1 for i in range(946)})
        with self.assertRaises(AssertionError):check_cases(before,before-Counter({'Original.Case0':1}),[])
        with self.assertRaises(AssertionError):check_cases(before+Counter({'New.Case':1}),before,[])
        with self.assertRaises(AssertionError):check_cases(before,before,['ReplacementTests'])


if __name__=='__main__':unittest.main()

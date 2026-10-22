from collections import Counter
import copy
import unittest
from runtime_contract import check_cases
from qualify_app import validate_qualification,VERSION


class Cases(unittest.TestCase):
    def setUp(self):
        self.old=Counter({'Cadoryx.Tests.Old.Case'+str(i):1 for i in range(886)})
        self.new=Counter({'Cadoryx.Tests.NativeInterpolateResultSemanticsTests.Case'+str(i):1 for i in range(4)})

    def test_exact_original_and_four_new_cases(self):
        self.assertEqual(check_cases(self.old+self.new,self.old,['NativeInterpolateResultSemanticsTests']),{'original':886,'additional':4,'total':890})

    def test_lost_case_cannot_be_replaced_with_extra_case(self):
        current=self.old+self.new;del current[next(iter(self.old))];current['Cadoryx.Tests.NativeInterpolateResultSemanticsTests.Other']=1
        with self.assertRaises(AssertionError):check_cases(current,self.old,['NativeInterpolateResultSemanticsTests'])

    def test_missing_wrong_class_or_wrong_baseline_rejects(self):
        for current,old,classes in ((self.old,self.old,['NativeInterpolateResultSemanticsTests']),
            (self.old+Counter({'Other.Case':4}),self.old,['NativeInterpolateResultSemanticsTests']),
            (self.old+self.new,Counter({'old':885}),['NativeInterpolateResultSemanticsTests'])):
            with self.assertRaises(AssertionError):check_cases(current,old,classes)


class Reception(unittest.TestCase):
    def setUp(self):
        self.identity={'state':'IMMUTABLE_LOCAL_NATIVE_INTERPOLATE106_AFFECTED_SCOPE_NOT_FULLSDK','version':VERSION,'nativeAbi':'1.132','bridgeVersion':'0.153.0'}
        self.returned={'state':'NATIVE_INTERPOLATE106_QUALIFIED_RETURNED','sdkHeavyAllowed':False}
        self.qualification={'state':'LOCAL_NATIVE_INTERPOLATE106_MAIN_COLD_AFFECTED_SCOPE_PASS_NOT_FULLSDK',
            'nativeBuilds':{'Main':{'freshNativeCompilation':False},'Cold':{'freshNativeCompilation':True}},
            'gates':[{}]*15,'runtimeCasesEach':259,'cppInterpolateObservationsEach':8,
            'managedAdded':0,'managedRemoved':0,'nativeAdded':0,'nativeRemoved':0}

    def test_exact_received_identity_and_truthful_native_reuse(self):
        validate_qualification(self.identity,self.returned,self.qualification)

    def test_changed_identity_active_scope_or_incomplete_tests_rejects(self):
        for identity,returned,qualification in (({**self.identity,'version':'other'},self.returned,self.qualification),
            (self.identity,{**self.returned,'sdkHeavyAllowed':True},self.qualification),
            (self.identity,self.returned,{**self.qualification,'runtimeCasesEach':258}),
            (self.identity,self.returned,{**self.qualification,'managedRemoved':1})):
            with self.assertRaises(AssertionError):validate_qualification(identity,returned,qualification)

    def test_fresh_native_claim_cannot_replace_recorded_reuse(self):
        q=copy.deepcopy(self.qualification);q['nativeBuilds']['Main']['freshNativeCompilation']=True
        with self.assertRaises(AssertionError):validate_qualification(self.identity,self.returned,q)


if __name__=='__main__':unittest.main()

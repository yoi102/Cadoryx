import copy
import unittest
from qualify_app import validate_qualification,VERSION


class Reception(unittest.TestCase):
    def setUp(self):
        self.identity={'state':'IMMUTABLE_LOCAL_NATIVE_CONSTRUCTION108_AFFECTED_SCOPE',
            'version':VERSION,'nativeAbi':'1.134','bridgeVersion':'0.155.0'}
        self.returned={'state':'CONSTRUCTION108_PACKAGE_CONTINUATION_RETURNED','sdkHeavyAllowed':False}
        self.qualification={'state':'LOCAL_NATIVE_CONSTRUCTION108_MAIN_COLD_AFFECTED_PASS_NOT_FULLSDK',
            'gates':[{}]*12,'runtimeCasesEach':277,'freshNativeObjectsEach':213,'nativeGroupsEach':25,'nativeRacesEach':192,
            'api':{'managedAdded':35,'managedRemoved':0,'nativeAdded':33,'nativeRemoved':0,'originalCExportsAdded':33,'forwarders':4590}}

    def test_received108_identity_and_complete_original_native_gates(self):
        validate_qualification(self.identity,self.returned,self.qualification)

    def test_active_scope_wrong_identity_or_incomplete_runtime_is_rejected(self):
        for identity,returned,qualification in (({**self.identity,'nativeAbi':'1.133'},self.returned,self.qualification),
            (self.identity,{**self.returned,'sdkHeavyAllowed':True},self.qualification),
            (self.identity,self.returned,{**self.qualification,'runtimeCasesEach':276}),
            (self.identity,self.returned,{**self.qualification,'freshNativeObjectsEach':212})):
            with self.assertRaises(AssertionError):validate_qualification(identity,returned,qualification)

    def test_changed_api_or_missing_original_native_races_is_rejected(self):
        for field,value in [('nativeRacesEach',128),('nativeGroupsEach',24),('gates',[{}]*11)]:
            changed={**self.qualification,field:value}
            with self.assertRaises(AssertionError):validate_qualification(self.identity,self.returned,changed)
        changed=copy.deepcopy(self.qualification);changed['api']['nativeRemoved']=1
        with self.assertRaises(AssertionError):validate_qualification(self.identity,self.returned,changed)


if __name__=='__main__':unittest.main()

from collections import Counter
import unittest
from runtime_contract import check_cases
from qualify_app import migrate_probe


class Cases(unittest.TestCase):
    def setUp(self):
        self.old=Counter({'Cadoryx.Tests.Old.Case'+str(i):1 for i in range(883)})
        self.new=Counter({'Cadoryx.Tests.NativeCurveMigrationSemanticsTests.Case'+str(i):1 for i in range(3)})

    def test_exact_baseline_and_three_consumer_cases_pass(self):
        self.assertEqual(check_cases(self.old+self.new,self.old,['NativeCurveMigrationSemanticsTests']),{'original':883,'additional':3,'total':886})

    def test_lost_original_case_cannot_be_replaced_by_an_extra_case(self):
        current=self.old+self.new;del current[next(iter(self.old))]
        current['Cadoryx.Tests.NativeCurveMigrationSemanticsTests.Extra']=1
        with self.assertRaises(AssertionError):check_cases(current,self.old,['NativeCurveMigrationSemanticsTests'])

    def test_wrong_baseline_or_missing_new_case_rejects(self):
        with self.assertRaises(AssertionError):check_cases(self.old+self.new,Counter({'old':882}),['NativeCurveMigrationSemanticsTests'])
        with self.assertRaises(AssertionError):check_cases(self.old,self.old,['NativeCurveMigrationSemanticsTests'])

    def test_unscoped_additional_case_rejects(self):
        current=self.old+Counter({'Other.Case':3})
        with self.assertRaises(AssertionError):check_cases(current,self.old,['NativeCurveMigrationSemanticsTests'])


class ProbeMigration(unittest.TestCase):
    def setUp(self):
        self.call=b'    using var arc=ShapeFactory.CreateArcEdge(new(0,0,0),new(10-10/Math.Sqrt(2),0,10/Math.Sqrt(2)),new(10,0,10));using var spine=NativeTopologyFixtures.CreateWire([arc]);'
        self.prefix=b'Probe("guided-sweep-and-loft-contract",()=>\r\n{\r\n'
        self.suffix=b'\r\nNear(Volume(tube),5*Math.PI*Math.PI,1e-3);\r\n});'

    def test_original_workflow_and_assertions_stay_exact(self):
        result=migrate_probe(self.prefix+self.call+self.suffix)
        self.assertTrue(result.startswith(self.prefix));self.assertTrue(result.endswith(self.suffix))
        self.assertNotIn(b'ShapeFactory.CreateArcEdge',result)
        self.assertIn(b'GCMakeArcOfCircle.Create',result);self.assertIn(b'BRepBuilderAPIMakeEdge.Create',result)
        self.assertNotIn(b'\n',result.replace(b'\r\n',b''))

    def test_changed_or_duplicate_call_rejects(self):
        for raw in (self.call.replace(b'(10,0,10)',b'(20,0,10)'),self.call+self.call):
            with self.assertRaises(AssertionError):migrate_probe(raw)


if __name__=='__main__':unittest.main()

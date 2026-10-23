from collections import Counter
import unittest
from runtime_contract import check_cases,PRODUCT_METHODS,NEW_METHODS


class CasePreservation(unittest.TestCase):
    def setUp(self):
        self.old=Counter({'Cadoryx.Tests.Old.Case'+str(i):1 for i in range(890)})
        self.new=Counter({'Cadoryx.Tests.NativeConstructionSemanticsTests.'+name:1 for name in NEW_METHODS})
        self.product=Counter({'Cadoryx.Tests.FiniteSurfaceFromProductTests.'+method+'(row: '+str(i)+')':1
            for method,count in PRODUCT_METHODS.items() for i in range(count)})
        self.classes=['FiniteSurfaceFromProductTests','NativeConstructionSemanticsTests']

    def test_all890_and48_and8_are_required(self):
        self.assertEqual(check_cases(self.old+self.product+self.new,self.old,self.classes),
            {'original':890,'additionalExisting':48,'additional':8,'total':946})

    def test_lost_original_cannot_be_replaced(self):
        current=self.old+self.product+self.new;del current[next(iter(self.old))]
        current['Cadoryx.Tests.NativeConstructionSemanticsTests.Extra']=1
        with self.assertRaises(AssertionError):check_cases(current,self.old,self.classes)

    def test_missing_product_case_cannot_be_replaced_by_another_method(self):
        current=self.old+self.product+self.new;del current[next(iter(self.product))]
        current['Cadoryx.Tests.FiniteSurfaceFromProductTests.Other(row: 0)']=1
        with self.assertRaises(AssertionError):check_cases(current,self.old,self.classes)

    def test_duplicate_product_case_is_not_missing_data_coverage(self):
        current=self.old+self.product+self.new;names=list(self.product);del current[names[0]];current[names[1]]+=1
        with self.assertRaises(AssertionError):check_cases(current,self.old,self.classes)


if __name__=='__main__':unittest.main()

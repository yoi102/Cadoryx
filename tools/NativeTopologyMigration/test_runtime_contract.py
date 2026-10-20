import unittest
from runtime_contract import check_cases


class RuntimeContractTests(unittest.TestCase):
    def setUp(self):
        self.original = ['Cadoryx.Tests.Old.Case' + str(n) for n in range(708)]
        self.current = self.original + ['Cadoryx.Tests.Extra.Case']

    def test_original_cases_and_scoped_addition_pass(self):
        self.assertEqual(check_cases(self.current, self.original, ['Extra']), {'original':708,'additional':1,'total':709})

    def test_missing_original_rejects(self):
        with self.assertRaisesRegex(AssertionError, 'Original case'):
            check_cases(self.current[1:], self.original, ['Extra'])

    def test_duplicate_original_rejects(self):
        with self.assertRaisesRegex(AssertionError, 'Original case'):
            check_cases(self.current + self.original[:1], self.original, ['Extra'])

    def test_unscoped_addition_rejects(self):
        with self.assertRaisesRegex(AssertionError, 'Unscoped'):
            check_cases(self.current + ['Cadoryx.Tests.Other.Case'], self.original, ['Extra'])

    def test_unexecuted_additional_class_rejects(self):
        with self.assertRaisesRegex(AssertionError, 'not exercised'):
            check_cases(self.current, self.original, ['Extra','Missing'])


if __name__ == '__main__':unittest.main()

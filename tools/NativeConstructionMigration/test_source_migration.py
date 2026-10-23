import unittest
from migrate_sources import product_source


class ProductExpansion(unittest.TestCase):
    def test_simple_statement_preserves_tail_and_argument_evaluation(self):
        before=b'    using var result=ShapeFactory.CreateCompound(new[]{a}.Concat(children).ToArray());Use(result);\n'
        after,rows,added=product_source(before)
        self.assertEqual(len(rows),1);self.assertTrue(added)
        self.assertEqual(rows[0]['argument'],'new[]{a}.Concat(children).ToArray()')
        self.assertIn(b'Builder.MakeCompound(',after);self.assertIn(b'Builder.Add(',after)
        self.assertIn(b'using var result=construction108_1Value.ToShape();',after)
        self.assertIn(b'Use(result);',after)

    def test_conditional_keeps_single_input_clone_branch(self):
        after,rows,_=product_source(b' using var profile=starts.Length==1?starts[0].Clone():ShapeFactory.CreateCompound(starts);\n')
        self.assertIn(b'if(starts.Length==1)construction108_1Result=starts[0].Clone();',after)
        self.assertIn(b'using var profile=construction108_1Result;',after)
        self.assertEqual(len(rows),1)

    def test_existing_import_and_crlf_are_retained(self):
        before=b'using OcctSharp.OwnedValues;\r\nclass C { void M() {\r\n shape=ShapeFactory.CreateCompound(edges);\r\n} }'
        after,_,added=product_source(before);self.assertFalse(added)
        self.assertEqual(after.count(b'using OcctSharp.OwnedValues;'),1)
        self.assertNotIn(b'\n',after.replace(b'\r\n',b''))

    def test_nested_call_requires_explicit_review(self):
        with self.assertRaises(AssertionError):product_source(b' Call(ShapeFactory.CreateCompound(shapes));')

    def test_other_product_recipes_require_explicit_review(self):
        with self.assertRaises(AssertionError):product_source(b' var a=ShapeFactory.CreateLoft(shapes);')


if __name__=='__main__':unittest.main()

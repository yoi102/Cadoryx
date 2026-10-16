from pathlib import Path
import unittest
from step_units import observe

ROOT=Path(__file__).resolve().parents[2]
def fixture(data):return 'ISO-10303-21;HEADER;ENDSEC;DATA;'+data+'ENDSEC;END-ISO-10303-21;'
class UnitDeclarationTests(unittest.TestCase):
    def test_existing_three_independently_declared_unit_files(self):
        for name,expected in [('mm',.001),('inch',.0254),('meter',1)]:
            with self.subTest(name=name):
                result=observe((ROOT/f'Cadoryx.Tests/Fixtures/Exchange/unit-{name}.step').read_text())
                units=[u for c in result['contexts'] for u in c.get('units',[])]
                self.assertEqual([expected],[u['metersPerUnit'] for u in units]);self.assertTrue(all(u['status']=='ExplicitLengthDeclaration' for u in units))
    def test_notes_and_comments_cannot_invent_a_context(self):
        self.assertEqual([],observe(fixture("#1=DESCRIPTIVE_REPRESENTATION_ITEM('GLOBAL_UNIT_ASSIGNED_CONTEXT((#2));','it''s text');/*GLOBAL_UNIT_ASSIGNED_CONTEXT((#2))*/"))['contexts'])
    def test_unreferenced_unit_does_not_establish_geometry_units(self):
        self.assertEqual([],observe(fixture('#1=(LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI.,.METRE.));'))['contexts'])
    def test_multiple_contexts_keep_distinct_units(self):
        result=observe(fixture('#1=(LENGTH_UNIT() SI_UNIT(.MILLI.,.METRE.));#2=(LENGTH_UNIT() SI_UNIT($,.METRE.));#3=(GLOBAL_UNIT_ASSIGNED_CONTEXT((#1)));#4=(GLOBAL_UNIT_ASSIGNED_CONTEXT((#2)));'))
        self.assertEqual([.001,1],[c['units'][0]['metersPerUnit'] for c in result['contexts']])
    def test_missing_unit_stays_unknown(self):
        unit=observe(fixture('#1=(GLOBAL_UNIT_ASSIGNED_CONTEXT((#999)));'))['contexts'][0]['units'][0]
        self.assertEqual('Unknown',unit['status']);self.assertNotIn('metersPerUnit',unit)
    def test_unsupported_length_expression_stays_unknown(self):
        unit=observe(fixture('#1=(LENGTH_UNIT() NAMED_UNIT(*));#2=(GLOBAL_UNIT_ASSIGNED_CONTEXT((#1)));'))['contexts'][0]['units'][0]
        self.assertEqual('Unknown',unit['status']);self.assertNotIn('metersPerUnit',unit)
    def test_cyclic_conversion_stays_unknown(self):
        unit=observe(fixture("#1=(LENGTH_UNIT() CONVERSION_BASED_UNIT('cycle',#2));#2=LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(1),#1);#3=(GLOBAL_UNIT_ASSIGNED_CONTEXT((#1)));"))['contexts'][0]['units'][0]
        self.assertEqual('Unknown',unit['status']);self.assertIn('Cyclic',unit['note'])
    def test_conflicting_unit_constructors_remain_unknown(self):
        for constructors in [
            "SI_UNIT(.MILLI.,.METRE.) CONVERSION_BASED_UNIT('inch',#3)",
            "SI_UNIT(.MILLI.,.METRE.) SI_UNIT(.CENTI.,.METRE.) CONVERSION_BASED_UNIT('inch',#3)",
            "SI_UNIT(.MILLI.,.METRE.) CONVERSION_BASED_UNIT('inch',#3) CONVERSION_BASED_UNIT('other',#3)",
        ]:
            with self.subTest(constructors=constructors):
                text=fixture("#1=(LENGTH_UNIT() NAMED_UNIT(*) "+constructors+");#2=(LENGTH_UNIT() SI_UNIT($,.METRE.));#3=LENGTH_MEASURE_WITH_UNIT(LENGTH_MEASURE(.0254),#2);#4=(GLOBAL_UNIT_ASSIGNED_CONTEXT((#1)));")
                unit=observe(text)['contexts'][0]['units'][0]
                self.assertEqual('Unknown',unit['status']);self.assertNotIn('metersPerUnit',unit)
    def test_length_component_must_be_single_and_empty(self):
        for component in ['LENGTH_UNIT() LENGTH_UNIT()', 'LENGTH_UNIT(1)']:
            with self.subTest(component=component):
                unit=observe(fixture('#1=('+component+' SI_UNIT(.MILLI.,.METRE.));#2=(GLOBAL_UNIT_ASSIGNED_CONTEXT((#1)));'))['contexts'][0]['units'][0]
                self.assertEqual('Unknown',unit['status']);self.assertNotIn('metersPerUnit',unit)
    def test_duplicate_and_incomplete_syntax_are_rejected(self):
        for text in [fixture('#1=X();#1=Y();'),fixture("#1=X('unterminated);"),'ISO-10303-21;DATA;#1=X()']:
            with self.subTest(text=text),self.assertRaises(ValueError):observe(text)
if __name__=='__main__':unittest.main()

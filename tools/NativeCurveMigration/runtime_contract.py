"""Preserve the entire qualified883 baseline while exercising three new consumers."""
from collections import Counter


def check_cases(current,original,extra_classes):
    current,original=Counter(current),Counter(original)
    assert sum(original.values())==883,'Exact qualified883-case baseline required'
    assert not original-current,'Original case or multiplicity lost'
    additions=current-original
    assert extra_classes==['NativeCurveMigrationSemanticsTests']
    assert sum(additions.values())==3 and all(name.startswith('Cadoryx.Tests.NativeCurveMigrationSemanticsTests.') for name in additions),'Unexpected or missing new consumer case'
    return {'original':883,'additional':3,'total':sum(current.values())}

"""Retain all886 qualified cases and add four public native-result consumers."""
from collections import Counter


def check_cases(current,original,extra_classes):
    current,original=Counter(current),Counter(original)
    assert sum(original.values())==886,'Exact qualified886 baseline required'
    assert not original-current,'Original name or multiplicity lost'
    additions=current-original
    assert extra_classes==['NativeInterpolateResultSemanticsTests']
    assert sum(additions.values())==4 and all(name.startswith('Cadoryx.Tests.NativeInterpolateResultSemanticsTests.') for name in additions)
    return {'original':886,'additional':4,'total':sum(current.values())}

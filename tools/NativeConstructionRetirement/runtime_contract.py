"""Requalify the exact946 previously accepted app cases without narrowing scope."""
from collections import Counter


def check_cases(current, original, extra_classes):
    current, original = Counter(current), Counter(original)
    assert sum(original.values()) == 946, 'Exact independently qualified946 baseline required'
    assert extra_classes == [], 'This package-only adoption adds no replacement cases'
    assert current == original, 'Original case name or multiplicity changed'
    return {'original': 946, 'additionalExisting': 0, 'additional': 0, 'total': 946}
